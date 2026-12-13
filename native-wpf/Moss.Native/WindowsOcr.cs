using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Moss.Native;

/// <summary>
/// Microsoft Windows OCR (Windows.Media.Ocr) adapter.
/// It reuses the language packs that are already installed in Windows, needs no download
/// and runs fully offline. The recognized words keep their bounding boxes so Arabic line
/// order can be rebuilt (see <see cref="TextTools.OrderWindowsOcrLines"/>).
/// </summary>
public static class WindowsOcr
{
    public sealed class Item
    {
        public string Id { get; init; } = "";
        public string Path { get; init; } = "";
        public string Language { get; init; } = "ar-SA";
    }

    public sealed class PageResult
    {
        public string Id { get; set; } = "";
        public bool Ok { get; set; }
        public string Text { get; set; } = "";
        public string RawText { get; set; } = "";
        public string Error { get; set; } = "";
    }

    public const string Arabic = "ar-SA";
    public const string English = "en-US";

    static string? _script;

    public static string ResolveScript()
    {
        if (_script is not null) return _script;
        var starts = new[] { AppContext.BaseDirectory, Path.GetDirectoryName(Environment.ProcessPath) ?? "" }
            .Where(p => p.Length > 0);
        foreach (var start in starts)
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var direct = Path.Combine(dir.FullName, "winocr.ps1");
                if (File.Exists(direct)) return _script = direct;
                var localAssets = Path.Combine(dir.FullName, "Assets", "winocr.ps1");
                if (File.Exists(localAssets)) return _script = localAssets;
                var assets = Path.Combine(dir.FullName, "native-wpf", "Moss.Native", "Assets", "winocr.ps1");
                if (File.Exists(assets)) return _script = assets;
            }
        }
        throw new FileNotFoundException("The Windows OCR helper script winocr.ps1 was not found beside the application.");
    }

    /// <summary>Recognizes a batch of PNG files with one helper process.</summary>
    public static async Task<List<PageResult>> RecognizeAsync(IReadOnlyList<Item> items, CancellationToken token)
    {
        var results = new List<PageResult>();
        if (items.Count == 0) return results;
        var script = ResolveScript();
        var jobPath = Path.Combine(Path.GetTempPath(), $"moss-ocr-job-{Guid.NewGuid():N}.json");
        var outPath = Path.Combine(Path.GetTempPath(), $"moss-ocr-out-{Guid.NewGuid():N}.json");
        try
        {
            var payload = items.Select(item => new { id = item.Id, path = item.Path, lang = item.Language });
            await File.WriteAllTextAsync(jobPath, JsonSerializer.Serialize(payload), new UTF8Encoding(false), token);
            var info = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Job", jobPath, "-Out", outPath })
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Windows OCR helper could not start");
            var stderr = await process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            if (!File.Exists(outPath))
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr)
                    ? $"Windows OCR helper failed with exit code {process.ExitCode}"
                    : stderr.Trim());
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(outPath, token));
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                var page = new PageResult
                {
                    Id = entry.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                    Ok = entry.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True,
                    Error = entry.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String ? err.GetString() ?? "" : ""
                };
                if (page.Ok && entry.TryGetProperty("lines", out var lines))
                {
                    page.Text = TextTools.OrderWindowsOcrLines(lines, out var raw);
                    page.RawText = raw;
                }
                results.Add(page);
            }
            return results;
        }
        finally
        {
            TryDelete(jobPath);
            TryDelete(outPath);
        }
    }

    /// <summary>Installed Windows OCR language tags, for the Model Manager engine list.</summary>
    public static async Task<List<string>> InstalledLanguagesAsync(CancellationToken token = default)
    {
        var script = ResolveScript();
        var outPath = Path.Combine(Path.GetTempPath(), $"moss-ocr-lang-{Guid.NewGuid():N}.json");
        try
        {
            var info = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script, "-Languages", "-Out", outPath })
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info);
            if (process is null) return [];
            await process.WaitForExitAsync(token);
            if (!File.Exists(outPath)) return [];
            using var document = JsonDocument.Parse(await File.ReadAllTextAsync(outPath, token));
            return document.RootElement.EnumerateArray()
                .Select(item => item.GetString() ?? "")
                .Where(tag => tag.Length > 0).ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"Windows OCR language detection failed: {ex.Message}");
            return [];
        }
        finally { TryDelete(outPath); }
    }

    static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
}
