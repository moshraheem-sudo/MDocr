using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using Panel = System.Windows.Controls.Panel;
using ProgressBar = System.Windows.Controls.ProgressBar;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace Moss.Native;

internal sealed class RuntimeManagerWindow : Window
{
    // Bundled default download URLs point at the MDocr GitHub Release "runtimes-v1"
    // (proposed repository moshraheem-sudo/MDocr, pending owner confirmation + asset upload).
    // A user environment variable (UrlVariable) still overrides the bundled URL.
    // Every download is size- and SHA-256-verified against Size/Hash below before install.
    sealed record Package(string Id, string Archive, long Size, string Hash, string Version, string UrlVariable, string DownloadUrl);
    static readonly Package[] Packages =
    [
        new("easyocr", "MDocr-EasyOCR-Runtime.zip", 266910464, "E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329", "Python 3.14 / EasyOCR 1.7.2 / PyTorch 2.15.0+cpu / Torchvision 0.29.2+cpu", "MDOCR_EASYOCR_RUNTIME_URL", "https://github.com/moshraheem-sudo/MDocr/releases/download/runtimes-v1/MDocr-EasyOCR-Runtime.zip"),
        new("tesseract", "MDocr-Tesseract-Runtime.zip", 75667836, "7722FFD7AD8E9439F1487A3DD57AE8BD2AAE3D1824AF3A6DF9CF18AE8EA48AA1", "Tesseract 5", "MDOCR_TESSERACT_RUNTIME_URL", "https://github.com/moshraheem-sudo/MDocr/releases/download/runtimes-v1/MDocr-Tesseract-Runtime.zip")
    ];
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
    readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 100, Height = 12, Margin = new Thickness(8) };
    readonly ComboBox _choice = new() { Margin = new Thickness(8) };
    readonly Button _cancel = new() { Content = "Cancel", Margin = new Thickness(4) };
    CancellationTokenSource? _cts;
    bool _busy;
    Package Selected => Packages[_choice.SelectedIndex < 0 ? 0 : _choice.SelectedIndex];
    static string Target(Package p) => Path.Combine(ModelRegistry.RuntimesDirectory, p.Id);
    static string Exe(Package p) => Path.Combine(Target(p), p.Id == "easyocr" ? "python.exe" : "tesseract.exe");
    static bool Present(Package p) => File.Exists(Exe(p)) && (p.Id == "easyocr"
        ? File.Exists(Path.Combine(Target(p), "python314.dll")) && Directory.Exists(Path.Combine(Target(p), "Lib", "site-packages", "easyocr")) && Directory.Exists(Path.Combine(Target(p), "Lib", "site-packages", "torch"))
        : File.Exists(Path.Combine(Target(p), "libtesseract-5.dll")));

    public RuntimeManagerWindow()
    {
        Title = "Runtime Manager"; Width = 610; Height = 245; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new StackPanel { Margin = new Thickness(12) }; Content = panel;
        _choice.ItemsSource = Packages.Select(p => $"{p.Id} — {p.Version} ({p.Size:N0} bytes)").ToArray();
        _choice.SelectedIndex = 0; _choice.SelectionChanged += (_, _) => ShowStatus(); panel.Children.Add(_choice);
        var buttons = new WrapPanel(); panel.Children.Add(buttons);
        Add(buttons, "Download & Install", async () => await DownloadInstall());
        Add(buttons, "Verify", async () => await Verify());
        Add(buttons, "Browse Folder", async () => await Browse());
        Add(buttons, "Open Folder", async () => { Directory.CreateDirectory(Target(Selected)); Process.Start(new ProcessStartInfo(Target(Selected)) { UseShellExecute = true }); await Task.CompletedTask; });
        Add(buttons, "Repair", async () => await Browse());
        Add(buttons, "Delete", async () => { var p = Selected; if (MessageBox.Show(this, $"Delete installed {p.Id} runtime? Model weights stay intact.", "Delete runtime", MessageBoxButton.YesNo) == MessageBoxResult.Yes && Directory.Exists(Target(p))) Directory.Delete(Target(p), true); ShowStatus(); await Task.CompletedTask; });
        _cancel.Click += (_, _) => _cts?.Cancel(); _cancel.IsEnabled = false; buttons.Children.Add(_cancel);
        panel.Children.Add(_progress); panel.Children.Add(_status); ShowStatus();
        Closing += (_, e) => e.Cancel = _busy;
    }
    void Add(Panel parent, string label, Func<Task> action)
    {
        var button = new Button { Content = label, Margin = new Thickness(4) };
        button.Click += async (_, _) => { if (_busy) return; _busy = true; _cts = new(); _cancel.IsEnabled = true; try { await action(); } catch (OperationCanceledException) { _status.Text = "Cancelled; installed runtime preserved."; } catch (Exception ex) { _status.Text = ex.Message; } finally { _busy = false; _cancel.IsEnabled = false; _cts.Dispose(); _cts = null; } };
        parent.Children.Add(button);
    }
    void ShowStatus() { var p = Selected; _status.Text = $"{p.Id}: {(Present(p) ? "Files present; run Verify" : "Not installed")} · {Target(p)}"; }
    async Task Browse()
    {
        var p = Selected; var dialog = new OpenFileDialog { Filter = "Runtime ZIP (*.zip)|*.zip", FileName = p.Archive };
        if (dialog.ShowDialog(this) == true) await Install(p, dialog.FileName, _cts!.Token);
    }
    async Task DownloadInstall()
    {
        var p = Selected; var url = Environment.GetEnvironmentVariable(p.UrlVariable);
        if (string.IsNullOrWhiteSpace(url)) url = p.DownloadUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            var local = Path.Combine(AppContext.BaseDirectory, "dist", "runtimes", p.Archive);
            if (!File.Exists(local)) local = Path.Combine(Directory.GetCurrentDirectory(), "dist", "runtimes", p.Archive);
            if (File.Exists(local)) { await Install(p, local, _cts!.Token); return; }
            _status.Text = $"No download URL configured ({p.UrlVariable}). Use Browse Folder to import the local ZIP."; return;
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("A HTTPS runtime URL is required.");
        if (MessageBox.Show(this, $"Download {p.Archive} ({p.Size:N0} bytes) from {uri.Host}? SHA-256 will be checked before installation.", "Install runtime", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _progress.Value = 0;
        var temp = Path.Combine(Path.GetTempPath(), p.Archive + ".download");
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(30) };
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, _cts!.Token);
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength is long length && length != p.Size) throw new InvalidDataException($"Download size ({length:N0}) differs from catalog ({p.Size:N0}).");
            await using var input = await response.Content.ReadAsStreamAsync(_cts.Token);
            await using var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true);
            byte[] buffer = new byte[65536]; long done = 0; int count;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while ((count = await input.ReadAsync(buffer, _cts.Token)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, count), _cts.Token);
                done += count;
                if (done > p.Size) throw new InvalidDataException("Download exceeded catalog size.");
                _progress.Value = 100d * done / p.Size;
                var speed = sw.Elapsed.TotalSeconds > 0.2 ? (done / 1048576d) / sw.Elapsed.TotalSeconds : 0;
                _status.Text = $"Downloading {done / 1048576d:F1} / {p.Size / 1048576d:F1} MiB ({speed:F1} MiB/s)";
            }
            await output.FlushAsync(_cts.Token);
            await Install(p, temp, _cts.Token);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    async Task Install(Package p, string zipPath, CancellationToken token)
    {
        if (new FileInfo(zipPath).Length != p.Size) throw new InvalidDataException("Runtime archive size differs from catalog.");
        await using (var stream = File.OpenRead(zipPath)) if (!Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).Equals(p.Hash, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 mismatch; runtime was not installed.");
        var target = Target(p); var staging = target + ".staging"; var backup = target + ".backup";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        Directory.CreateDirectory(staging);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            var root = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
            for (int i = 0; i < zip.Entries.Count; i++)
            {
                token.ThrowIfCancellationRequested(); var entry = zip.Entries[i];
                var name = entry.FullName.Replace('\\','/');
                if (p.Id == "easyocr") { if (!name.StartsWith("easyocr/", StringComparison.Ordinal)) throw new InvalidDataException("Unexpected EasyOCR ZIP layout."); name = name[8..]; }
                if (name.Length == 0 || name.EndsWith('/')) continue;
                var path = Path.GetFullPath(Path.Combine(staging, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe ZIP path.");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); entry.ExtractToFile(path, true);
                _progress.Value = 100d * (i + 1) / zip.Entries.Count; _status.Text = $"Extracting {i+1:N0} / {zip.Entries.Count:N0}";
            }
            if (!File.Exists(Path.Combine(staging, Path.GetFileName(Exe(p)))) ||
                (p.Id == "tesseract" && !File.Exists(Path.Combine(staging,"libtesseract-5.dll")))) throw new InvalidDataException("Runtime archive is incomplete.");
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            if (Directory.Exists(target)) Directory.Move(target, backup);
            try { Directory.Move(staging, target); } catch { if (Directory.Exists(backup) && !Directory.Exists(target)) Directory.Move(backup, target); throw; }
            if (Directory.Exists(backup)) Directory.Delete(backup, true);
            _status.Text = $"Installed {p.Id}; files present. Run Verify for executable check.";
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
    async Task Verify()
    {
        var p = Selected; if (!Present(p)) throw new InvalidDataException("Runtime files are incomplete.");
        var start = new ProcessStartInfo(Exe(p)) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add(p.Id == "easyocr" ? "--version" : "--version");
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Runtime did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts!.Token); timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var stdout = child.StandardOutput.ReadToEndAsync(); var stderr = child.StandardError.ReadToEndAsync();
        try { await child.WaitForExitAsync(timeout.Token); } catch { if (!child.HasExited) child.Kill(true); throw; }
        if (child.ExitCode != 0) throw new InvalidDataException((await stderr).Trim());
        _status.Text = $"{p.Id} executable verified: {(await stdout).Trim()}";
    }
}
