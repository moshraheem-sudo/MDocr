using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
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

/// <summary>Compact registry-backed manager for local and system OCR engines.</summary>
public sealed partial class ModelManagerWindow : Window
{
    // Must match the persisted engine selector indices.
    static readonly string[] EngineNames =
    [
        "Auto (hybrid)", "OCRia-nano 1.5", "PaddleOCR PP-OCRv5 Arabic", "Windows OCR Arabic", "Windows OCR English", "Native PDF text", "Compare engines", "Tesseract Arabic Fast", "Tesseract Arabic Best", "EasyOCR Arabic", "Tesseract Standard", "EasyOCR Arabic + English", "EasyOCR English", "PaddleOCR PP-OCRv5 English", "Squiddle PP-OCRv6 Tiny", "Squiddle PP-OCRv6 Small", "Squiddle PP-OCRv6 Medium", "Nuqta Arabic OCR 0.8B Q4_K_M", "Nuqta Arabic OCR 4B Q4_K_M (Advanced)"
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
    readonly Func<int,Task<string>>? _easyVerify;
    readonly Func<int,string,CancellationToken,Task<string>>? _nuqtaVerify;
    readonly Func<Task>? _stopNuqta;
    string _paddleState = "unknown";
    bool _paddleReady;

    public ModelManagerWindow(Func<Task<bool>> verify, Func<Task<bool>> install, Func<bool> ready,
        Action stopWorker, Func<object, Task<JsonElement>> call, Func<int, Task>? applyEngine = null, int defaultEngine = 0,
        Func<int,Task<string>>? easyVerify = null, Func<int,string,CancellationToken,Task<string>>? nuqtaVerify = null,
        Func<Task>? stopNuqta = null)
    {
        _verify = verify; _install = install; _ready = ready; _stopWorker = stopWorker; _applyEngine = applyEngine; _call = call; _easyVerify = easyVerify;
        _nuqtaVerify = nuqtaVerify; _stopNuqta = stopNuqta;
        Title = "Model Manager"; Width = 1160; Height = 560; MinWidth = 980; MinHeight = 340;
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
        foreach (var (caption, action) in new (string,Func<Task>)[] { ("Storage…",Storage) })
        {
            var button = new Button { Content = caption, FontSize = 11 };
            button.Click += async (_,_) => await Run(action);
            DockPanel.SetDock(button,Dock.Right);
            footer.Children.Add(button);
        }
        AddSetupActions(footer);
        root.Children.Add(new ScrollViewer { Content = _table, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalContentAlignment = System.Windows.HorizontalAlignment.Stretch });
        Closing += (_, e) => e.Cancel = _busy;
        Loaded += async (_, _) => await Run(async () =>
        {
            _languages = (await WindowsOcr.InstalledLanguagesAsync()).ToList();
            await RefreshPaddle();
        });
    }

    readonly Grid _table = new();
    readonly Button _cancel = new() { Content = "Cancel", Visibility = Visibility.Collapsed };
    List<string> _languages = [];
    int _default;
    internal Func<string>? ProgressSource { get; set; }
    void AddSetupActions(DockPanel footer)
    {
        foreach (var (caption,action) in new (string,Func<Task>)[]
            { ("Runtime Manager…",() => { new RuntimeManagerWindow { Owner = this }.ShowDialog(); return Task.CompletedTask; }),
              (File.Exists(NuqtaWorker.ServerPath) ? "Remove llama.cpp CPU runtime" : "Install llama.cpp CPU runtime…",SetupNuqtaRuntime) })
        {
            var button = new Button { Content=caption, FontSize=11 };
            button.Click += async (_,_) => await Run(action);
            DockPanel.SetDock(button,Dock.Right); footer.Children.Add(button);
        }
    }

    async Task SetupNuqtaRuntime()
    {
        var target = NuqtaWorker.RuntimeDirectory;
        if (File.Exists(NuqtaWorker.ServerPath))
        {
            if (MessageBox.Show(this,$"Remove the optional llama.cpp CPU runtime from:\n{target}?\nNuqta model weights will remain installed.","Remove runtime",MessageBoxButton.YesNo,MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            if (_stopNuqta is not null) await _stopNuqta();
            Directory.Delete(target,true);
            _message.Text = "llama.cpp CPU runtime removed; model weights were kept.";
            return;
        }
        if (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.X64 ||
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            throw new PlatformNotSupportedException("The selected llama.cpp package supports Windows x64 only; no compatible accelerator/runtime package is available.");

        const string url = "https://github.com/ggml-org/llama.cpp/releases/download/b13159/llama-b13159-bin-win-cpu-x64.zip";
        const long pinnedSize = 25_740_929;
        using (var head = new HttpRequestMessage(HttpMethod.Head,url))
        using (var response = await Client.SendAsync(head))
        {
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength != pinnedSize)
                throw new InvalidDataException("The official llama.cpp release size changed; refusing an unreviewed runtime package.");
        }
        var available = NuqtaWorker.AvailablePhysicalRamBytes();
        EnsureNuqtaDiskReserve(Path.GetDirectoryName(target)!,pinnedSize);
        if (MessageBox.Show(this,$"Install the separate llama.cpp b13159 Windows x64 CPU runtime?\nDownload: {pinnedSize:N0} bytes (24.5 MiB), plus extracted files.\nHardware: x64 CPU, 2 inference threads; no CUDA/Vulkan runtime.\nMemory is model-dependent: 0.8B ~1.6 GB; 4B ~6 GB. Available now: {available/1073741824d:F1} GB.\nLicense: MIT. The runtime and its license stay under the data directory and are excluded from published app files.\n\nThe release does not publish a SHA-256 digest; installation checks its pinned official URL/version and exact byte length, then records the downloaded archive SHA-256.","Install optional runtime",MessageBoxButton.YesNo,MessageBoxImage.Question) != MessageBoxResult.Yes) return;

        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        var tokenSource = new CancellationTokenSource();
        _cancelSource = tokenSource; _cancel.Visibility = Visibility.Visible;
        var token = tokenSource.Token;
        var archive = Path.Combine(parent,"llama-b13159-cpu.zip.part");
        var extract = Path.Combine(parent,".llama-b13159-stage-"+Guid.NewGuid().ToString("N"));
        var install = Path.Combine(parent,".llama-b13159-ready-"+Guid.NewGuid().ToString("N"));
        try
        {
            using var response = await Client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength != pinnedSize) throw new InvalidDataException("llama.cpp runtime response size did not match the verified release metadata.");
            await using (var input = await response.Content.ReadAsStreamAsync(token))
            await using (var output = new FileStream(archive,FileMode.Create,FileAccess.Write,FileShare.None,131072,true))
            {
                var buffer = new byte[131072]; long done = 0; int read;
                while ((read = await input.ReadAsync(buffer,token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0,read),token); done += read;
                    if (done > pinnedSize) throw new InvalidDataException("Runtime archive exceeded its pinned release size.");
                    _message.Text = $"Downloading llama.cpp CPU runtime · {done:N0}/{pinnedSize:N0} bytes · {done*100d/pinnedSize:F1}%";
                }
                if (done != pinnedSize) throw new InvalidDataException("Incomplete llama.cpp CPU runtime download.");
            }
            string archiveHash;
            await using (var archiveStream = File.OpenRead(archive))
                archiveHash = Convert.ToHexString(await SHA256.HashDataAsync(archiveStream,token));
            Directory.CreateDirectory(extract);
            ZipFile.ExtractToDirectory(archive,extract);
            var server = Directory.EnumerateFiles(extract,"llama-server.exe",SearchOption.AllDirectories).FirstOrDefault()
                ?? throw new InvalidDataException("Official archive does not contain llama-server.exe.");
            var sourceDir = Path.GetDirectoryName(server)!;
            Directory.Move(sourceDir,install);
            var licensePath = Path.Combine(install,"LICENSE");
            if (!File.Exists(licensePath))
            {
                var license = await Client.GetStringAsync("https://raw.githubusercontent.com/ggml-org/llama.cpp/b13159/LICENSE",token);
                await File.WriteAllTextAsync(licensePath,license,token);
            }
            await File.WriteAllTextAsync(Path.Combine(install,"SOURCE.json"),JsonSerializer.Serialize(new
            {
                project = "ggml-org/llama.cpp", release = "b13159", package = Path.GetFileName(url),
                url, bytes = pinnedSize, archiveSha256 = archiveHash, license = "MIT", installedUtc = DateTime.UtcNow
            },new JsonSerializerOptions { WriteIndented = true }),token);
            if (_stopNuqta is not null) await _stopNuqta();
            if (Directory.Exists(target)) Directory.Move(target,target+".previous-"+DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            Directory.Move(install,target);
            _message.Text = "llama.cpp CPU runtime installed separately. Nuqta Verify will check model compatibility by real inference.";
        }
        finally
        {
            _cancel.Visibility = Visibility.Collapsed; _cancelSource = null; tokenSource.Dispose();
            try { if (File.Exists(archive)) File.Delete(archive); } catch { }
            try { if (Directory.Exists(extract)) Directory.Delete(extract,true); } catch { }
            try { if (Directory.Exists(install)) Directory.Delete(install,true); } catch { }
        }
    }
    async Task<bool> InstallOcria()
    {
        var run = _install();
        while (!run.IsCompleted)
        {
            if (ProgressSource != null) _message.Text = ProgressSource();
            await Task.WhenAny(run,Task.Delay(300));
        }
        return await run;
    }

        bool _busy;
    readonly HashSet<string> _verified = [], _broken = [];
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
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        _table.ColumnDefinitions.Clear();
        string[] headers = ["Model","Language","Size","Status","Download/Install","Verify","Delete","Open Folder","Set Default"];
        void Cell(FrameworkElement element, int col)
        {
            Grid.SetColumn(element, col);
            Grid.SetRow(element, _table.RowDefinitions.Count - 1);
            _table.Children.Add(element);
        }
        TextBlock Label(string text) => new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = text, FontSize = 11, Margin = new Thickness(6,5,6,5),
            VerticalAlignment = VerticalAlignment.Center };
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int i = 0; i < headers.Length; i++)
        {
            _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(new double[] { 2.6,1.7,1.15,1.35,1.25,.7,.65,1,1 }[i], GridUnitType.Star) });
            var title = Label(headers[i]);
            title.FontWeight = FontWeights.Bold;
            title.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            Cell(title,i);
        }
        var entries = ModelRegistry.Build(_ready(), _paddleState, _languages)
            .Where(m => m.Id != "auto" && m.Id != "compare")
            .OrderBy(m => m.EngineIndex < 0 ? int.MaxValue : m.EngineIndex).ToList();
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
            bool managed = m.Id is "ocria" or "paddle" or "paddle-en" or "sq-tiny" or "sq-small" or "sq-medium" or "nuqta-0.8b" or "nuqta-4b";
            bool tesseract = m.Id.StartsWith("tess-");
            bool easy = m.Id.StartsWith("easy");
            bool nuqta = m.Id.StartsWith("nuqta-");
            bool weights = easy || tesseract || nuqta;
            if (m.Id == "paddle")
            {
                var files = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
                    .Select(f => Path.Combine(PaddleDirectory,f)).Where(File.Exists).ToList();
                m.SizeBytes = files.Sum(f => new FileInfo(f).Length);
                var allFiles = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
                    .Select(f => Path.Combine(PaddleDirectory,f)).ToList();
                m.State = _paddleReady ? ModelState.Ready
                    : _paddleState == "repair_required" ? ModelState.RepairRequired
                    : files.Count == 5 && ModelRegistry.VerificationReceiptValid(PaddleDirectory, "paddle", allFiles) ? ModelState.Ready
                    : files.Count == 5 ? ModelState.VerificationRequired
                    : files.Count > 0 ? ModelState.PartiallyInstalled : ModelState.NotInstalled;
            }
            if (m.Id == "ocria" && !_ready())
                m.State = m.SizeBytes == 0 ? ModelState.NotInstalled
                    : File.Exists(Path.Combine(ModelDirectory,"manifest.json")) ? ModelState.VerificationRequired : ModelState.PartiallyInstalled;
            if (tesseract)
            {
                var profileFiles = Files(m).ToList();
                var files = profileFiles.Where(f => File.Exists(f.Path)).ToList();
                m.PrimaryDir = Path.GetDirectoryName(profileFiles[0].Path)!;
                m.SizeBytes = files.Sum(f => new FileInfo(f.Path).Length) + (m.Id == "tess-standard" ? Size(ModelRegistry.TesseractExe) + Size(Path.Combine(Path.GetDirectoryName(ModelRegistry.TesseractExe)!,"libtesseract-5.dll")) : 0);
                var runtimePresent = File.Exists(ModelRegistry.TesseractExe) && File.Exists(Path.Combine(Path.GetDirectoryName(ModelRegistry.TesseractExe)!,"libtesseract-5.dll"));
                m.State = files.Count == profileFiles.Count
                    ? runtimePresent ? ModelState.Installed : ModelState.RuntimeMissing
                    : m.SizeBytes > 0 ? ModelState.PartiallyInstalled : ModelState.NotInstalled;
                if (files.Count < profileFiles.Count && runtimePresent && m.SizeBytes > 0)
                    m.State = ModelState.RepairRequired;
            }
            bool local = managed || weights;
            if (weights && !nuqta && (m.State is ModelState.Installed or ModelState.VerificationRequired) &&
                (_verified.Contains(m.Id) || ModelRegistry.VerificationReceiptValid(m.PrimaryDir, m.Id, Files(m).Select(f => f.Path))))
                m.State = ModelState.Ready;
            if (PaddleProfileOf(m.Id) is { } receiptProfile && m.State == ModelState.Installed &&
                ModelRegistry.VerificationReceiptValid(m.PrimaryDir, m.Id, PaddleProfileFiles(receiptProfile)))
                m.State = ModelState.Ready;
            if (_broken.Contains(m.Id) && m.SizeBytes > 0) m.State = ModelState.RepairRequired;
            bool available = m.State == ModelState.Ready || managed && m.State == ModelState.Installed;
            bool missing = m.State is ModelState.NotInstalled or ModelState.PartiallyInstalled or ModelState.RepairRequired or ModelState.RuntimeMissing ||
                (easy && Files(m).Any(f => !File.Exists(f.Path)));
            var name = Label(m.Name);
            name.ToolTip = m.Languages;
            Cell(name,0);
            Cell(Label(m.Languages),1);
            var requiredNuqtaBytes = m.Id switch { "nuqta-0.8b" => 764_582_208L, "nuqta-4b" => 3_572_099_072L, _ => 0L };
            var sizeText = requiredNuqtaBytes > 0
                ? $"{m.SizeBytes/1048576d:F1} / {requiredNuqtaBytes/1048576d:F1} MiB"
                : m.SizeBytes > 0 ? $"{m.SizeBytes/1048576d:F1} MiB" : "—";
            Cell(Label(sizeText),2);
            Cell(Label(m.EngineIndex < 0 ? "System" : m.StateLabel),3);
            Button Add(int col, string caption, bool enabled, Func<Task> action)
            {
                var button = new Button { Content = caption, IsEnabled = enabled, FontSize = 11,
                    Padding = new Thickness(6,2,6,2), Margin = new Thickness(2) };
                button.Click += async (_, _) => await Run(action);
                Cell(button,col);
                return button;
            }
            Add(4, local ? (missing ? "Download" : "Install/Repair") : m.Id.StartsWith("win-") ? "Languages…" : "—",
                local || m.Id.StartsWith("win-"), async () =>
            {
                if (!local) { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true }); return; }
                _verified.Remove(m.Id);
                _cancel.Visibility = Visibility.Visible;
                _cancelSource = new();
                _downloadCommand = m.Id switch { "ocria" => "cancel_model", "paddle" or "paddle-en" or "sq-tiny" or "sq-small" or "sq-medium" => "paddle_cancel", _ => null };
                _message.Text = $"Downloading {m.Name}…";
                if (m.Id == "ocria")
                {
                    if (m.SizeBytes > 0 && await _verify()) _message.Text = "OCRia verified";
                    else _message.Text = await InstallOcria() ? "OCRia ready" : "OCRia installation incomplete";
                }
                else if (m.Id == "paddle")
                {
                    await InstallPaddle();
                }
                else if (PaddleProfileOf(m.Id) is { } downloadProfile)
                {
                    await InstallPaddleProfile(downloadProfile, m);
                }
                else
                {
                    if ((easy && !ModelRegistry.EasyOcrProbe().RuntimePresent) ||
                        (tesseract && (!File.Exists(ModelRegistry.TesseractExe) || !File.Exists(Path.Combine(Path.GetDirectoryName(ModelRegistry.TesseractExe)!, "libtesseract-5.dll")))))
                    {
                        if (MessageBox.Show(this, $"{m.Name} needs its optional runtime. Open Runtime Manager to install it?", "Runtime required", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                            new RuntimeManagerWindow { Owner = this }.ShowDialog();
                    }
                    await Weights(m,true,_cancelSource.Token);
                }
                _broken.Remove(m.Id);
                await RefreshPaddle();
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
            if (local)
            {
                name.ToolTip = m.Languages + " · Right-click to add/import a model folder";
                var menu = new System.Windows.Controls.ContextMenu();
                var import = new MenuItem { Header = "Add model from folder…" };
                import.Click += async (_,_) => await Run(() => ImportModelFolder(m));
                menu.Items.Add(import); name.ContextMenu = menu;
            }
            Add(5,"Verify",local && !missing && (managed || weights || m.Id == "paddle"), async () =>
            {
                _verified.Remove(m.Id);
                string? verificationMessage = null;
                try
                {
                    if (m.Id == "ocria")
                    {
                        if (!await _verify()) throw new InvalidDataException("OCRia verification failed");
                    }
                    else if (m.Id == "paddle")
                    {
                        await VerifyPaddle();
                        if (!_paddleReady) throw new InvalidDataException(_message.Text);
                    }
                    else if (PaddleProfileOf(m.Id) is { } verifyProfile)
                    {
                        if (!await VerifyPaddleProfile(verifyProfile, m)) throw new InvalidDataException(_message.Text);
                    }
                    else if (tesseract)
                    {
                        await Weights(m,false,CancellationToken.None);
                        await VerifyTesseract(m);
                    }
                    else if (easy)
                    {
                        await Weights(m,false,CancellationToken.None);
                        if (_easyVerify == null) throw new InvalidOperationException("EasyOCR verifier is unavailable");
                        await _easyVerify(m.EngineIndex);
                    }
                    else if (nuqta)
                    {
                        await Weights(m,false,CancellationToken.None);
                        if (_nuqtaVerify is null) throw new InvalidOperationException("Nuqta benchmark verifier is unavailable");
                        var autoCorpus = new[]
                        {
                            Path.Combine(AppContext.BaseDirectory, "corpus"),
                            Path.Combine(ModelRegistry.DataDirectory, "corpus"),
                            Path.Combine(Directory.GetCurrentDirectory(), "work", "corpus")
                        }.FirstOrDefault(d =>
                            File.Exists(Path.Combine(d, "ar-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "en-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "mixed-scan.pdf")) &&
                            File.Exists(Path.Combine(d, "ground_truth.json")));
                        if (autoCorpus is null)
                            throw new InvalidOperationException("Benchmark corpus (ar-scan.pdf, en-scan.pdf, mixed-scan.pdf, ground_truth.json) not found in data\\corpus or work\\corpus.");
                        _cancelSource = new CancellationTokenSource();
                        _cancel.Visibility = Visibility.Visible;
                        verificationMessage = await _nuqtaVerify(m.EngineIndex, autoCorpus, _cancelSource.Token);
                    }
                    _verified.Add(m.Id);
                    _broken.Remove(m.Id);
                    _message.Text = verificationMessage ?? (m.Name + " verified");
                    if (weights && !nuqta)
                    {
                        try { ModelRegistry.WriteVerificationReceipt(m.PrimaryDir, m.Id, Files(m).Select(f => f.Path)); }
                        catch (Exception ex) { _message.Text += $" Verification receipt not saved ({ex.Message}); verification may be requested again after restart."; }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { _broken.Add(m.Id); throw; }
            });
            Add(6,"Delete",managed && m.SizeBytes > 0 || weights && m.SizeBytes > 0 || m.Id == "paddle" && m.SizeBytes > 0, async () =>
            {
                if (weights)
                {
                    if (MessageBox.Show(this,m.Id.StartsWith("easy") ? "Remove shared EasyOCR weights? Other EasyOCR language rows that use these files will also need installation again." : $"Remove {m.Name} weights and its MOSS benchmark receipt? The separately installed llama.cpp runtime is kept.","Delete",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                    if (easy) _stopWorker();
                    if (tesseract) _stopWorker();
                    if (nuqta) { _stopWorker(); if (_stopNuqta is not null) await _stopNuqta(); }
                    foreach (var file in Files(m))
                    {
                        if (!File.Exists(file.Path)) continue;
                        if (easy && file.Path.EndsWith("craft_mlt_25k.pth") &&
                            (m.Id == "easy-en" ? File.Exists(Path.Combine(ModelRegistry.EasyOcrDirectory,"arabic.pth")) || File.Exists(Path.Combine(ModelRegistry.EasyOcrDirectory,"english_g2.pth"))
                                : File.Exists(Path.Combine(ModelRegistry.EasyOcrDirectory,"english_g2.pth")))) continue;
                        File.Delete(file.Path);
                        if (m.Id == "tess-standard") File.Delete(file.Path+".sha256");
                    }
                    if (nuqta)
                    {
                        foreach (var file in Files(m))
                        {
                            var directory = Path.GetDirectoryName(file.Path)!;
                            var prefix = Path.GetFileName(file.Path) + ".";
                            foreach (var leftover in Directory.Exists(directory)
                                ? Directory.EnumerateFiles(directory).Where(path => Path.GetFileName(path).StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                                : Array.Empty<string>()) File.Delete(leftover);
                        }
                        var benchPath = Path.Combine(m.PrimaryDir, "moss-benchmark.json");
                        if (File.Exists(benchPath)) File.Delete(benchPath);
                    }
                    try { File.Delete(ModelRegistry.VerificationReceiptPath(m.PrimaryDir, m.Id)); } catch { }
                    _verified.Clear(); _broken.Clear();
                }
                else if (m.Id == "ocria") await RemoveModel();
                else if (m.Id == "paddle") await RemovePaddle();
                else if (PaddleProfileOf(m.Id) is { } removeProfile) await RemovePaddleProfile(removeProfile, m);
                bool profileRemoved = PaddleProfileOf(m.Id) is { } removedProfile && !File.Exists(Path.Combine(ProfileDirectory(removedProfile),"rec.onnx"));
                bool removedDefault = weights ? Files(m).All(f => !File.Exists(f.Path))
                    : m.Id == "ocria" ? !File.Exists(Path.Combine(ModelDirectory,"manifest.json"))
                    : m.Id == "paddle" && !File.Exists(Path.Combine(PaddleDirectory,"det.onnx")) || profileRemoved;
                if ((m.EngineIndex == _default || (m.EngineIndex is 9 or 11 or 12 && _default is 9 or 11 or 12)) && removedDefault)
                {
                    await SetDefault(0);
                    _message.Text = "Default model removed · Auto selected";
                }
            });
            Add(7,"Open Folder",local && !string.IsNullOrWhiteSpace(m.PrimaryDir), () => { OpenFolder(m.PrimaryDir); return Task.CompletedTask; });
            Add(8,m.EngineIndex < 0 ? "—" : m.EngineIndex == _default ? "Default" : "Set Default",available && m.EngineIndex >= 0 && m.EngineIndex != _default,
                () => SetDefault(m.EngineIndex));
        }
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var specialEntries = new[]
        {
            new ModelEntry { Id="auto",Name="Auto (hybrid)",Languages="PDF text + installed OCR",EngineIndex=0,State=ModelState.Ready },
            new ModelEntry { Id="compare",Name="Compare engines",Languages="Installed OCR engines",EngineIndex=6,State=ModelState.Ready }
        };
        foreach (var special in specialEntries)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
            var label=Label(special.Name); Cell(label,0);
            Cell(Label(special.Languages),1); Cell(Label("—"),2); Cell(Label("System"),3);
            void SpecialButton(int col,string caption,bool enabled,Func<Task> action)
            {
                var button=new Button { Content=caption,IsEnabled=enabled,FontSize=11,Padding=new Thickness(6,2,6,2),Margin=new Thickness(2) };
                button.Click+=async (_,_)=>await Run(action); Cell(button,col);
            }
            SpecialButton(4,"—",false,()=>Task.CompletedTask); SpecialButton(5,"—",false,()=>Task.CompletedTask);
            SpecialButton(6,"—",false,()=>Task.CompletedTask); SpecialButton(7,"—",false,()=>Task.CompletedTask);
            SpecialButton(8,special.EngineIndex == _default ? "Default" : "Set Default",special.EngineIndex != _default,
                () => SetDefault(special.EngineIndex));
        }
        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var defaultStripe = new Border { Padding = new Thickness(6,7,6,7), Margin = new Thickness(0,8,0,0) };
        defaultStripe.SetResourceReference(Border.BackgroundProperty,"PanelBackground");
        Grid.SetColumnSpan(defaultStripe,headers.Length);
        Grid.SetRow(defaultStripe,_table.RowDefinitions.Count-1);
        _table.Children.Add(defaultStripe);
        var defaultName = Label($"Default model · {EngineNames[_default]}");
        defaultName.FontWeight = FontWeights.SemiBold;
        Grid.SetColumn(defaultName,0); Grid.SetColumnSpan(defaultName,headers.Length);
        Grid.SetRow(defaultName,_table.RowDefinitions.Count-1); _table.Children.Add(defaultName);
    }

    async Task SetDefault(int index)
    {
        if (_applyEngine == null) return;
        await _applyEngine(index);
        _default = index;
    }

    record Weight(string Path, string Url, string Hash, string Algorithm = "SHA256", long? ExpectedBytes = null);
    static IEnumerable<Weight> Files(ModelEntry model)
    {
        if (model.Id == "nuqta-0.8b")
        {
            const string nuqta08BaseUrl = "https://huggingface.co/SalahALHaismawi/Nuqta-Arabic-OCR-0.8B-GGUF/resolve/main/";
            yield return new(Path.Combine(ModelRegistry.Nuqta08Directory,"nuqta-ocr-0.8b-Q4_K_M.gguf"),nuqta08BaseUrl+"nuqta-ocr-0.8b-Q4_K_M.gguf","e68f6da1531330fa499e30f4b8d240936299ee6e1e2865dd01aa8ec482960f07",ExpectedBytes:559_595_520);
            yield return new(Path.Combine(ModelRegistry.Nuqta08Directory,"nuqta-ocr-0.8b-mmproj-f16.gguf"),nuqta08BaseUrl+"nuqta-ocr-0.8b-mmproj-f16.gguf","ca24aaf3a572147676411ba661f754eeadb66aa1daf8d133dc001e556370ed41",ExpectedBytes:204_986_688);
            yield break;
        }
        if (model.Id == "nuqta-4b")
        {
            const string nuqta4bBaseUrl = "https://huggingface.co/SalahALHaismawi/Nuqta-Arabic-OCR-4B-GGUF/resolve/main/";
            yield return new(Path.Combine(ModelRegistry.Nuqta4bDirectory,"nuqta-ocr-4b-Q4_K_M.gguf"),nuqta4bBaseUrl+"nuqta-ocr-4b-Q4_K_M.gguf","f404e54dbedd6984058b512c5401fa3288b3debf14f4213cd1bc2ce31e961e5e",ExpectedBytes:2_899_676_000);
            yield return new(Path.Combine(ModelRegistry.Nuqta4bDirectory,"nuqta-ocr-4b-mmproj-f16.gguf"),nuqta4bBaseUrl+"nuqta-ocr-4b-mmproj-f16.gguf","69499fb23498321a16c6467084e55cf9a294d69b49809c8b962df5db4ab11026",ExpectedBytes:672_423_072);
            yield break;
        }
        if (model.Id.StartsWith("easy"))
        {
            const string url = "https://github.com/JaidedAI/EasyOCR/releases/download/pre-v1.1.6/";
            yield return new(Path.Combine(ModelRegistry.EasyOcrDirectory,"craft_mlt_25k.pth"),url+"craft_mlt_25k.zip",
                "2F8227D2DEF4037CDB3B34389DCF9EC1","MD5");
            if (model.Id == "easy-en")
            {
                yield return new(Path.Combine(ModelRegistry.EasyOcrDirectory,"english_g2.pth"),
                    "https://github.com/JaidedAI/EasyOCR/releases/download/v1.3/english_g2.zip",
                    "5864788E1821BE9E454EC108D61B887D","MD5");
                yield break;
            }
            yield return new(Path.Combine(ModelRegistry.EasyOcrDirectory,"arabic.pth"),url+"arabic.zip",
                "993074555550E4E06A6077D55FF0449A","MD5");
            yield break;
        }
        bool fast = model.Id == "tess-fast";
        var variant = model.Id == "tess-standard" ? "standard" : fast ? "tessdata_fast" : "tessdata_best";
        var dir = Path.Combine(TesseractDirectory, variant);
        const string source = "https://raw.githubusercontent.com/tesseract-ocr/";
        var baseUrl = model.Id == "tess-standard" ? source+"tessdata/4.1.0/" : source+variant+"/main/";
        var standard = model.Id == "tess-standard";
        var araHash = standard ? "" : fast
            ? "E3206D3DC87FD50C24A0FB9F01838615911D25168F4E64415244B67D2BB3E729"
            : "AB9D157D8E38CA00E7E39C7D5363A5239E053F5B0DBDB3167DDE9D8124335896";
        yield return new(Path.Combine(dir,"ara.traineddata"),baseUrl+"ara.traineddata",araHash);
        // Both packaged Arabic profiles share the same English fast weights.
        yield return new(Path.Combine(dir,"eng.traineddata"),standard
            ? source+"tessdata/4.1.0/eng.traineddata" : source+"tessdata_fast/main/eng.traineddata",
            standard ? "" : "7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2");
    }

    static readonly System.Net.Http.HttpClient Client = new() { Timeout = TimeSpan.FromMinutes(20) };
    static ModelManagerWindow() => Client.DefaultRequestHeaders.UserAgent.ParseAdd("MOSS-OCR-Studio/1.0");

    static void EnsureNuqtaDiskReserve(string directory,long downloadBytes)
    {
        var root = Path.GetPathRoot(Path.GetFullPath(directory));
        if (string.IsNullOrEmpty(root)) throw new IOException("Cannot determine the destination drive for the optional Nuqta files.");
        var free = new DriveInfo(root).AvailableFreeSpace;
        const long safeReserve = 10L * 1024 * 1024 * 1024;
        if (free < checked(downloadBytes + safeReserve))
            throw new IOException($"Nuqta download requires {downloadBytes:N0} bytes plus the existing 10 GB Safe Mode disk reserve; {free:N0} bytes are free on {root}.");
    }

    async Task Weights(ModelEntry m, bool install, CancellationToken token)
    {
        var downloads = new List<(Weight File,long Bytes)>();
        var expectedHashes = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        if (m.Id.StartsWith("tess-") && (!File.Exists(ModelRegistry.TesseractExe) || !File.Exists(Path.Combine(Path.GetDirectoryName(ModelRegistry.TesseractExe)!,"libtesseract-5.dll"))))
            throw new InvalidOperationException("Select a Tesseract 5 runtime in Model Manager before installing its language profile.");
        foreach (var file in Files(m))
        {
            var f = file;
            var expected = m.Id == "tess-standard" ? await StandardHash(f,install,token) : f.Hash;
            if (m.Id == "tess-standard" && expected.Length == 0)
                throw new InvalidDataException("Official Tesseract Standard profile checksum could not be resolved; no files were changed.");
            expectedHashes[f.Path] = expected;
            if (await Valid(f.Path,expected,token,f.Algorithm))
            {
                continue;
            }
            if (!install) throw new InvalidDataException(Path.GetFileName(f.Path)+" missing or corrupt");
            using var head = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Head,f.Url);
            using var info = await Client.SendAsync(head,token);
            info.EnsureSuccessStatusCode();
            var size = info.Content.Headers.ContentLength ?? throw new IOException("Server did not declare download size");
            if (size <= 0) throw new InvalidDataException("Server returned an invalid model size");
            if (f.ExpectedBytes is long expectedBytes && size != expectedBytes)
                throw new InvalidDataException($"Official artifact size changed for {Path.GetFileName(f.Path)}: expected {expectedBytes:N0} bytes, got {size:N0}; no files were changed.");
            downloads.Add((f,size));
        }
        var total = downloads.Sum(x => x.Bytes);
        if (total > 0 && m.Id.StartsWith("nuqta-",StringComparison.Ordinal))
            EnsureNuqtaDiskReserve(Path.GetDirectoryName(downloads[0].File.Path)!,total);
        var availableRam = NuqtaWorker.AvailablePhysicalRamBytes();
        var details = m.Id == "nuqta-0.8b"
            ? $"\nLicense: Apache-2.0. Required files: 0.8B Q4_K_M GGUF 559,595,520 B + mmproj-f16 204,986,688 B. Published RAM need: about 1.6 GB. Hardware: Windows x64 CPU, 2 threads. Available physical RAM now: {availableRam/1073741824d:F1} GB; Safe Mode requires model estimate plus 3,253 MiB reserve. Install the llama.cpp runtime separately."
            : m.Id == "nuqta-4b"
                ? $"\nLicense: Apache-2.0. Advanced profile. Required files: 4B Q4_K_M GGUF 2,899,676,000 B + mmproj-f16 672,423,072 B. Published RAM need: about 6 GB. Hardware: Windows x64 CPU, 2 threads. Available physical RAM now: {availableRam/1073741824d:F1} GB; Safe Mode requires model estimate plus 3,253 MiB reserve. This profile is optional and not the default. Install the llama.cpp runtime separately."
                : " Runtime setup is separate.";
        var filePlan = downloads.Count == 0 ? "" : "\n\nFiles to download:\n" + string.Join("\n",downloads.Select(item => $"{Path.GetFileName(item.File.Path)} — {item.Bytes:N0} bytes"));
        if (total > 0 && MessageBox.Show(this,$"Download {total:N0} bytes ({total/1048576d:F2} MiB) of missing files?{filePlan}{details}",
            m.Name,MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw new OperationCanceledException();
        if (total > 0 && m.Id.StartsWith("nuqta-",StringComparison.Ordinal))
        {
            Directory.CreateDirectory(m.PrimaryDir);
            var benchPath = Path.Combine(m.PrimaryDir,"moss-benchmark.json");
            if (File.Exists(benchPath)) File.Delete(benchPath);
        }
        long done = 0;
        var clock = Stopwatch.StartNew();
        foreach (var (f,bytes) in downloads)
        {
            var name = Path.GetFileName(f.Path);
            if (File.Exists(f.Path) && MessageBox.Show(this,$"Replace {name}? A backup will be kept.","Repair",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) throw new OperationCanceledException();
            Directory.CreateDirectory(Path.GetDirectoryName(f.Path)!);
            var temp = f.Path + "." + Guid.NewGuid().ToString("N");
            try
            {
                _message.Text = $"Downloading {name}…";
                await Transfer(f,temp,total,done,clock,token);
                if (new FileInfo(temp).Length != bytes) throw new InvalidDataException("Incomplete download");
                done += bytes;
                if (f.Url.EndsWith(".zip"))
                {
                    File.Move(temp,temp+".zip");
                    using var zip = System.IO.Compression.ZipFile.OpenRead(temp+".zip");
                    var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing " + name);
                    await using var input = entry.Open();
                    await using var output = File.Create(temp);
                    await input.CopyToAsync(output,token);
                }
                var expected = expectedHashes[f.Path];
                if (!await Valid(temp,expected,token,f.Algorithm)) throw new InvalidDataException($"{f.Algorithm} check failed for {name}");
                if (File.Exists(f.Path)) File.Replace(temp,f.Path,temp+".bak");
                else File.Move(temp,f.Path);
                if (m.Id == "tess-standard") await RecordHash(f.Path,CancellationToken.None);
            }
            finally { File.Delete(temp); File.Delete(temp+".zip"); }
        }
        _message.Text = "Weights verified";
        if (m.Id.StartsWith("tess-"))
        {
            var status = await _call(new { cmd = "tesseract_status" });
            var variant = m.Id == "tess-standard" ? "standard" : m.Id[5..];
            if (!status.GetProperty(variant).GetProperty("installed").GetBoolean())
                _message.Text = "Weights verified · Tesseract runtime missing";
        }
        else if (m.Id.StartsWith("nuqta-"))
        {
            _message.Text = "Nuqta GGUF files passed publisher SHA-256 checks. Install the separate llama.cpp CPU runtime, then Verify on the Arabic/English/mixed benchmark corpus before Set Default.";
        }
        else
        {
            var probe = ModelRegistry.EasyOcrProbe();
            if (!probe.RuntimePresent || !probe.DetectorPresent || (m.EngineIndex == 12 ? !probe.EnglishPresent : !probe.ArabicPresent))
                _message.Text = "Weights verified · selected EasyOCR runtime/profile is incomplete";
        }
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
                try { ModelRegistry.WriteVerificationReceipt(PaddleDirectory, "paddle",
                    new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }.Select(f => Path.Combine(PaddleDirectory, f))); }
                catch (Exception ex) { _message.Text += $" (Verification receipt not saved: {ex.Message} - verification may be requested again after restart.)"; }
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
        await RefreshPaddle();
        if (_paddleState is "installed" or "ready")
        {
            if (!_paddleReady) await VerifyPaddle();
            else _message.Text = "PaddleOCR verified and ready.";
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
                    _message.Text = $"{stage} · {bytes * 100d/total:F1}% · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB · {speedMbPerSecond:F1} MB/s · ~{eta:0}s remaining";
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
            if (_paddleState == "installed") await VerifyPaddle();
            else _message.Text = $"Install finished but the model state is {PaddleStateLabel(_paddleState, false)}; see the PaddleOCR row.";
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
            try { File.Delete(ModelRegistry.VerificationReceiptPath(PaddleDirectory, "paddle")); } catch { }
            _paddleReady = false;
            await RefreshPaddle();
            _message.Text = "PaddleOCR model files removed.";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    // ---- Paddle-family recognizer profiles (en / Squiddle PP-OCRv6) ----
    // These share the Arabic profile's detector; all downloads/verifies go
    // through the same worker commands with a `profile` field. Only missing
    // or corrupt recognizer files are fetched - the detector is never duplicated.

    static string? PaddleProfileOf(string id) => id switch
    {
        "paddle-en" => "en",
        "sq-tiny" => "sq-tiny",
        "sq-small" => "sq-small",
        "sq-medium" => "sq-medium",
        _ => null
    };

    static string ProfileDirectory(string profile) => Path.Combine(DataDirectory, "models", profile switch
    {
        "en" => "paddle-ppocrv5-en",
        "sq-tiny" => "squiddle-ppocrv6-tiny-rec",
        "sq-small" => "squiddle-ppocrv6-small-rec",
        "sq-medium" => "squiddle-ppocrv6-medium-rec",
        _ => "paddle-ppocrv5-ar"
    });

    /// <summary>Files covered by a profile verification receipt: the profile's
    /// recognizer files plus the shared detector files (stored once, hashed
    /// in every profile receipt that was verified against them).</summary>
    List<string> PaddleProfileFiles(string profile)
    {
        var dir = ProfileDirectory(profile);
        var files = new List<string>
        {
            Path.Combine(dir, "rec.onnx"), Path.Combine(dir, "rec.yml"), Path.Combine(dir, "rec_dict.txt")
        };
        if (profile.StartsWith("sq-")) files.Add(Path.Combine(dir, "dict.txt"));
        files.Add(Path.Combine(PaddleDirectory, "det.onnx"));
        files.Add(Path.Combine(PaddleDirectory, "det.yml"));
        return files;
    }

    async Task ImportModelFolder(ModelEntry model)
    {
        if (model.Id == "ocria") await ImportModel();
        else if (model.Id == "paddle") await ImportPaddle();
        else if (PaddleProfileOf(model.Id) is { } profile) await ImportPaddleProfile(profile, model);
        else if (model.Id.StartsWith("easy", StringComparison.Ordinal) || model.Id.StartsWith("tess-", StringComparison.Ordinal))
            await ImportWeightFolder(model);
    }

    async Task<bool> VerifyPaddleProfile(string profile, ModelEntry m)
    {
        _message.Text = $"Verifying {m.Name} (size, SHA-256, YAML, dictionary) and loading detector + recognizer sessions…";
        try
        {
            var result = await _call(new { cmd = "paddle_verify", profile });
            var ready = result.TryGetProperty("ready", out var readyEl) && readyEl.ValueKind == JsonValueKind.True;
            if (ready)
            {
                _message.Text = $"{m.Name} ready: files verified and both ONNX sessions loaded in the worker.";
                try { ModelRegistry.WriteVerificationReceipt(ProfileDirectory(profile), m.Id, PaddleProfileFiles(profile)); }
                catch (Exception ex) { _message.Text += $" (Verification receipt not saved: {ex.Message} - verification may be requested again after restart.)"; }
            }
            else
            {
                var error = result.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : "see row state";
                _message.Text = $"{m.Name} not ready: {error}";
            }
            return ready;
        }
        catch (Exception ex) { _message.Text = $"{m.Name} verification failed: {ex.Message}"; return false; }
    }

    async Task InstallPaddleProfile(string profile, ModelEntry m)
    {
        if (!File.Exists(Path.Combine(PaddleDirectory, "det.onnx")))
        {
            if (MessageBox.Show(this, $"{m.Name} also needs the shared PaddleOCR PP-OCRv5 detector (det.onnx + det.yml, about 4.8 MB), which is not installed yet.\n\nDownload it now from the official PaddlePaddle repository? It is stored once and reused by every PaddleOCR profile - never duplicated per profile.",
                    "Shared detector missing", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                _message.Text = $"{m.Name} not downloaded: the shared detector is required.";
                return;
            }
            await InstallPaddle();
            if (_paddleState is not ("installed" or "ready"))
            {
                _message.Text = $"Shared detector install did not complete (state: {_paddleState}); {m.Name} was not downloaded.";
                return;
            }
        }
        try
        {
            _message.Text = $"Downloading only missing or corrupted {m.Name} recognizer files (official repositories)…";
            await _call(new { cmd = "paddle_install", profile });
            while (true)
            {
                var progress = await _call(new { cmd = "paddle_download_status" });
                var running = progress.GetProperty("running").GetBoolean();
                var bytes = progress.GetProperty("bytes").GetInt64();
                var total = progress.GetProperty("total").GetInt64();
                var stage = progress.GetProperty("stage").GetString() ?? "";
                _message.Text = total > 0 ? $"{stage} · {bytes * 100d/total:F1}% · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB" : $"{stage} · {bytes / 1_000_000d:F1} MB";
                if (!running)
                {
                    if (progress.TryGetProperty("error", out var errorEl) && errorEl.ValueKind == JsonValueKind.String && errorEl.GetString() is { } err)
                        throw new InvalidOperationException(err);
                    break;
                }
                await Task.Delay(400);
            }
            if (await VerifyPaddleProfile(profile, m)) _verified.Add(m.Id);
        }
        catch (Exception ex)
        {
            _message.Text = $"Install failed: {ex.Message} Valid existing files were preserved; partial downloads can resume on retry.";
        }
    }

    async Task RemovePaddleProfile(string profile, ModelEntry m)
    {
        var dir = ProfileDirectory(profile);
        if (MessageBox.Show(this, $"Delete the {m.Name} recognizer files?\n\n{dir}\n\nThe shared PaddleOCR detector is kept. This cannot be undone.",
                "Remove model", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            _stopWorker();
            await Task.Delay(600);
            await _call(new { cmd = "paddle_remove", profile });
            _verified.Remove(m.Id);
            try { File.Delete(ModelRegistry.VerificationReceiptPath(ProfileDirectory(profile), m.Id)); } catch { }
            _message.Text = $"{m.Name} recognizer files removed (shared detector kept).";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    async Task ImportPaddleProfile(string profile, ModelEntry m)
    {
        var dir = ProfileDirectory(profile);
        var dialog = new OpenFolderDialog { Title = $"Select a folder with {m.Name} files (rec.onnx, rec.yml" + (profile == "en" ? ")" : ", dict.txt)") };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _stopWorker();
            Directory.CreateDirectory(dir);
            var copied = 0;
            foreach (var file in Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(dialog.FolderName, file);
                var target = Path.Combine(dir, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target, true);
                copied++;
            }
            _verified.Remove(m.Id);
            _broken.Remove(m.Id);
            if (await VerifyPaddleProfile(profile, m))
            {
                _verified.Add(m.Id);
                _message.Text = $"Imported and verified {m.Name}; it is ready for OCR.";
            }
            else _broken.Add(m.Id);
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }

    async Task ImportPaddle()
    {
        var dialog = new OpenFolderDialog { Title = "Select a folder with PaddleOCR files (det.onnx, det.yml, rec.onnx, rec.yml)" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            _stopWorker();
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
            if (_paddleState is "installed" or "ready") await VerifyPaddle();
            else _message.Text = $"Imported {copied} file(s), but the Paddle model is {_paddleState}; check its files before OCR.";
        }
        catch (Exception ex) { _message.Text = $"Import failed: {ex.Message}"; }
    }

    async Task ImportWeightFolder(ModelEntry model)
    {
        var dialog = new OpenFolderDialog { Title = $"Select the extracted weight folder for {model.Name}" };
        if (dialog.ShowDialog(this) != true) return;

        var required = Files(model).ToList();
        if (model.Id == "easy-mixed")
            required.Add(Files(new ModelEntry { Id = "easy-en" }).Single(f => Path.GetFileName(f.Path) == "english_g2.pth"));
        required = required.DistinctBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var staged = new List<(Weight File, string Temp)>();
        var published = new List<(string Target, string? Backup)>();
        try
        {
            var sources = Directory.EnumerateFiles(dialog.FolderName, "*", SearchOption.AllDirectories).ToArray();
            foreach (var file in required)
            {
                var expected = model.Id == "tess-standard"
                    ? await StandardHash(file, true, CancellationToken.None)
                    : file.Hash;
                if (string.IsNullOrWhiteSpace(expected))
                    throw new InvalidDataException($"Could not resolve the official checksum for {Path.GetFileName(file.Path)}.");
                var source = sources.FirstOrDefault(p => string.Equals(Path.GetFileName(p), Path.GetFileName(file.Path), StringComparison.OrdinalIgnoreCase));
                if (source is null) throw new FileNotFoundException($"Folder is missing {Path.GetFileName(file.Path)}.");
                Directory.CreateDirectory(Path.GetDirectoryName(file.Path)!);
                var temp = file.Path + ".import-" + Guid.NewGuid().ToString("N");
                staged.Add((file, temp));
                await Task.Run(() => File.Copy(source, temp, false));
                if (!await Valid(temp, expected, CancellationToken.None, file.Algorithm))
                    throw new InvalidDataException($"Checksum mismatch: {Path.GetFileName(file.Path)}. Existing installed files were left untouched.");
            }

            _stopWorker();
            foreach (var (file, temp) in staged)
            {
                string? backup = null;
                if (File.Exists(file.Path))
                {
                    backup = file.Path + ".preimport-" + Guid.NewGuid().ToString("N");
                    File.Move(file.Path, backup);
                }
                try { File.Move(temp, file.Path); }
                catch
                {
                    if (backup is not null && File.Exists(backup)) File.Move(backup, file.Path);
                    throw;
                }
                published.Add((file.Path, backup));
            }
        }
        catch (Exception ex)
        {
            foreach (var (target, backup) in published.AsEnumerable().Reverse())
            {
                try { if (File.Exists(target)) File.Delete(target); if (backup is not null && File.Exists(backup)) File.Move(backup, target); } catch { }
            }
            _message.Text = $"Import rejected: {ex.Message}";
            return;
        }
        finally
        {
            foreach (var (_, temp) in staged) try { File.Delete(temp); } catch { }
        }
        foreach (var (_, backup) in published) if (backup is not null) try { File.Delete(backup); } catch { }

        try
        {
            if (model.Id == "tess-standard")
                foreach (var file in required) await RecordHash(file.Path, CancellationToken.None);
            await Weights(model, false, CancellationToken.None);
            if (model.Id.StartsWith("easy", StringComparison.Ordinal))
            {
                if (_easyVerify is null) throw new InvalidOperationException("EasyOCR verifier is unavailable");
                await _easyVerify(model.EngineIndex);
            }
            else
            {
                var status = await _call(new { cmd = "tesseract_status" });
                var variant = model.Id == "tess-fast" ? "fast" : "best";
                if (!status.GetProperty(variant).GetProperty("installed").GetBoolean())
                    throw new InvalidDataException("Tesseract runtime or imported language files are incomplete.");
            }
            _verified.Add(model.Id);
            _broken.Remove(model.Id);
            _message.Text = $"{model.Name} files passed checksum and runtime verification; ready to select.";
            try { ModelRegistry.WriteVerificationReceipt(Path.GetDirectoryName(Files(model).Select(f => f.Path).First())!, model.Id, Files(model).Select(f => f.Path)); }
            catch (Exception ex) { _message.Text += $" Verification receipt not saved ({ex.Message}); verification may be requested again after restart."; }
        }
        catch (Exception ex)
        {
            _verified.Remove(model.Id);
            _message.Text = $"Files were copied, but {model.Name} verification failed: {ex.Message}";
        }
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
            foreach (var file in new[]{"manifest.json","det.onnx","det.meta.json","router.onnx","tablenet.onnx","tablenet_axial.bin",
                "rec_latin.u8.onnx","rec_latin.onnx","rec_rtl.onnx","rec_world.onnx","rec_cjk.onnx",
                "rec_latin.charset.json","rec_latin.meta.json","rec_rtl.charset.json","rec_rtl.meta.json",
                "rec_world.charset.json","rec_world.meta.json","rec_cjk.charset.json","rec_cjk.meta.json"})
                File.Delete(Path.Combine(ModelDirectory,file));
            _message.Text = "OCRia removed. Shared runtime retained.";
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
            _stopWorker();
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
