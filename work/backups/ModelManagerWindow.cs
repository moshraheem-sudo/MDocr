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

/// <summary>Native model and engine manager. It reuses the installed model and never
/// downloads anything unless the user starts the installation explicitly.</summary>
public sealed class ModelManagerWindow : Window
{
    static readonly string[] EngineNames =
    [
        "Auto (hybrid)", "OCRia-nano 1.5", "PaddleOCR PP-OCRv5 Arabic", "Windows OCR Arabic", "Windows OCR English", "Native PDF text", "Compare engines"
    ];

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
    readonly ComboBox _defaultEngine = new() { MinWidth = 190, Margin = new Thickness(0, 4, 0, 0) };
    bool _windowPacksLoaded;

    public ModelManagerWindow(Func<Task<bool>> verify, Func<Task<bool>> install, Func<bool> ready,
        Action stopWorker, Func<object, Task<JsonElement>> call, Action<int>? applyEngine = null, int defaultEngine = 0)
    {
        _verify = verify; _install = install; _ready = ready; _stopWorker = stopWorker; _applyEngine = applyEngine; _call = call;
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
        tabs.Items.Add(new TabItem { Header = "Installed", Content = InstalledPanel() });
        tabs.Items.Add(new TabItem { Header = "PaddleOCR", Content = PaddlePanel() });
        tabs.Items.Add(new TabItem { Header = "Available", Content = AvailablePanel() });
        tabs.Items.Add(new TabItem { Header = "Engines", Content = EnginesPanel(defaultEngine) });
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
        _installed.Text = $"OCRia-nano 1.5.0\nLanguages: English, Arabic, and the other languages of the installed OCRia model\n" +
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
            "Tesseract Fast/Best and EasyOCR are not integrated in this build."
        };
        _engines.Text = string.Join("\n", lines);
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

    UIElement InstalledPanel()
    {
        var panel = Panel(); panel.Children.Add(_installed);
        var actions = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) }; panel.Children.Add(actions);
        actions.Children.Add(Action("Open Model Folder", (_, _) => OpenFolder(ModelDirectory)));
        actions.Children.Add(Action("Verify Files", async (_, _) =>
        {
            _message.Text = "Checking model integrity…";
            _message.Text = await _verify() ? "Files verified; runtime ready." : "Verification failed. See the main status bar.";
            Refresh();
        }));
        actions.Children.Add(Action("Repair", async (_, _) =>
        {
            if (MessageBox.Show(this, "Repair the supported OCRia-nano 1.5.0 model? Existing verified files are kept and reused.",
                    "Repair model", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            {
                _message.Text = "Repairing…"; await _install(); Refresh();
                _message.Text = "Repair finished; see the main window status bar for the result.";
            }
        }));
        actions.Children.Add(Action("Check Updates", (_, _) =>
            _message.Text = "No update catalog is configured. OCRia-nano 1.5.0 is the supported version of this build; no download was started."));
        actions.Children.Add(Action("Remove Model", (_, _) => RemoveModel()));
        return new ScrollViewer { Content = panel };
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

    UIElement PaddlePanel()
    {
        var panel = Panel();
        panel.Children.Add(new TextBlock { Text = "PADDLEOCR PP-OCRV5 ARABIC", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_paddle);
        var actions = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) }; panel.Children.Add(actions);
        actions.Children.Add(Action("Download and Install", async (_, _) => await InstallPaddle()));
        actions.Children.Add(Action("Verify", async (_, _) => { await RefreshPaddle(); _message.Text = _paddle.Text.Contains("installed") ? "Files present; the worker loads the model on first use." : "Files are incomplete; download again."; }));
        actions.Children.Add(Action("Open Folder", (_, _) => OpenFolder(PaddleDirectory)));
        actions.Children.Add(Action("Remove Model", (_, _) => RemovePaddle()));
        Loaded += (_, _) => _ = RefreshPaddle();
        return new ScrollViewer { Content = panel };
    }

    async Task RefreshPaddle()
    {
        try
        {
            var status = await _call(new { cmd = "paddle_status" });
            var installed = status.GetProperty("installed").GetBoolean();
            var bytes = status.GetProperty("bytes").GetInt64();
            var error = status.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            _paddle.Text = $"Detection: PP-OCRv5_mobile_det (ONNX, DB post-processing)\n" +
                           $"Recognition: arabic_PP-OCRv5_mobile_rec (ONNX, CTC, 747 characters, diacritics kept)\n" +
                           $"State: {(installed ? "installed" : "not installed")}{(error is null ? "" : " · " + error)}\n" +
                           $"Size: {bytes:N0} bytes ({bytes / 1048576d:F1} MiB)\nFolder: {PaddleDirectory}\n" +
                           "Licence: Apache-2.0 (PaddleOCR model weights).";
        }
        catch (Exception ex) { _paddle.Text = $"Status unavailable: {ex.Message}"; }
    }

    async Task InstallPaddle()
    {
        try
        {
            _message.Text = "Downloading the verified PaddleOCR files…";
            await _call(new { cmd = "paddle_install" });
            while (true)
            {
                var progress = await _call(new { cmd = "paddle_download_status" });
                var running = progress.GetProperty("running").GetBoolean();
                var bytes = progress.GetProperty("bytes").GetInt64();
                var total = progress.GetProperty("total").GetInt64();
                var stage = progress.GetProperty("stage").GetString() ?? "";
                _message.Text = $"{stage} · {bytes / 1_000_000d:F1} / {total / 1_000_000d:F1} MB";
                if (!running)
                {
                    if (progress.GetProperty("error") is { ValueKind: JsonValueKind.String } error) throw new InvalidOperationException(error.GetString());
                    break;
                }
                await Task.Delay(400);
            }
            await RefreshPaddle();
            _message.Text = "PaddleOCR files installed. Close and reopen the main window, or run an extraction, to load the model.";
        }
        catch (Exception ex) { _message.Text = $"Install failed: {ex.Message}"; }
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
            await RefreshPaddle();
            _message.Text = "PaddleOCR model files removed.";
        }
        catch (Exception ex) { _message.Text = $"Removal failed: {ex.Message}"; }
    }

    UIElement AvailablePanel()
    {
        var panel = Panel();
        panel.Children.Add(Detail("Supported engines in this build"));
        panel.Children.Add(Detail("• Windows OCR (Windows.Media.Ocr): uses the language packs already installed in Windows. " +
                                  "Offline, no download, Arabic and English."));
        panel.Children.Add(Detail("• OCRia-nano 1.5.0: local ONNX package with ONNX Runtime. Size is shown on the Installed tab; " +
                                  "the worker verifies size and SHA-256 of every file."));
        panel.Children.Add(Detail("• Native PDF text: embedded text extraction through PDFium. No model is needed."));
        panel.Children.Add(Detail("• PaddleOCR PP-OCRv5 Arabic: detection and recognition ONNX models in the local worker. " +
                                  "Install it from the PaddleOCR tab; it runs offline once installed."));
        panel.Children.Add(Detail("Not integrated in this build: Tesseract Fast/Best and EasyOCR. " +
                                  "These engines are named as unavailable instead of being replaced by another engine."));
        panel.Children.Add(Action("Install or Repair OCRia-nano 1.5.0", async (_, _) =>
        {
            if (_ready()) { _message.Text = "Already installed and ready."; return; }
            _message.Text = "Installing with integrity checks…"; await _install(); Refresh();
        }));
        panel.Children.Add(Action("Install Windows Language Pack", (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true });
                _message.Text = "Windows language settings opened. Add Arabic (Saudi Arabia) and English, then use Verify Files.";
            }
            catch (Exception ex) { _message.Text = $"Windows language settings could not open: {ex.Message}"; }
        }));
        return new ScrollViewer { Content = panel };
    }

    UIElement EnginesPanel(int defaultEngine)
    {
        var panel = Panel();
        panel.Children.Add(new TextBlock { Text = "INSTALLED OCR ENGINES", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(_engines);
        panel.Children.Add(new TextBlock { Text = "DEFAULT ENGINE", FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 2) });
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
        Loaded += (_, _) => LoadEngineInventory();
        return new ScrollViewer { Content = panel };
    }

    UIElement StoragePanel()
    {
        var panel = Panel(); panel.Children.Add(_storage);
        panel.Children.Add(Detail("All models, runtimes and caches stay on drive D: unless you change the setting below."));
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
