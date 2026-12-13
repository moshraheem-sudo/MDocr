using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBox = System.Windows.Controls.TextBox;
using MessageBox = System.Windows.MessageBox;
using MenuItem = System.Windows.Controls.MenuItem;
using VerticalAlignment = System.Windows.VerticalAlignment;

namespace Moss.Native;

/// <summary>Native model and engine manager: one compact unified panel listing every
/// engine/model with language, size, version, file status and inference readiness,
/// plus its context-appropriate actions. It reuses installed files and never
/// downloads anything unless the user explicitly starts an installation; a model
/// is never reported Ready from directory existence alone.</summary>
public sealed class ModelManagerWindow : Window
{
    // Order must match MainWindow EngineKind exactly (Tesseract 7/8, EasyOCR 9 appended).
    // Canonical model facts live in ModelRegistry; this list only mirrors the
    // persisted default_engine indices for the selector/default-engine UI.
    static readonly string[] EngineNames =
    [
        "Auto (hybrid)", "OCRia-nano 1.5", "PaddleOCR PP-OCRv5 Arabic", "Windows OCR Arabic", "Windows OCR English", "Native PDF text", "Compare engines", "Tesseract Arabic Fast", "Tesseract Arabic Best", "EasyOCR Arabic (CPU)"
    ];

    static string TesseractDirectory => Path.Combine(DataDirectory, "tools", "tesseract");

    static string PaddleDirectory => Path.Combine(DataDirectory, "models", "paddle-ppocrv5-ar");

    static string DataDirectory => MainWindow.ResolveDataDirectory();
    static string ModelDirectory => Path.Combine(DataDirectory, "models", "ocria-nano");
    static string SettingsFile => Path.Combine(DataDirectory, "ui-settings.json");

    readonly Func<Task<bool>> _verify;
    readonly Func<Task<bool>> _install;
    readonly Func<object, Task<JsonElement>> _call;
    readonly Func<bool> _ready;
    readonly Action _stopWorker;
    readonly Func<int, Task>? _applyEngine;
    readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    readonly Func<Task<string>>? _easyVerify;
    string _paddleState = "unknown";
    bool _paddleReady;

    public ModelManagerWindow(Func<Task<bool>> verify, Func<Task<bool>> install, Func<bool> ready,
        Action stopWorker, Func<object, Task<JsonElement>> call, Func<int, Task>? applyEngine = null, int defaultEngine = 0,
        Func<Task<string>>? easyVerify = null)
    {
        _verify = verify; _install = install; _ready = ready; _stopWorker = stopWorker; _applyEngine = applyEngine; _call = call; _easyVerify = easyVerify;
        Title = "Model Manager"; Width = 960; Height = 515; MinWidth = 560; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        SetResourceReference(ForegroundProperty, "ForegroundBrush");
        FontSize = 12;
        var root = new DockPanel { Margin = new Thickness(8) };
        Content = root;
        DockPanel.SetDock(_message, Dock.Bottom);
        _message.Margin = new Thickness(8); _message.FontSize = 11; root.Children.Add(_message);
        _default = Math.Clamp(defaultEngine,0,EngineNames.Length-1);
        _cancel.Click += async (_, _) =>
        {
            try
            {
                _cancelSource?.Cancel();
                if (_downloadCommand != null) await _call(new { cmd = _downloadCommand });
            }
            catch (Exception ex) { _message.Text = ex.Message; }
        };
        var footer = new DockPanel { Margin = new Thickness(4,8,4,0) };
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        DockPanel.SetDock(_cancel, Dock.Right);
        footer.Children.Add(_cancel);
        _defaultLabel.FontWeight = FontWeights.SemiBold;
        _defaultLabel.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(_defaultLabel);
        root.Children.Add(new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto });
        Closing += (_, e) => e.Cancel = _busy;
        Loaded += async (_, _) => await Run(async () =>
        {
            _languages = (await WindowsOcr.InstalledLanguagesAsync()).ToList();
            await RefreshPaddle();
        });
    }

    readonly Grid _table = new();
    readonly TextBlock _defaultLabel = new();
    readonly Button _cancel = new() { Content = "Cancel", Visibility = Visibility.Collapsed };
    List<string> _languages = [];
    int _default;
    bool _busy;
    string? _downloadCommand;
    CancellationTokenSource? _cancelSource;

    async Task Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _table.IsEnabled = false;
        _message.Text = "Working…";
        try
        {
            await action();
            if (_message.Text == "Working…") _message.Text = "";
        }
        catch (OperationCanceledException) { _message.Text = "Cancelled"; }
        catch (Exception ex) { _message.Text = ex.Message; }
        finally
        {
            _cancel.Visibility = Visibility.Collapsed;
            _downloadCommand = null;
            _cancelSource?.Dispose();
            _cancelSource = null;
            _busy = false;
            _table.IsEnabled = true;
            try { Refresh(); } catch (Exception ex) { _message.Text = ex.Message; }
        }
    }

    void Refresh()
    {
        _defaultLabel.Text = $"Default model · {EngineNames[_default]}";
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _table.ColumnDefinitions.Clear();
        string[] headers = ["Model","Size","Status","Download","Verify","Delete","Open Folder","Set Default"];
        void Cell(FrameworkElement element, int col)
        {
            Grid.SetColumn(element, col);
            Grid.SetRow(element, _table.RowDefinitions.Count - 1);
            _table.Children.Add(element);
        }
        TextBlock Label(string text) => new() { Text = text, FontSize = 11, Margin = new Thickness(6,5,6,5),
            VerticalAlignment = VerticalAlignment.Center };
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < headers.Length; i++)
        {
            _table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = Label(headers[i]);
            title.FontWeight = FontWeights.Bold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Cell(title,i);
        }
        var entries = ModelRegistry.Build(_ready(), _paddleReady ? "ready" : _paddleState, _languages);
        foreach (var optional in OptionalEngines.All.Where(o => entries.All(m => m.Id != o.Id)))
            entries.Add(new ModelEntry { Id = optional.Id, Name = optional.Name.Split(" (")[0] });
        foreach (var m in entries)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (_table.RowDefinitions.Count % 2 == 0)
            {
                var stripe = new Border { IsHitTestVisible = false };
                stripe.SetResourceReference(Border.BackgroundProperty, "PanelBackground");
                Grid.SetColumnSpan(stripe, headers.Length);
                Cell(stripe,0);
            }
            bool managed = m.Id is "ocria" or "paddle";
            bool weights = m.Id is "tess-fast" or "tess-best" or "easyocr";
            if (m.Id is "tess-fast" or "tess-best" && m.State == ModelState.NotInstalled)
            {
                var files = Files(m).Where(f => File.Exists(f.Path)).ToList();
                if (files.Count > 0)
                {
                    m.PrimaryDir = Path.GetDirectoryName(files[0].Path)!;
                    m.SizeBytes = files.Sum(f => new FileInfo(f.Path).Length);
                    m.State = files.Count == 2 ? ModelState.RuntimeMissing : ModelState.PartiallyInstalled;
                }
            }
            bool exists = Directory.Exists(m.PrimaryDir);
            bool local = managed || weights;
            bool available = m.State is ModelState.Ready or ModelState.Installed or ModelState.VerificationRequired;
            var name = Label(m.Name);
            name.ToolTip = m.Languages;
            Cell(name,0);
            Cell(Label(m.SizeBytes > 0 ? $"{m.SizeBytes/1048576d:F1} MiB" : "—"),1);
            Cell(Label(m.EngineIndex < 0 ? "Not integrated" : m.StateLabel),2);
            Button Add(int col, string caption, bool enabled, Func<Task> action)
            {
                var button = new Button { Content = caption, IsEnabled = enabled, FontSize = 11,
                    Padding = new Thickness(6,2,6,2), Margin = new Thickness(2) };
                button.Click += async (_, _) => await Run(action);
                Cell(button,col);
                return button;
            }
            Add(3, local ? available ? "Repair" : "Download" : "—",
                local && !(m.Id == "paddle" && _paddleState is "installed" or "ready"), async () =>
            {
                _cancel.Visibility = Visibility.Visible;
                _cancelSource = new();
                _downloadCommand = m.Id switch { "ocria" => "cancel_model", "paddle" => "paddle_cancel", _ => null };
                _message.Text = $"Downloading {m.Name}…";
                if (m.Id == "ocria") _message.Text = await _install() ? "OCRia ready" : "OCRia installation incomplete";
                else if (m.Id == "paddle") await InstallPaddle();
                else await Weights(m,true,_cancelSource.Token);
            });
            if (m.Id is "win-en" or "win-ar")
            {
                name.ToolTip = "Open Windows language settings";
                name.Cursor = System.Windows.Input.Cursors.Hand;
                name.MouseLeftButtonUp += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); }
                    catch (Exception ex) { _message.Text = ex.Message; }
                };
            }
            if (managed)
            {
                var menu = new System.Windows.Controls.ContextMenu();
                var import = new MenuItem { Header = "Offline import…" };
                import.Click += async (_, _) => await Run(m.Id == "ocria" ? ImportModel : ImportPaddle);
                menu.Items.Add(import);
                name.ContextMenu = menu;
                name.ToolTip = m.Languages + " · Right-click to import";
            }
            Add(4,"Verify",local && m.SizeBytes > 0 && m.State != ModelState.Available, async () =>
            {
                if (m.Id == "ocria") _message.Text = await _verify() ? "OCRia ready" : "Verification failed";
                else if (m.Id == "paddle") await VerifyPaddle();
                else
                {
                    await Weights(m,false,CancellationToken.None);
                    if (m.Id == "easyocr" && _easyVerify != null)
                        _message.Text = (await _easyVerify()).Split(". ")[0];
                }
            });
            Add(5,"Delete",managed ? exists : weights && Files(m).Any(f => File.Exists(f.Path)), async () =>
            {
                if (weights)
                {
                    if (MessageBox.Show(this,$"Remove {m.Name} weights?","Delete",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    if (m.Id == "easyocr") { _stopWorker(); _paddleReady = false; }
                    foreach (var file in Files(m)) File.Delete(file.Path);
                }
                else if (m.Id == "ocria") { await RemoveModel(); _paddleReady = false; }
                else await RemovePaddle();
                if (m.EngineIndex == _default && (weights || !Directory.Exists(m.PrimaryDir) || Size(m.PrimaryDir)==0))
                {
                    await SetDefault(0);
                    _message.Text = "Default model removed · Auto selected";
                }
            });
            Add(6,"Open Folder",local && exists, () => { OpenFolder(m.PrimaryDir); return Task.CompletedTask; });
            Add(7,m.EngineIndex == _default ? "Default" : "Set Default",available && m.EngineIndex != _default,
                () => SetDefault(m.EngineIndex));
        }
    }

    async Task SetDefault(int index)
    {
        if (_applyEngine == null) return;
        await _applyEngine(index);
        _default = index;
    }

    record Weight(string Path, string Url, string Hash);
    static IEnumerable<Weight> Files(ModelEntry model)
    {
        if (model.Id == "easyocr")
        {
            const string url = "https://github.com/JaidedAI/EasyOCR/releases/download/pre-v1.1.6/";
            yield return new(Path.Combine(ModelRegistry.EasyOcrDirectory,"craft_mlt_25k.pth"),url+"craft_mlt_25k.zip",
                "4A5EFBFB48B4081100544E75E1E2B57F8DE3D84F213004B14B85FD4B3748DB17");
            yield return new(Path.Combine(ModelRegistry.EasyOcrDirectory,"arabic.pth"),url+"arabic.zip",
                "2A9AFD42C374DEB98AED0B53C9B77D75E1D00D4E0501F3B0276C54190C89B1A8");
            yield break;
        }
        bool fast = model.Id == "tess-fast";
        var variant = fast ? "tessdata_fast" : "tessdata_best";
        var dir = Path.Combine(TesseractDirectory, variant);
        const string source = "https://raw.githubusercontent.com/tesseract-ocr/";
        yield return new(Path.Combine(dir,"ara.traineddata"),source+variant+"/main/ara.traineddata",fast
            ? "E3206D3DC87FD50C24A0FB9F01838615911D25168F4E64415244B67D2BB3E729"
            : "AB9D157D8E38CA00E7E39C7D5363A5239E053F5B0DBDB3167DDE9D8124335896");
        // Both packaged Arabic profiles share the same English fast weights.
        yield return new(Path.Combine(dir,"eng.traineddata"),source+"tessdata_fast/main/eng.traineddata",
            "7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2");
    }

    static readonly System.Net.Http.HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(20) };

    async Task Weights(ModelEntry m, bool install, CancellationToken token)
    {
        static async Task<bool> Valid(string path, string hash, CancellationToken token)
        {
            if (!File.Exists(path)) return false;
            await using var input = File.OpenRead(path);
            return Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(input, token)) == hash;
        }
        foreach (var f in Files(m))
        {
            var name = Path.GetFileName(f.Path);
            _message.Text = $"Checking {name}…";
            if (await Valid(f.Path,f.Hash,token)) continue;
            if (!install) throw new InvalidDataException($"{name} missing or different from packaged version");
            if (File.Exists(f.Path) && MessageBox.Show(this,$"Replace {name}? A backup will be kept.","Repair",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw new OperationCanceledException();
            Directory.CreateDirectory(Path.GetDirectoryName(f.Path)!);
            var temp = f.Path + "." + Guid.NewGuid().ToString("N");
            try
            {
                _message.Text = $"Downloading {name}…";
                await using (var stream = await Client.GetStreamAsync(f.Url,token))
                await using (var output = File.Create(temp))
                    await stream.CopyToAsync(output,token);
                if (f.Url.EndsWith(".zip"))
                {
                    File.Move(temp,temp+".zip");
                    using var zip = System.IO.Compression.ZipFile.OpenRead(temp+".zip");
                    var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing " + name);
                    if (entry.Length > 250000000) throw new InvalidDataException("Unexpected weight size");
                    await using var input = entry.Open();
                    await using var output = File.Create(temp);
                    await input.CopyToAsync(output,token);
                }
                if (!await Valid(temp,f.Hash,token)) throw new InvalidDataException($"SHA-256 mismatch for {name}");
                if (File.Exists(f.Path)) File.Replace(temp,f.Path,temp+".bak");
                else File.Move(temp,f.Path);
            }
            finally { File.Delete(temp); File.Delete(temp+".zip"); }
        }
        _message.Text = "Weights verified";
        if (m.Id != "easyocr")
        {
            var status = await _call(new { cmd = "tesseract_status" });
            if (!status.GetProperty(m.Id == "tess-fast" ? "fast" : "best").GetProperty("installed").GetBoolean())
                _message.Text = "Weights verified · Tesseract runtime missing";
        }
        else if (!ModelRegistry.EasyOcrProbe().RuntimePresent) _message.Text = "Weights verified · EasyOCR runtime missing";
    }

    static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }
    static long Size(string path) => Directory.Exists(path)
        ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;

    static string PaddleStateLabel(string state, bool inferenceReady) => state switch
    {
        "ready" => "Ready (files verified, ONNX sessions loaded)",
        "installed" => inferenceReady ? "Ready (files verified, ONNX sessions loaded)" : "Installed (files verified; run Verify (inference) for readiness)",
        "partial" => "Partially installed",
        "repair_required" => "Repair required",
        "not_installed" => "Not installed",
        "downloading" => "Downloading…",
        "failed" => "Failed",
        _ => "Verification required",
    };

    async Task RefreshPaddle()
    {
        try
        {
            var status = await _call(new { cmd = "paddle_status" });
            _paddleState = status.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String
                ? stateEl.GetString() ?? "unknown" : "unknown";
            if (_paddleState is not ("installed" or "ready")) _paddleReady = false;
        }
        catch (Exception ex) { _paddleState = "unknown"; _paddleReady = false; _message.Text = ex.Message; }
    }

    async Task VerifyPaddle()
    {
        _message.Text = "Verifying PaddleOCR files (size, SHA-256, YAML, dictionary) and loading both ONNX sessions…";
        try
        {
            var result = await _call(new { cmd = "paddle_verify" });
            _paddleReady = result.TryGetProperty("ready", out var readyEl) && readyEl.ValueKind == JsonValueKind.True;
            if (!_paddleReady && result.TryGetProperty("state", out var stateEl) && stateEl.ValueKind == JsonValueKind.String)
                _paddleState = stateEl.GetString() ?? _paddleState;
            if (_paddleReady) _paddleState = "ready";
            await RefreshPaddle();
            if (_paddleReady)
            {
                _message.Text = "PaddleOCR ready: files verified and both ONNX sessions loaded in the worker.";
            }
            else
            {
                var error = result.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "see PaddleOCR row";
                _message.Text = $"PaddleOCR not ready ({PaddleStateLabel(_paddleState, false)}): {error}";
            }
        }
        catch (Exception ex)
        {
            _paddleReady = false;
            _message.Text = $"PaddleOCR verification failed: {ex.Message}";
            await RefreshPaddle();
        }
    }

    async Task InstallPaddle()
    {
        if (_paddleState == "installed" || _paddleState == "ready")
        {
            _message.Text = "PaddleOCR files are already valid; nothing was downloaded. Use Remove first if you really want a fresh copy.";
            return;
        }
        try
        {
            _paddleState = "downloading";


            _message.Text = "Downloading only missing or corrupted PaddleOCR files (official PaddlePaddle repositories)…";
            await _call(new { cmd = "paddle_install" });
            var watch = Stopwatch.StartNew();
            long lastBytes = 0;
            double lastSeconds = 0;
            double speedMbPerSecond = 0;
            while (true)
            {
                var progress = await _call(new { cmd = "paddle_download_status" });
                var running = progress.GetProperty("running").GetBoolean();
                var bytes = progress.GetProperty("bytes").GetInt64();
                var total = progress.GetProperty("total").GetInt64();
                var stage = progress.GetProperty("stage").GetString() ?? "";
                var elapsed = watch.Elapsed.TotalSeconds;
                if (elapsed > lastSeconds && bytes >= lastBytes)
                {
                    var instantaneous = (bytes - lastBytes) / 1_000_000d / Math.Max(0.001, elapsed - lastSeconds);
                    speedMbPerSecond = speedMbPerSecond == 0 ? instantaneous : 0.7 * speedMbPerSecond + 0.3 * instantaneous;
                    lastBytes = bytes;
                    lastSeconds = elapsed;
                }
                if (total > 0)
                {
                    var eta = total > bytes && speedMbPerSecond > 0.01 ? (total - bytes) / 1_000_000d / speedMbPerSecond : 0;
                    _message.Text = $"{stage} · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB · {speedMbPerSecond:F1} MB/s · ~{eta:0}s remaining";
                }
                else _message.Text = $"{stage} · {bytes / 1_000_000d:F1} MB";
                if (!running)
                {
                    if (progress.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String)
                        throw new InvalidOperationException(errorEl.GetString());
                    break;
                }
                await Task.Delay(400);
            }
            _paddleReady = false;
            await RefreshPaddle();
            _message.Text = _paddleState == "installed"
                ? "PaddleOCR files installed and verified. Run Verify (inference) to confirm readiness."
                : $"Install finished but the model state is {PaddleStateLabel(_paddleState, false)}; see the PaddleOCR row.";
        }
        catch (Exception ex)
        {
            _message.Text = $"Install failed: {ex.Message} Valid existing files were preserved; partial downloads can resume on retry.";
            await RefreshPaddle();
        }

    }

    async Task RemovePaddle()
    {
        if (MessageBox.Show(this, $"Delete the PaddleOCR PP-OCRv5 model files?\n\n{PaddleDirectory}\n\nThis cannot be undone.",
                "Remove PaddleOCR model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            await _call(new { cmd = "paddle_remove" });
            _paddleReady = false;
            await RefreshPaddle();
            _message.Text = "PaddleOCR model files removed.";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    async Task ImportPaddle()
    {
        var dialog = new OpenFolderDialog { Title = "Select a folder with PaddleOCR files (det.onnx, det.yml, rec.onnx, rec.yml)" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Directory.CreateDirectory(PaddleDirectory);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(PaddleDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _paddleReady = false;
            await RefreshPaddle();
            _message.Text = $"Imported {copied} file(s). State: {PaddleStateLabel(_paddleState, false)}. Run Verify (inference) before OCR.";
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }

    async Task RemoveModel()
    {
        if (MessageBox.Show(this, $"Delete the installed OCRia-nano model files?\n\n{ModelDirectory}\n\n" +
                "The Windows OCR engine still works after removal. This cannot be undone.",
                "Remove model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            if (Directory.Exists(ModelDirectory)) Directory.Delete(ModelDirectory, true);
            _message.Text = Directory.Exists(ModelDirectory) ? "Some files could not be deleted; close the application and try again." : "Model files removed.";
            Refresh();
        }
        catch (Exception ex)
        {
            _message.Text = $"Removal failed: {ex.Message}";
        }
    }

    async Task ImportModel()
    {
        var dialog = new OpenFolderDialog { Title = "Select a folder with OCRia-nano 1.5.0 files" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Directory.CreateDirectory(ModelDirectory);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(ModelDirectory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _message.Text = $"Imported {copied} file(s). Verifying integrity…";
            _message.Text = await _verify() ? "Imported model verified and ready." : "Import copied files but verification failed. See the status bar.";
            Refresh();
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }
}
