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
using TabControl = System.Windows.Controls.TabControl;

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
    readonly Action<int>? _applyEngine;
    readonly TextBlock _installed = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _storage = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _engines = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _paddle = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _easyInfo = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _details = new() { TextWrapping = TextWrapping.Wrap };
    readonly Func<Task<string>>? _easyVerify;
    readonly ComboBox _defaultEngine = new() { MinWidth = 190, Margin = new Thickness(0, 4, 0, 0) };
    bool _windowPacksLoaded;

    Button? _paddleDownload;
    Button? _paddleCancel;
    Button? _paddleRemove;
    string _paddleState = "unknown";
    bool _paddleReady;

    public ModelManagerWindow(Func<Task<bool>> verify, Func<Task<bool>> install, Func<bool> ready,
        Action stopWorker, Func<object, Task<JsonElement>> call, Action<int>? applyEngine = null, int defaultEngine = 0,
        Func<Task<string>>? easyVerify = null)
    {
        _verify = verify; _install = install; _ready = ready; _stopWorker = stopWorker; _applyEngine = applyEngine; _call = call; _easyVerify = easyVerify;
        Title = "Model Manager"; Width = 720; Height = 580; MinWidth = 560; MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "WindowBackground");
        SetResourceReference(ForegroundProperty, "ForegroundBrush");
        FontSize = 12;
        var root = new DockPanel { Margin = new Thickness(16) };
        Content = root;
        DockPanel.SetDock(_message, Dock.Bottom);
        _message.Margin = new Thickness(8); _message.FontSize = 11; root.Children.Add(_message);
        var tabs = new TabControl();
        root.Children.Add(tabs);
        tabs.Items.Add(new TabItem { Header = "Models & Engines", Content = UnifiedPanel(defaultEngine) });
        tabs.Items.Add(new TabItem { Header = "Storage", Content = StoragePanel() });
        Loaded += (_, _) => Refresh();
    }

    static StackPanel Panel() => new() { Margin = new Thickness(16) };
    static Button Action(string label, RoutedEventHandler handler)
    {
        var button = new Button { Content = label, Height = 34, Margin = new Thickness(0, 8, 8, 0), FontSize = 11, Padding = new Thickness(10, 4, 10, 4) };
        button.Click += handler; return button;
    }
    static TextBlock Detail(string value) => new() { Text = value, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 11 };
    static TextBlock Heading(string value) => new() { Text = value, FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 2) };
    static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }
    static long Size(string path) => Directory.Exists(path)
        ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length) : 0;

    void Refresh()
    {
        var bytes = Size(ModelDirectory);
        var ready = _ready();
        _installed.Text = $"OCRia-nano 1.5.0 · Languages: English, Arabic · ONNX Runtime (bundled)\n" +
                          $"Installed files: {bytes:N0} bytes ({bytes / 1048576d:F1} MiB)\n" +
                          $"Integrity: {(ready ? "verified in this session" : "run Verify Files")}\n" +
                          $"Runtime: {(ready ? "loaded and ready" : "not loaded")}";
        _storage.Text = $"Model directory: {ModelDirectory}\nData directory: {DataDirectory}\n" +
                        $"Disk usage of the OCRia model: {bytes:N0} bytes ({bytes / 1048576d:F1} MiB)";
    }

    async void LoadEngineInventory()
    {
        if (_windowPacksLoaded) return;
        _windowPacksLoaded = true;
        _engines.Text = "Reading installed OCR engines…";
        var languages = await WindowsOcr.InstalledLanguagesAsync();
        var workerExists = File.Exists(ResolveWorkerProbe());
        var lines = new List<string>
        {
            $"OCRia-nano 1.5.0 · {(File.Exists(Path.Combine(ModelDirectory, "manifest.json")) ? "installed" : "not installed")} · " +
            $"{Size(ModelDirectory) / 1048576d:F1} MiB · local ONNX Runtime, offline",
            "Windows OCR · Microsoft Windows.Media.Ocr · local, offline, no download",
            languages.Count == 0
                ? "  Installed Windows OCR language packs: none detected"
                : $"  Installed Windows OCR language packs: {string.Join(", ", languages)}",
            "  Arabic (ar-SA) and English (en-US) are used automatically when present.",
            "Native PDF text · PDFium through the local Rust worker · offline",
            workerExists ? "Rust worker: found beside or near the application." : "Rust worker: not found; OCR will fail.",
            "PaddleOCR PP-OCRv5 Arabic · ONNX detection and recognition in the local worker · offline once installed",
            $"  {PaddleDirectory} · {(Directory.Exists(PaddleDirectory) ? Size(PaddleDirectory) / 1048576d : 0):F1} MiB",
            TesseractStatusLine("Tesseract Arabic Fast", "tessdata_fast"),
            TesseractStatusLine("Tesseract Arabic Best", "tessdata_best"),
            $"EasyOCR Arabic (CPU) · {ModelRegistry.EasyOcrProbe().Summary}",
            "Other optional advanced engines (reference only; disabled, not integrated):\n" +
            string.Join("\n", OptionalEngines.All.Where(engine => !engine.Describe().Contains("EasyOCR")).Select(engine => "  " + engine.Describe().Replace("\n", "\n  ")))
        };
        _engines.Text = string.Join("\n", lines);

        // Registry-driven EasyOCR row + technical Details (paths/probes/sizes
        // live in the expander, not in the main list).
        var entries = ModelRegistry.Build(_ready(), _paddleState, languages);
        var easy = entries.FirstOrDefault(entry => entry.Id == "easyocr");
        if (easy is not null)
            _easyInfo.Text = $"{easy.Name} · {easy.Languages}\n{easy.StateLabel} · {easy.SizeLabel}\n{easy.Detail}";
        _details.Text = string.Join("\n\n", entries.Select(entry => $"{entry.Name} [{entry.StateLabel}]\n{entry.Detail}"));
    }

    static string TesseractStatusLine(string name, string variantDir)
    {
        // Single authoritative resolution in ModelRegistry: worker execution
        // path (data/tools/tesseract) first, user-added portable install
        // (data/models/Tesseract-OCR) recognised second, never auto-copied.
        var variant = variantDir.Contains("best") ? "best" : "fast";
        var resolved = ModelRegistry.TesseractResolve(variant);
        return resolved.Exe is null
            ? $"{name} · not installed · no files"
            : $"{name} · installed · {resolved.Bytes / 1048576d:F1} MiB (exe + ara/eng traineddata) · source: {resolved.Source} · inference verification pending (CER ladder)";
    }

    void ShowEasySetup()
    {
        var probe = ModelRegistry.EasyOcrProbe();
        var text =
            $"EasyOCR Arabic (CPU-only) setup. Nothing is downloaded automatically; PyTorch/CUDA are never installed by this app.\n\n" +
            $"Current probe:\n{probe.Summary}\n\n" +
            "Requirements (CPU only, on an approved safe connection):\n" +
            "  1. Python 3.10+ (or set the EASYOCR_PYTHON environment variable)\n" +
            "  2. python -m pip install torch --index-url https://download.pytorch.org/whl/cpu\n" +
            "  3. python -m pip install easyocr\n" +
            $"  4. Weights in {ModelRegistry.EasyOcrDirectory}: craft_mlt_25k.pth (detector) is present; arabic.pth (Arabic recognizer) is present; latin_g2.pth (English) is absent, so EasyOCR here is Arabic-only. Official weights: https://github.com/JaidedAI/EasyOCR/releases\n\n" +
            "The worker runs with gpu=False and download_enabled=False and releases all memory when the app exits.";
        MessageBox.Show(this, text, "EasyOCR setup / requirements", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    static string ResolveWorkerProbe()
    {
        foreach (var directory in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) ?? "" })
        {
            for (var dir = new DirectoryInfo(directory); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "moss-ocr-studio.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }
        return "moss-ocr-studio.exe";
    }

    /// <summary>One compact panel for every engine and model. Each row shows name,
    /// language, size/version and status, with only the actions that apply to its
    /// current state (Download is disabled for an already-valid model).</summary>
    UIElement UnifiedPanel(int defaultEngine)
    {
        var panel = Panel();

        panel.Children.Add(Heading("OCRIA-NANO 1.5.0 · ENGLISH, ARABIC"));
        panel.Children.Add(_installed);
        var ocActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; panel.Children.Add(ocActions);
        ocActions.Children.Add(Action("Verify Files", async (_, _) =>
        {
            _message.Text = "Checking model integrity…";
            _message.Text = await _verify() ? "Files verified; runtime ready." : "Verification failed. See the main status bar.";
            Refresh();
        }));
        ocActions.Children.Add(Action("Repair", async (_, _) =>
        {
            if (MessageBox.Show(this, "Repair the supported OCRia-nano 1.5.0 model? Existing verified files are kept and reused.",
                    "Repair model", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                _message.Text = "Repairing…"; await _install(); Refresh();
                _message.Text = "Repair finished; see the main window status bar for the result.";
            }
        }));
        ocActions.Children.Add(Action("Check Updates", (_, _) =>
            _message.Text = "No update catalog is configured. OCRia-nano 1.5.0 is the supported version of this build; no download was started."));
        ocActions.Children.Add(Action("Open Folder", (_, _) => OpenFolder(ModelDirectory)));
        ocActions.Children.Add(Action("Offline Import", (_, _) => ImportModel()));
        ocActions.Children.Add(Action("Remove", (_, _) => RemoveModel()));

        panel.Children.Add(Heading("PADDLEOCR PP-OCRV5 ARABIC · DETECTION + RECOGNITION ONNX"));
        panel.Children.Add(_paddle);
        var paddleActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; panel.Children.Add(paddleActions);
        _paddleDownload = Action("Download", async (_, _) => await InstallPaddle());
        paddleActions.Children.Add(_paddleDownload);
        paddleActions.Children.Add(Action("Verify (inference)", async (_, _) => await VerifyPaddle()));
        _paddleCancel = Action("Cancel", async (_, _) =>
        {
            try { await _call(new { cmd = "paddle_cancel" }); _message.Text = "Cancellation requested; partial downloads are kept and can resume on the next attempt."; }
            catch (Exception ex) { _message.Text = $"Cancel failed: {ex.Message}"; }
        });
        _paddleCancel.IsEnabled = false;
        paddleActions.Children.Add(_paddleCancel);
        paddleActions.Children.Add(Action("Open Folder", (_, _) => OpenFolder(PaddleDirectory)));
        paddleActions.Children.Add(Action("Offline Import", (_, _) => ImportPaddle()));
        _paddleRemove = Action("Remove", (_, _) => RemovePaddle());
        paddleActions.Children.Add(_paddleRemove);

        panel.Children.Add(Heading("SYSTEM ENGINES"));
        panel.Children.Add(_engines);
        var systemActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; panel.Children.Add(systemActions);
        systemActions.Children.Add(Action("Windows Language Settings", (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
                _message.Text = "Windows language settings opened. Add Arabic (Saudi Arabia) and English, then reopen this panel.";
            }
            catch (Exception ex) { _message.Text = $"Windows language settings could not open: {ex.Message}"; }
        }));

        var detailsExpander = new Expander { Header = "Details (paths, sizes, runtime probes)", Margin = new Thickness(0, 8, 0, 0) };
        detailsExpander.Content = _details;
        panel.Children.Add(detailsExpander);

        panel.Children.Add(Heading("EASYOCR ARABIC (CPU-ONLY, LAZY-LOADED)"));
        panel.Children.Add(_easyInfo);
        var easyActions = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) }; panel.Children.Add(easyActions);
        easyActions.Children.Add(Action("Verify (runtime)", async (_, _) =>
        {
            _message.Text = "Loading EasyOCR CPU runtime inside its isolated worker (first load can take a minute)…";
            _message.Text = _easyVerify is null
                ? "EasyOCR verification is unavailable in this build."
                : await _easyVerify();
        }));
        easyActions.Children.Add(Action("Setup / Requirements", (_, _) => ShowEasySetup()));
        easyActions.Children.Add(Action("Open Folder", (_, _) => OpenFolder(ModelRegistry.EasyOcrDirectory)));
        easyActions.Children.Add(Action("Select", (_, _) =>
        {
            if (!ModelRegistry.EasyOcrProbe().RuntimePresent || !ModelRegistry.EasyOcrProbe().WeightsPresent)
            {
                _message.Text = "EasyOCR is not ready (runtime or weights missing); it was NOT selected. Run Verify (runtime) or Setup / Requirements.";
                return;
            }
            _applyEngine?.Invoke(9);
            _message.Text = "Selected: EasyOCR Arabic (CPU). The toolbar model name and saved default_engine are now in sync.";
        }));

        panel.Children.Add(Heading("DEFAULT ENGINE"));
        foreach (var name in EngineNames) _defaultEngine.Items.Add(new ComboBoxItem { Content = name });
        _defaultEngine.SelectedIndex = Math.Clamp(defaultEngine, 0, EngineNames.Length - 1);
        panel.Children.Add(_defaultEngine);
        panel.Children.Add(Action("Save Default Engine", (_, _) =>
        {
            try
            {
                var settings = new Dictionary<string, object>();
                if (File.Exists(SettingsFile))
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(SettingsFile));
                    foreach (var property in document.RootElement.EnumerateObject())
                        settings[property.Name] = property.Value.ValueKind == JsonValueKind.Number
                            ? property.Value.GetDouble() : property.Value.GetString() ?? "";
                }
                settings["default_engine"] = _defaultEngine.SelectedIndex;
                Directory.CreateDirectory(DataDirectory);
                File.WriteAllText(SettingsFile, JsonSerializer.Serialize(settings));
                _applyEngine?.Invoke(_defaultEngine.SelectedIndex);
                _message.Text = $"Default engine saved: {EngineNames[_defaultEngine.SelectedIndex]}";
            }
            catch (Exception ex) { _message.Text = $"Could not save the default engine: {ex.Message}"; }
        }));

        Loaded += (_, _) => { _ = RefreshPaddle(); LoadEngineInventory(); };
        return new ScrollViewer { Content = panel };
    }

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
            var bytes = status.TryGetProperty("bytes", out var bytesEl) && bytesEl.ValueKind == JsonValueKind.Number ? bytesEl.GetInt64() : 0;
            var error = status.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            string ListOf(string key) => status.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array
                ? string.Join(", ", arr.EnumerateArray().Select(item => item.GetString()))
                : "";
            var missing = ListOf("missing");
            var corrupt = ListOf("corrupt");
            _paddle.Text = $"Detection: PP-OCRv5_mobile_det (PaddlePaddle/PP-OCRv5_mobile_det_onnx, ONNX DB post-processing)\n" +
                           $"Recognition: arabic_PP-OCRv5_mobile_rec (PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx, ONNX CTC)\n" +
                           $"State: {PaddleStateLabel(_paddleState, _paddleReady)}{(string.IsNullOrEmpty(error) ? "" : " · " + error)}\n" +
                           (missing.Length == 0 ? "" : $"Missing: {missing}\n") +
                           (corrupt.Length == 0 ? "" : $"Integrity: {corrupt} (size/SHA-256 mismatch; Repair downloads only these)\n") +
                           $"Size: {bytes:N0} bytes ({bytes / 1048576d:F1} MiB)\nFolder: {PaddleDirectory}\n" +
                           "Licence: Apache-2.0 (PaddleOCR model weights).";
            if (_paddleDownload is not null)
            {
                var valid = _paddleState == "installed" || _paddleState == "ready";
                _paddleDownload.IsEnabled = !valid;
                _paddleDownload.Content = valid ? "Installed ✓" : _paddleState == "not_installed" ? "Download" : "Repair (missing/corrupt only)";
            }
            if (_paddleRemove is not null) _paddleRemove.IsEnabled = _paddleState != "not_installed" && bytes > 0;
            if (_paddleCancel is not null) _paddleCancel.IsEnabled = false;
        }
        catch (Exception ex)
        {
            _paddleState = "unknown";
            _paddle.Text = $"Status unavailable: {ex.Message}";
            if (_paddleDownload is not null) { _paddleDownload.IsEnabled = true; _paddleDownload.Content = "Download"; }
        }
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
            if (_paddleDownload is not null) { _paddleDownload.IsEnabled = false; _paddleDownload.Content = "Downloading…"; }
            if (_paddleCancel is not null) _paddleCancel.IsEnabled = true;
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
        finally
        {
            if (_paddleCancel is not null) _paddleCancel.IsEnabled = false;
        }
    }

    async void RemovePaddle()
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

    async void ImportPaddle()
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

    async void RemoveModel()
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

    UIElement StoragePanel()
    {
        var panel = Panel(); panel.Children.Add(_storage);
        panel.Children.Add(Detail("All models, runtimes and caches stay on drive D: unless you change the setting below."));
        panel.Children.Add(Detail(SafeModeSummary()));
        var pathBox = new TextBox { Text = DataDirectory, Margin = new Thickness(0, 10, 0, 0), FontSize = 11 };
        panel.Children.Add(pathBox);
        panel.Children.Add(Action("Apply Storage Path", (_, _) =>
        {
            var value = pathBox.Text.Trim();
            if (value.Length == 0 || !Path.IsPathFullyQualified(value)) { _message.Text = "Enter a full folder path, for example D:\\OCR Data"; return; }
            try
            {
                Directory.CreateDirectory(Path.Combine(value, "models"));
                var settingsFile = Path.Combine(DataDirectory, "settings.json");
                Directory.CreateDirectory(DataDirectory);
                File.WriteAllText(settingsFile, JsonSerializer.Serialize(new { model_storage_path = value }));
                _message.Text = "Storage path saved. Restart the application so the worker uses the new folder. Existing model files were not moved.";
            }
            catch (Exception ex) { _message.Text = $"Could not save the storage path: {ex.Message}"; }
        }));
        panel.Children.Add(Action("Open Data Folder", (_, _) => OpenFolder(DataDirectory)));
        panel.Children.Add(Action("Import Offline Model", (_, _) => ImportModel()));
        panel.Children.Add(Action("Clear Download Cache", (_, _) =>
        {
            var cache = Path.Combine(DataDirectory, "downloads");
            try
            {
                if (!Directory.Exists(cache)) { _message.Text = "There is no download cache to clear."; return; }
                if (MessageBox.Show(this, $"Delete partial download files in\n{cache}?", "Clear download cache",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                Directory.Delete(cache, true);
                _message.Text = "Download cache cleared. Installed model files were not touched.";
            }
            catch (Exception ex) { _message.Text = $"Cache could not be cleared: {ex.Message}"; }
        }));
        return new ScrollViewer { Content = panel };
    }

    static string SafeModeSummary()
    {
        try
        {
            var file = Path.Combine(DataDirectory, "safe-mode.json");
            if (!File.Exists(file)) return "Safe Mode: no safe-mode.json found; defaults apply (max 2 ONNX threads, one engine at a time).";
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            var root = document.RootElement;
            var enabled = root.TryGetProperty("safeMode", out var value) && value.ValueKind == JsonValueKind.True;
            var threads = root.TryGetProperty("maxOnnxThreads", out var threadValue) ? threadValue.GetRawText() : "?";
            var reason = root.TryGetProperty("reason", out var reasonValue) && reasonValue.ValueKind == JsonValueKind.String ? reasonValue.GetString() : "";
            return $"Safe Mode: {(enabled ? "ON" : "OFF")} · max ONNX threads {threads} · one engine at a time · CPU only\n{reason}";
        }
        catch (Exception ex) { return $"Safe Mode: settings unreadable ({ex.Message})"; }
    }

    async void ImportModel()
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
