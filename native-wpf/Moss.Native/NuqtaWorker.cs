using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Moss.Native;

/// <summary>One isolated, persistent CPU llama.cpp server for sequential Nuqta OCR.</summary>
internal sealed class NuqtaWorker : IAsyncDisposable
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static readonly SemaphoreSlim ProcessGate = new(1, 1);
    static readonly SemaphoreSlim RequestGate = new(1, 1);
    Process? _server;
    string? _loadedProfile;
    Uri? _endpoint;
    string _lastError = "";

    internal event Action<string>? StatusChanged;
    internal long PeakWorkingSetBytes => _server is { HasExited: false } ? _server.PeakWorkingSet64 : 0;
    internal bool IsRunning => _server is { HasExited: false };
    internal double LastStartupSeconds { get; private set; }

    internal static string RuntimeDirectory => Path.Combine(ModelRegistry.DataDirectory, "runtime", "llama-cpp", "b13159-cpu");
    internal static string ServerPath => Path.Combine(RuntimeDirectory, "llama-server.exe");
    internal static string ProfileDirectory(int profile) => Path.Combine(ModelRegistry.DataDirectory, "models", profile == 18 ? "nuqta-4b" : "nuqta-0.8b");
    internal static string ModelPath(int profile) => Path.Combine(ProfileDirectory(profile), profile == 18 ? "nuqta-ocr-4b-Q4_K_M.gguf" : "nuqta-ocr-0.8b-Q4_K_M.gguf");
    internal static string ProjectorPath(int profile) => Path.Combine(ProfileDirectory(profile), profile == 18 ? "nuqta-ocr-4b-mmproj-f16.gguf" : "nuqta-ocr-0.8b-mmproj-f16.gguf");
    internal static long RequiredRamBytes(int profile) => profile == 18 ? 6L * 1024 * 1024 * 1024 : (long)(1.6 * 1024 * 1024 * 1024);
    internal static long AvailablePhysicalRamBytes()
    {
        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref memory) ? checked((long)memory.AvailablePhysical) : 0;
    }

    internal async Task<string> RecognizeAsync(BitmapSource image, int profile, CancellationToken token)
    {
        await RequestGate.WaitAsync(token);
        try
        {
            await EnsureStartedAsync(profile, token);
            var png = await Task.Run(() => EncodePng(image), token);
            var body = new
            {
                model = "nuqta",
                temperature = 0,
                max_tokens = 4096,
                stream = false,
                messages = new[]
                {
                    new { role = "user", content = new object[]
                    {
                        new { type = "text", text = "Transcribe only text visible in this document. Preserve every visible Arabic letter and diacritic, English text, original wording, line order, and paragraph breaks. Represent visible tables as Markdown tables. Do not correct, complete, paraphrase, infer, or invent missing content. Mark genuinely unreadable text as [غير واضح]. Return only the transcription." },
                        new { type = "image_url", image_url = new { url = "data:image/png;base64," + Convert.ToBase64String(png) } }
                    } }
                }
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_endpoint!, "v1/chat/completions"))
            { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var json = await response.Content.ReadAsStringAsync(token);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(json);
            var content = doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content");
            if (content.ValueKind == JsonValueKind.String) return content.GetString()?.Trim() ?? "";
            if (content.ValueKind == JsonValueKind.Array)
                return string.Join("\n", content.EnumerateArray().Where(x => x.TryGetProperty("text", out _))
                    .Select(x => x.GetProperty("text").GetString())).Trim();
            throw new InvalidDataException("llama.cpp returned no transcription text");
        }
        finally { RequestGate.Release(); }
    }

    async Task EnsureStartedAsync(int profile, CancellationToken token)
    {
        var key = profile == 18 ? "nuqta-4b" : "nuqta-0.8b";
        if (_server is { HasExited: false } && _loadedProfile == key) return;
        await ProcessGate.WaitAsync(token);
        try
        {
            if (_server is { HasExited: false } && _loadedProfile == key) return;
            await StopCoreAsync();
            if (RuntimeInformation.OSArchitecture != Architecture.X64 || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                throw new PlatformNotSupportedException("The separately downloaded llama.cpp runtime supports Windows x64 only.");
            if (!File.Exists(ServerPath)) throw new FileNotFoundException("Install the optional llama.cpp CPU runtime from Model Manager first.", ServerPath);
            if (!File.Exists(ModelPath(profile)) || !File.Exists(ProjectorPath(profile)))
                throw new FileNotFoundException($"{key} requires both its GGUF weights and mmproj. Install it from Model Manager.");
            var available = AvailablePhysicalRamBytes();
            var minimum = RequiredRamBytes(profile) + 3_253L * 1024 * 1024;
            if (available <= 0)
                throw new InvalidOperationException("Windows could not report available physical memory; Nuqta was not started to preserve the Safe Mode reserve.");
            if (available < minimum)
                throw new InvalidOperationException($"{key} needs about {RequiredRamBytes(profile) / 1073741824d:F1} GB RAM and the Safe Mode reserve. Available RAM is {available / 1073741824d:F1} GB; close other applications before retrying.");

            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            var start = new ProcessStartInfo(ServerPath)
            {
                WorkingDirectory = RuntimeDirectory, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-m"); start.ArgumentList.Add(ModelPath(profile));
            start.ArgumentList.Add("--mmproj"); start.ArgumentList.Add(ProjectorPath(profile));
            start.ArgumentList.Add("--ctx-size"); start.ArgumentList.Add("8192");
            start.ArgumentList.Add("--image-max-tokens"); start.ArgumentList.Add("4096");
            start.ArgumentList.Add("--temp"); start.ArgumentList.Add("0");
            start.ArgumentList.Add("--threads"); start.ArgumentList.Add("2");
            start.ArgumentList.Add("-ngl"); start.ArgumentList.Add("0");
            start.ArgumentList.Add("--no-mmproj-offload");
            start.ArgumentList.Add("--host"); start.ArgumentList.Add("127.0.0.1");
            start.ArgumentList.Add("--port"); start.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _server = Process.Start(start) ?? throw new InvalidOperationException("Could not start the isolated llama.cpp server.");
            var startupWatch = Stopwatch.StartNew();
            _server.OutputDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastError = e.Data; };
            _server.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) _lastError = e.Data; };
            _server.BeginOutputReadLine(); _server.BeginErrorReadLine();
            _loadedProfile = key;
            _endpoint = new Uri($"http://127.0.0.1:{port}/");
            StatusChanged?.Invoke($"Loading {key} in the isolated CPU worker…");
            var deadline = DateTime.UtcNow.AddMinutes(12);
            while (DateTime.UtcNow < deadline)
            {
                token.ThrowIfCancellationRequested();
                if (_server.HasExited) throw new InvalidOperationException("llama.cpp exited while loading: " + _lastError);
                try
                {
                    using var health = await Http.GetAsync(new Uri(_endpoint, "health"), token);
                    if (health.IsSuccessStatusCode) { LastStartupSeconds = startupWatch.Elapsed.TotalSeconds; StatusChanged?.Invoke($"{key} loaded; reusing session for subsequent pages."); return; }
                }
                catch (HttpRequestException) { }
                await Task.Delay(400, token);
            }
            throw new TimeoutException("llama.cpp did not finish loading within 12 minutes. " + _lastError);
        }
        catch
        {
            await StopCoreAsync();
            throw;
        }
        finally { ProcessGate.Release(); }
    }

    internal async Task StopAsync()
    {
        await ProcessGate.WaitAsync();
        try { await StopCoreAsync(); }
        finally { ProcessGate.Release(); }
    }

    async Task StopCoreAsync()
    {
        var process = _server;
        _server = null; _endpoint = null; _loadedProfile = null; _lastError = ""; LastStartupSeconds = 0;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch { }
        finally { process.Dispose(); }
    }

    static byte[] EncodePng(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream(); encoder.Save(stream); return stream.ToArray();
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
