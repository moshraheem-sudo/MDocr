using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using MessageBox = System.Windows.MessageBox;

namespace Moss.Native;

public sealed partial class ModelManagerWindow
{
    Task Storage()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Choose model and runtime storage (restart required)" };
        if (dialog.ShowDialog(this) == true)
        {
            var config = MainWindow.StorageConfigPath;
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            File.WriteAllText(config,dialog.FolderName);
            _message.Text = "Restart to use " + dialog.FolderName + ". Existing files stay in place.";
        }
        return Task.CompletedTask;
    }

    async Task InstallRuntime()
    {
        var target = TesseractDirectory;
        var source = ModelRegistry.TesseractPortableDirectory;
        if (!File.Exists(Path.Combine(source,"tesseract.exe")))
        {
            var pick = new Microsoft.Win32.OpenFolderDialog { Title = "Select trusted Tesseract x64 runtime folder (exe and DLLs only)" };
            if (pick.ShowDialog(this) != true) return;
            source = pick.FolderName;
        }
        source = Path.GetFullPath(source);
        var exe = Path.Combine(source,"tesseract.exe");
        var files = Directory.GetFiles(source,"*.dll").Append(exe).ToArray();
        if (!File.Exists(exe) || !File.Exists(Path.Combine(source,"libtesseract-5.dll")))
            throw new InvalidDataException("Select a complete Tesseract 5 runtime.");
        if (MessageBox.Show(this,$"Use Tesseract from {source}? Local runtime · {files.Sum(f => new FileInfo(f).Length)/1048576d:F1} MiB · no download.",
            "Tesseract",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Directory.CreateDirectory(target);
        var config = Path.Combine(target,"runtime.txt");
        var temp = config + ".new";
        await File.WriteAllTextAsync(temp,source);
        File.Move(temp,config,true);
        _stopWorker();
        _verified.Clear();
        _message.Text = "Runtime selected. Verify the language profile.";
    }

    static async Task VerifyTesseract(ModelEntry model)
    {
        if (!File.Exists(ModelRegistry.TesseractExe)) throw new FileNotFoundException("Tesseract runtime is missing",ModelRegistry.TesseractExe);
        if (!File.Exists(Path.Combine(Path.GetDirectoryName(ModelRegistry.TesseractExe)!,"libtesseract-5.dll")))
            throw new FileNotFoundException("Tesseract runtime is incomplete (missing libtesseract-5.dll)");
        var start = new ProcessStartInfo(ModelRegistry.TesseractExe) { UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var arg in new[]{"--tessdata-dir",model.PrimaryDir,"--list-langs"}) start.ArgumentList.Add(arg);
        using var child = Process.Start(start)!;
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try { await child.WaitForExitAsync(timeout.Token); }
        catch { if (!child.HasExited) child.Kill(true); throw; }
        var lines = (await output+"\n"+await errors).Split(new[]{'\r','\n'},StringSplitOptions.TrimEntries);
        if (child.ExitCode != 0 || !lines.Contains("ara") || !lines.Contains("eng"))
            throw new InvalidDataException("Tesseract could not enumerate both languages.");
    }

    async Task SetupCpu()
    {
        var python = ModelRegistry.FindPython() ?? throw new InvalidOperationException("Install 64-bit Python 3.11–3.13 first.");
        if (ModelRegistry.EasyOcrProbe().RuntimePresent) { _message.Text = "EasyOCR detected · use Verify"; return; }
        if (MessageBox.Show(this,"Check official CPU wheel sizes online?","EasyOCR",MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _cancelSource = new();
        _cancel.Visibility = Visibility.Visible;
        var token = _cancelSource.Token;
        var workerScript = ModelRegistry.EasyWorkerScript() ?? throw new FileNotFoundException("easyocr_worker.py was not found beside the app or under work/");
        var script = workerScript;
        var info = new ProcessStartInfo(python) { UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true };
        foreach (var arg in new[]{"-I","-u",script,"--setup",DataDirectory}) info.ArgumentList.Add(arg);
        using var proc = Process.Start(info)!;
        using var registration = token.Register(() => { try { proc.Kill(true); } catch { } });
        var errors = proc.StandardError.ReadToEndAsync();
        while (await proc.StandardOutput.ReadLineAsync(token) is string line)
        {
            if (line.StartsWith("TOTAL "))
            {
                var answer = MessageBox.Show(this,$"Download {long.Parse(line[6..])/1048576d:F2} MiB of CPU dependencies into an isolated environment?","EasyOCR",MessageBoxButton.YesNo);
                await proc.StandardInput.WriteLineAsync(answer == MessageBoxResult.Yes ? "yes" : "no");
            }
            else _message.Text = line;
        }
        await proc.WaitForExitAsync(token);
        if (proc.ExitCode != 0) throw new InvalidOperationException((await errors).Trim().Split('\n').Last());
    }

    static async Task<string> StandardHash(Weight file, bool install, CancellationToken token)
    {
        if (!install)
        {
            var record = file.Path + ".sha256";
            return File.Exists(record) ? (await File.ReadAllTextAsync(record,token)).Trim() : "";
        }
        // Resolve the signed 4.1.0 release tree independently of raw file delivery.
        const string api = "https://api.github.com/repos/tesseract-ocr/tessdata/git/";
        using var tree = JsonDocument.Parse(await Client.GetStringAsync(api+"trees/4.1.0",token));
        var blob = tree.RootElement.GetProperty("tree").EnumerateArray().Single(x =>
            x.GetProperty("path").GetString() == Path.GetFileName(file.Path));
        if (blob.GetProperty("size").GetInt64() > 100_000_000) throw new InvalidDataException();
        return "blob:"+blob.GetProperty("sha").GetString();
    }

    static async Task<bool> Valid(string path,string expected,CancellationToken token,string algorithm = "SHA256")
    {
        if (!File.Exists(path) || expected.Length == 0) return false;
        await using var input = File.OpenRead(path);
        if (algorithm == "MD5")
            return Convert.ToHexString(await MD5.HashDataAsync(input,token)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        if (!expected.StartsWith("blob:"))
            return Convert.ToHexString(await SHA256.HashDataAsync(input,token)).Equals(expected,StringComparison.OrdinalIgnoreCase);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        hash.AppendData(System.Text.Encoding.ASCII.GetBytes($"blob {input.Length}\0"));
        byte[] buffer = new byte[65536];
        int n;
        while ((n = await input.ReadAsync(buffer,token)) > 0) hash.AppendData(buffer,0,n);
        return Convert.ToHexString(hash.GetHashAndReset()).Equals(expected[5..],StringComparison.OrdinalIgnoreCase);
    }

    static async Task RecordHash(string path,CancellationToken token)
    {
        await using var input = File.OpenRead(path);
        var value = Convert.ToHexString(await SHA256.HashDataAsync(input,token));
        await File.WriteAllTextAsync(path+".sha256",value,token);
    }

    async Task Transfer(Weight file,string temp,long total,long done,Stopwatch clock,CancellationToken token)
    {
        using var response = await Client.GetAsync(file.Url,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true);
        byte[] buffer = new byte[131072];
        long last = 0;
        int n;
        while ((n = await stream.ReadAsync(buffer,token)) > 0)
        {
            done += n;
            if (done > total) throw new InvalidDataException("Download exceeded the server-declared size");
            await output.WriteAsync(buffer.AsMemory(0,n),token);
            if (clock.ElapsedMilliseconds - last < 150 && done != total) continue;
            last = clock.ElapsedMilliseconds;
            _message.Text = $"{100d*done/total:F1}% · {done/1048576d:F1}/{total/1048576d:F1} MiB · {done/1048576d/Math.Max(.01,clock.Elapsed.TotalSeconds):F2} MiB/s";
        }
    }
}
