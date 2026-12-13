using System.IO;

namespace Moss.Native;

/// <summary>Authoritative model/engine registry shared by the toolbar, the
/// Model Manager, saved settings and the OCR dispatch. File-system facts are
/// probed here exactly once per call site; worker-verified readiness (OCRia
/// session load, PaddleOCR hash/session verification) is passed in by the
/// caller because only the worker can prove it. A model is never reported
/// Ready merely because its files exist.</summary>
public enum ModelState
{
    Available,
    NotInstalled,
    PartiallyInstalled,
    Installed,
    RuntimeMissing,
    VerificationRequired,
    Ready,
    RepairRequired
}

public static class ModelStateText
{
    public static string Label(ModelState state) => state switch
    {
        ModelState.Available => "Available on disk",
        ModelState.NotInstalled => "Not installed",
        ModelState.PartiallyInstalled => "Partially installed",
        ModelState.RuntimeMissing => "Runtime missing",
        ModelState.VerificationRequired => "Verification required",
        ModelState.Installed => "Installed",
        ModelState.Ready => "Ready",
        ModelState.RepairRequired => "Repair required",
        _ => "Unknown"
    };
}

public sealed class ModelEntry
{
    public string Id = "";
    public string Name = "";
    public string Languages = "";
    public int EngineIndex = -1;
    public ModelState State = ModelState.NotInstalled;
    public long SizeBytes;
    public string Detail = "";
    public string PrimaryDir = "";

    public string StateLabel => ModelStateText.Label(State);
    public string SizeLabel => SizeBytes > 0
        ? $"{SizeBytes:N0} bytes ({SizeBytes / 1048576d:F1} MiB)"
        : "no files";
}

/// <summary>An evaluated candidate model that is NOT operational: no files are
/// present, nothing was downloaded, and no inference has run. Candidates are
/// shown for transparency only; they never appear as selectable engines and
/// have no Download/Set-Default action until a real, verified integration
/// (weights inspected, tensors contract-checked, inference benchmarked on
/// the Arabic/English ladder) promotes them into Build() above.</summary>
public sealed class CandidateEntry
{
    public string Name = "";
    public string Languages = "";
    public string Weights = "";
    public string License = "";
    public string Verdict = "";
    public ModelState State = ModelState.NotInstalled;
}

public sealed class EasyOcrProbeResult
{
    public string? PythonExe;
    public string TorchVersion = "";
    public string EasyOcrVersion = "";
    public bool RuntimePresent;
    public bool DetectorPresent;
    public bool ArabicPresent;
    public bool EnglishPresent;
    public List<string> Missing = new();
    public string Summary = "";

    public bool WeightsPresent => DetectorPresent && ArabicPresent;
}

public static class ModelRegistry
{
    public static string DataDirectory => MainWindow.ResolveDataDirectory();

    public static string OcriaDirectory => Path.Combine(DataDirectory, "models", "ocria-nano");
    public static string PaddleDirectory => Path.Combine(DataDirectory, "models", "paddle-ppocrv5-ar");
    public static string RuntimesDirectory => Path.Combine(DataDirectory, "runtimes");
    public static string EasyOcrRuntimeDirectory => Path.Combine(RuntimesDirectory, "easyocr");
    public static string TesseractRuntimeDirectory => Path.Combine(RuntimesDirectory, "tesseract");
    public static string TesseractToolsDirectory => Path.Combine(DataDirectory, "tools", "tesseract");
    public static string TesseractExe
    {
        get
        {
            var rtExe = Path.Combine(TesseractRuntimeDirectory, "tesseract.exe");
            if (File.Exists(rtExe) && File.Exists(Path.Combine(TesseractRuntimeDirectory, "libtesseract-5.dll")))
                return rtExe;
            var choice = Path.Combine(TesseractToolsDirectory,"runtime.txt");
            if (File.Exists(choice))
            {
                var chosen = Path.Combine(File.ReadAllText(choice).Trim(), "tesseract.exe");
                if (File.Exists(chosen)) return chosen;
            }
            var toolsExe = Path.Combine(TesseractToolsDirectory, "tesseract.exe");
            if (File.Exists(toolsExe) && File.Exists(Path.Combine(TesseractToolsDirectory, "libtesseract-5.dll")))
                return toolsExe;
            var portableExe = Path.Combine(TesseractPortableDirectory, "tesseract.exe");
            if (File.Exists(portableExe) && File.Exists(Path.Combine(TesseractPortableDirectory, "libtesseract-5.dll")))
                return portableExe;
            return toolsExe;
        }
    }
    public static string TesseractPortableDirectory
    {
        get
        {
            var direct = Path.Combine(DataDirectory, "models", "Tesseract");
            if (Directory.Exists(direct)) return direct;
            return Path.Combine(DataDirectory, "models", "Tesseract-OCR");
        }
    }
    public static string EasyOcrDirectory => Path.Combine(DataDirectory, "models", "easyocr_models");
    public static string Nuqta08Directory => Path.Combine(DataDirectory, "models", "nuqta-0.8b");
    public static string Nuqta4bDirectory => Path.Combine(DataDirectory, "models", "nuqta-4b");
    public static string NuqtaRuntimeDirectory => Path.Combine(DataDirectory, "runtime", "llama-cpp", "b13159-cpu");
    public const string Nuqta08ModelSha256 = "e68f6da1531330fa499e30f4b8d240936299ee6e1e2865dd01aa8ec482960f07";
    public const string Nuqta08ProjectorSha256 = "ca24aaf3a572147676411ba661f754eeadb66aa1daf8d133dc001e556370ed41";
    public const string Nuqta4bModelSha256 = "f404e54dbedd6984058b512c5401fa3288b3debf14f4213cd1bc2ce31e961e5e";
    public const string Nuqta4bProjectorSha256 = "69499fb23498321a16c6467084e55cf9a294d69b49809c8b962df5db4ab11026";

    /// <summary>Path of the persistent verification receipt for a managed model.
    /// Written only after the worker has verified the files (size + SHA-256 pins,
    /// YAML/dictionary contracts, ONNX session load); see
    /// <see cref="WriteVerificationReceipt"/>.</summary>
    public static string VerificationReceiptPath(string directory, string id) =>
        Path.Combine(directory, $"moss-verified-{id}.json");

    /// <summary>Persists a verification receipt recording the exact length and
    /// SHA-256 of every verified file (paths stored relative to the receipt
    /// directory, so a relocated install stays valid). The receipt is the
    /// durable record of a past successful worker verification; it is only
    /// trusted while every recorded file still matches byte-for-byte.</summary>
    public static void WriteVerificationReceipt(string directory, string id, IEnumerable<string> absolutePaths)
    {
        Directory.CreateDirectory(directory);
        var files = new List<object>();
        foreach (var path in absolutePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var stream = File.OpenRead(path);
            files.Add(new
            {
                rel = Path.GetRelativePath(directory, path).Replace('\\', '/'),
                length = info.Length,
                sha256 = Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant()
            });
        }
        var payload = new { id, verifiedUtc = DateTime.UtcNow.ToString("o"), tool = "MOSS worker verification (size/SHA-256 + session load)", files };
        File.WriteAllText(VerificationReceiptPath(directory, id),
            System.Text.Json.JsonSerializer.Serialize(payload, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>True only while a stored receipt exists, parses, names this
    /// model, and every expected file still exists with the recorded length
    /// and SHA-256. Any change, corruption, truncation, missing file or
    /// unreadable receipt returns false, so the model falls back to
    /// "Verification required" and can be re-verified (never silently trusted).</summary>
    public static bool VerificationReceiptValid(string directory, string id, IEnumerable<string> absolutePaths)
    {
        try
        {
            var receipt = VerificationReceiptPath(directory, id);
            if (!File.Exists(receipt)) return false;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(receipt));
            var root = doc.RootElement;
            if (!root.TryGetProperty("id", out var idEl) || idEl.GetString() != id) return false;
            if (!root.TryGetProperty("files", out var files) || files.ValueKind != System.Text.Json.JsonValueKind.Array) return false;
            var recorded = files.EnumerateArray().ToList();
            var expected = absolutePaths.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (recorded.Count == 0 || recorded.Count != expected.Count) return false;
            foreach (var path in expected)
            {
                var rel = Path.GetRelativePath(directory, path).Replace('\\', '/');
                var record = recorded.FirstOrDefault(r =>
                    string.Equals(r.TryGetProperty("rel", out var relEl) ? relEl.GetString() : null, rel, StringComparison.OrdinalIgnoreCase));
                if (record.ValueKind == System.Text.Json.JsonValueKind.Undefined) return false;
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != record.GetProperty("length").GetInt64()) return false;
                using var sha = System.Security.Cryptography.SHA256.Create();
                using var stream = File.OpenRead(path);
                if (!string.Equals(Convert.ToHexString(sha.ComputeHash(stream)), record.GetProperty("sha256").GetString(), StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch { return false; }
    }

    public static bool NuqtaBenchmarkValid(int engineIndex)
    {
        var dir = engineIndex == 18 ? Nuqta4bDirectory : Nuqta08Directory;
        var id = engineIndex == 18 ? "nuqta-4b" : "nuqta-0.8b";
        var model = Path.Combine(dir, engineIndex == 18 ? "nuqta-ocr-4b-Q4_K_M.gguf" : "nuqta-ocr-0.8b-Q4_K_M.gguf");
        var projector = Path.Combine(dir, engineIndex == 18 ? "nuqta-ocr-4b-mmproj-f16.gguf" : "nuqta-ocr-0.8b-mmproj-f16.gguf");
        var receipt = Path.Combine(dir, "moss-benchmark.json");
        if (!File.Exists(model) || !File.Exists(projector) || !File.Exists(receipt) || !File.Exists(Path.Combine(NuqtaRuntimeDirectory, "llama-server.exe"))) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(receipt));
            var root = doc.RootElement;
            if (root.GetProperty("profile").GetString() != id || root.GetProperty("runtime").GetString() != "b13159" || !root.GetProperty("stable").GetBoolean()) return false;
            if (root.GetProperty("coldStartupSeconds").GetDouble() <= 0 || root.GetProperty("peakWorkingSetBytes").GetInt64() <= 0) return false;
            var files = root.GetProperty("files");
            var expectedHashes = engineIndex == 18 ? new[] { Nuqta4bModelSha256, Nuqta4bProjectorSha256 } : new[] { Nuqta08ModelSha256, Nuqta08ProjectorSha256 };
            var expectedLengths = engineIndex == 18 ? new long[] { 2_899_676_000, 672_423_072 } : new long[] { 559_595_520, 204_986_688 };
            var index = 0;
            foreach (var path in new[] { model, projector })
            {
                var record = files.EnumerateArray().FirstOrDefault(item =>
                    string.Equals(item.GetProperty("name").GetString(), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
                if (record.ValueKind == System.Text.Json.JsonValueKind.Undefined) return false;
                var info = new FileInfo(path);
                if (info.Length != expectedLengths[index] || info.Length != record.GetProperty("length").GetInt64() ||
                    info.LastWriteTimeUtc.Ticks != record.GetProperty("lastWriteTicks").GetInt64() ||
                    record.GetProperty("sha256").GetString() != expectedHashes[index]) return false;
                index++;
            }
            var pages = root.GetProperty("pages");
            return pages.GetArrayLength() == 3 && new[] { "ar", "en", "mixed" }.All(lang => pages.EnumerateArray().Any(page =>
                page.GetProperty("language").GetString() == lang && page.GetProperty("ok").GetBoolean() &&
                page.GetProperty("seconds").GetDouble() > 0 && page.GetProperty("cer").GetDouble() >= 0 && page.GetProperty("wer").GetDouble() >= 0));
        }
        catch { return false; }
    }

    public static long FileSize(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; }
        catch { return 0; }
    }

    public static long DirectorySize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    /// <summary>Resolves a Tesseract variant ("standard"/"fast"/"best"). The execution
    /// path used by the Rust worker is data/tools/tesseract (standard /
    /// tessdata_fast / tessdata_best); the user-added portable install under
    /// data/models/Tesseract-OCR is recognised as a secondary source and is
    /// never copied automatically.</summary>
    public static (string? Exe, string? TessDir, string Source, long Bytes) TesseractResolve(string variant)
    {
        var exe = TesseractExe;
        var tessFolder = variant == "standard" ? "standard" : "tessdata_" + variant;
        var tessDir = Path.Combine(TesseractToolsDirectory, tessFolder);
        var ara = Path.Combine(tessDir, "ara.traineddata");
        var eng = Path.Combine(tessDir, "eng.traineddata");
        if (FileSize(exe)>0 && FileSize(ara)>0 && FileSize(eng)>0 && File.Exists(Path.Combine(Path.GetDirectoryName(exe)!,"libtesseract-5.dll")))
            return (exe, tessDir, "data/tools/tesseract (worker execution path; " + tessFolder + ")",
                FileSize(exe) + FileSize(ara) + FileSize(eng));

        if (variant is "best" or "standard") return (File.Exists(exe) ? exe : null,null,"Profile not installed",0);
        var pExe = Path.Combine(TesseractPortableDirectory, "tesseract.exe");
        var pTess = Path.Combine(TesseractPortableDirectory, "tessdata");
        var pAra = Path.Combine(pTess, "ara.traineddata");
        var pEng = Path.Combine(pTess, "eng.traineddata");
        if (File.Exists(pExe) && File.Exists(pAra) && File.Exists(pEng))
            return (pExe, pTess, "data/models/Tesseract-OCR portable tessdata (not the worker execution path; use Import in Model Manager to copy exe + ara/eng into data/tools/tesseract)",
                FileSize(pExe) + FileSize(pAra) + FileSize(pEng));

        return (null, null, "no tesseract.exe with ara+eng traineddata in data/tools/tesseract or data/models/Tesseract-OCR", 0);
    }

    /// <summary>Locates a Python interpreter with a Lib/site-packages layout.
    /// Preference: EASYOCR_PYTHON, then the newest %LOCALAPPDATA%\Programs\Python
    /// install, then C:\Python*. Returns null when none is found on disk.</summary>
    public static string? FindPython()
    {
        var portablePy = Path.Combine(EasyOcrRuntimeDirectory, "python.exe");
        if (File.Exists(portablePy)) return portablePy;
        var privatePython = Path.Combine(DataDirectory,"runtime","easy","Scripts","python.exe");
        if (File.Exists(privatePython)) return privatePython;
        var configured = Environment.GetEnvironmentVariable("EASYOCR_PYTHON");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;

        var roots = new List<string>();
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var pyRoot = Path.Combine(local, "Programs", "Python");
            if (Directory.Exists(pyRoot)) roots.AddRange(Directory.GetDirectories(pyRoot, "Python*"));
        }
        catch { }
        try
        {
            if (Directory.Exists(@"C:\\")) roots.AddRange(Directory.GetDirectories(@"C:\\", "Python*"));
        }
        catch { }

        string? best = null;
        Version? bestVersion = null;
        foreach (var dir in roots)
        {
            var exe = Path.Combine(dir, "python.exe");
            if (!File.Exists(exe)) continue;
            Version version;
            try { version = new Version(Path.GetFileName(dir).Replace("Python", "")); }
            catch { version = new Version(0, 0); }
            if (bestVersion is null || version > bestVersion) { best = exe; bestVersion = version; }
        }
        return best;
    }

    static string DistInfoVersion(string sitePackages, string package)
    {
        try
        {
            foreach (var dir in Directory.GetDirectories(sitePackages, package + "-*.dist-info"))
            {
                var name = Path.GetFileName(dir);
                var version = name.Substring(package.Length + 1);
                return version.EndsWith(".dist-info")
                    ? version.Substring(0, version.Length - ".dist-info".Length)
                    : version;
            }
        }
        catch { }
        return "";
    }

    /// <summary>Filesystem-only EasyOCR prerequisite probe (no interpreter is
    /// started): Python location, torch + easyocr packages in its
    /// site-packages, and detector/Arabic/English weights in easyocr_models.
    /// English recognition (english_g2.pth) is absent in the current folder, so
    /// the entry is Arabic-only.</summary>
    public static EasyOcrProbeResult EasyOcrProbe()
    {
        var probe = new EasyOcrProbeResult();
        probe.PythonExe = FindPython();
        if (probe.PythonExe is null)
        {
            probe.Missing.Add("Python interpreter (no %LOCALAPPDATA%\\Programs\\Python\\Python*\\python.exe or C:\\Python*\\python.exe found; set EASYOCR_PYTHON)");
        }
        else
        {
            var root = Path.GetDirectoryName(probe.PythonExe)!;
            if (Path.GetFileName(root).Equals("Scripts",StringComparison.OrdinalIgnoreCase)) root = Path.GetDirectoryName(root)!;
            var site = Path.Combine(root, "Lib", "site-packages");
            probe.TorchVersion = DistInfoVersion(site, "torch");
            probe.EasyOcrVersion = DistInfoVersion(site, "easyocr");
            var hasTorch = Directory.Exists(Path.Combine(site, "torch"));
            var hasEasy = Directory.Exists(Path.Combine(site, "easyocr"));
            probe.RuntimePresent = hasTorch && hasEasy;
            if (!hasTorch) probe.Missing.Add("torch (CPU build) in " + site);
            if (!hasEasy) probe.Missing.Add("easyocr package in " + site);
        }

        probe.DetectorPresent = FileSize(Path.Combine(EasyOcrDirectory, "craft_mlt_25k.pth")) == 83152330;
        probe.ArabicPresent = FileSize(Path.Combine(EasyOcrDirectory, "arabic.pth")) == 215400714;
        probe.EnglishPresent = FileSize(Path.Combine(EasyOcrDirectory, "english_g2.pth")) == 15143997;
        if (!probe.DetectorPresent) probe.Missing.Add("detection weights craft_mlt_25k.pth in " + EasyOcrDirectory);
        if (!probe.ArabicPresent) probe.Missing.Add("Arabic recognition weights arabic.pth in " + EasyOcrDirectory);
        if (!probe.EnglishPresent) probe.Missing.Add("English recognition weights english_g2.pth in " + EasyOcrDirectory);

        var state = probe.RuntimePresent && probe.WeightsPresent
            ? "runtime and Arabic weights present; first use lazy-loads the Reader (CPU)"
            : "not runnable yet";
        var english = probe.EnglishPresent ? "English recognition weights present" : "English recognition weights absent (Arabic only)";
        probe.Summary = $"{state}; Python: {(probe.PythonExe ?? "none found")}" +
                        (probe.TorchVersion.Length > 0 ? $"; torch {probe.TorchVersion}" : "") +
                        (probe.EasyOcrVersion.Length > 0 ? $"; easyocr {probe.EasyOcrVersion}" : "") +
                        $"; detector {(probe.DetectorPresent ? "present" : "MISSING")}; Arabic {(probe.ArabicPresent ? "present" : "MISSING")}; {english}" +
                        (probe.Missing.Count > 0 ? $"; missing: {string.Join("; ", probe.Missing)}" : "");
        return probe;
    }

    /// <summary>Finds easyocr_worker.py next to the app (distribution staging)
    /// or under work/ when walking up from the app directory (development).</summary>
    public static string? EasyWorkerScript()
    {
        var starts = new List<string> { AppContext.BaseDirectory };
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)) starts.Add(Path.GetDirectoryName(processPath) ?? "");
        foreach (var start in starts)
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var beside = Path.Combine(dir.FullName, "easyocr_worker.py");
                if (File.Exists(beside)) return beside;
                var inWork = Path.Combine(dir.FullName, "work", "easyocr_worker.py");
                if (File.Exists(inWork)) return inWork;
            }
        }
        return null;
    }

    /// <summary>Non-operational candidates evaluated from publisher cards and
    /// file metadata. No entries become selectable until local inference and
    /// the Arabic/English benchmark pass. See CHECKPOINT.md for evidence.</summary>
    public static List<CandidateEntry> Candidates() => new()
    {
        new() { Name = "Nuqta Arabic OCR 0.8B Q4_K_M (GGUF + vision projector)", Languages = "Arabic (printed; visible diacritics), mixed Arabic/English", Weights = "nuqta-ocr-0.8b-Q4_K_M.gguf 559,595,520 B + nuqta-ocr-0.8b-mmproj-f16.gguf 204,986,688 B = 764,582,208 B total", License = "Apache-2.0", Verdict = "PROMISING OPTIONAL CPU PROFILE; not operational until MOSS inference and corpus benchmark pass. Publisher reports about 1.6 GB RAM, Q4_K_M CPU timing 21 s at 1.2 MP / 39 s at 2.4 MP (8-thread laptop), and strong printed tashkeel handling. Slower than current lightweight OCR paths; value is Arabic diacritics and document reading. Requires llama.cpp mtmd with Qwen3.5 support and both GGUF files. HF ETag SHA-256: model 3ae5de8b53b2b4b37899ed43b445c7a658f8cc7c607793fdfaccd9f6fed6103e; mmproj d30b1a27498bef7e72e5c182ea7561ccb2ef5a13bad56f6b73926c1e413fff5c.", State = ModelState.VerificationRequired },
        new() { Name = "Nuqta Arabic OCR 4B Q4_K_M (advanced; GGUF + vision projector)", Languages = "Arabic printed documents, diacritics and tables", Weights = "nuqta-ocr-4b-Q4_K_M.gguf 2,899,676,000 B + nuqta-ocr-4b-mmproj-f16.gguf 672,423,072 B = 3,572,099,072 B total", License = "Apache-2.0", Verdict = "ADVANCED OPTIONAL ONLY; not operational or default until measured on MOSS. Publisher reports about 6 GB RAM and about 2.5 minutes per 2.4 MP page on CPU; publisher reports improved document/table accuracy versus 0.8B. Keep CPU profile off by default; hardware offload only after driver/resource validation. Requires llama.cpp mtmd/Qwen3.5 and both files. HF ETag SHA-256: model c2543e99104056b0d4cb3564b22d75d5152d338a7ba168ba2bc6907457d0c3ed; mmproj f5aedf09d89c1453bc669a2ed8436f91cf02c7eb9aaf4e6a0da1468abfd55d1a.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Medium recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 64,149,038 B; ~64.3 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Medium, worker profile sq-medium): same CTC contract as Small. Publisher CER 3.9% on Kraken test, not MOSS; diplomatic conventions may differ from modern OCR. ONNX SHA-256 not published in sidecar.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Small recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 13,590,885 B; ~13.7 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Small, worker profile sq-small): 96 px RGB lines; CTC softmax [batch,time,1623], blank 0, dict class offset +1; needs 96 px preprocessing and tested Arabic logical-order decoding. Publisher CER 5.4% is Kraken's test, not MOSS. Publisher does not expose ONNX SHA-256 in squiddle.json.", State = ModelState.VerificationRequired },
        new() { Name = "Squiddle PP-OCRv6 Tiny recognizer (ONNX)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "ONNX 3,153,019 B; ~3.28 MB profile with dict/config; existing Paddle detector reused", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (Squiddle PP-OCRv6 Tiny, worker profile sq-tiny): same CTC contract as Small. Publisher CER 8.7% on Kraken test, not MOSS. ONNX SHA-256 pinned from the publisher repository LFS hash.", State = ModelState.VerificationRequired },
        new() { Name = "Kraken PP-OCRv6 native safetensors (small-models-for-glam)", Languages = "Arabic + English (44 langs/10 scripts)", Weights = "small.safetensors 13,065,380 B", License = "Apache-2.0", Verdict = "SUPERSEDED for this app by Squiddle's ONNX conversion of this model family: the original requires Kraken/Python runtime and cannot use the existing ONNX worker.", State = ModelState.RuntimeMissing },
        new() { Name = "PaddleOCR v5 English recognizer (en_PP-OCRv5_mobile_rec_onnx)", Languages = "English", Weights = "ONNX 7,848,423 B SHA-256 b5f833dfc5d0eb71da397b4efa06ebeee9b431b690a47d6af40d77d8eabc557f; yml 3,964 B; generated dict 1,416 B; reuse installed Paddle detector", License = "Apache-2.0", Verdict = "INTEGRATED CATALOG (PaddleOCR v5 English, worker profile en): pinned upstream; same single CTC worker path with LTR decode. Not operational until Model Manager Verify loads both sessions and MOSS inference/benchmark passes.", State = ModelState.VerificationRequired },
        new() { Name = "PaddleOCR v6 Small detector + recognizer (ONNX)", Languages = "Documented Chinese/English; Arabic not documented", Weights = "det 9,880,512 B + rec 21,159,378 B = 31,039,890 B, plus configs", License = "Apache-2.0", Verdict = "DEFERRED: recognition is CTC+NRTR multi-head, unlike this worker's single CTC output; requires custom decoder and tensor validation. Does not provide verified Arabic support; detector adds 9.88 MB instead of reusing current detector. Mirror-published hashes require upstream confirmation.", State = ModelState.VerificationRequired },
        new() { Name = "Arabic PP-OCRv6 Small rec (medyas experimental)", Languages = "Arabic printed", Weights = "PaddleInference inference.pdiparams 12,381,492 B + config/dict; no ONNX file", License = "Apache-2.0", Verdict = "PROMISING BUT NOT CURRENTLY LOADABLE: publisher now provides a deployable PaddleInference export (the earlier checkpoint claiming no deployable export is stale), but not ONNX. Model card reports 10.2% selection CER / 13.5% held-out CER and 47.3% held-out WER; these are publisher results, not MOSS. Needs conversion/ORT contract and local benchmark.", State = ModelState.VerificationRequired },
        new() { Name = "ocrs (robertknight) + RTen models", Languages = "Latin only (upstream README)", Weights = "RTen detector 2,523,564 B + recognizer 9,716,444 B = 12,240,008 B", License = "Engine Apache-2.0/MIT; weights CC-BY-SA-4.0", Verdict = "EXCLUDED: publisher says Latin-only and early preview; misses Arabic and duplicates English OCR. RTen is a new inference dependency (not in this app's ORT path); model ShareAlike terms need separate distribution review.", State = ModelState.RepairRequired },
        new() { Name = "docTR Mobile ONNX (openmasq/doctr-onnx)", Languages = "Latin-script documents", Weights = "DB 16,076,966 B + CRNN 8,331,379 B = 24,408,345 B", License = "Apache-2.0", Verdict = "DEFERRED/REDUNDANT: publisher SHA-256: DB 5a82788a1907dccec9978c756f56d386fd2242597ba2630322da063af44cf4d3; CRNN d89bbd3e732261c341c4cd50e3ad879233c852062866fd55b32c7d431dce301d. Card targets Latin-script documents; needs separate DB+CRNN pipeline beside the smaller English CTC candidate.", State = ModelState.VerificationRequired },
        new() { Name = "TrOCR Small Printed (Xenova ONNX)", Languages = "English printed receipts (SROIE)", Weights = "Full repo 832 MB; quantized encoder+decoder pair about 63.6 MB plus tokenizer/config", License = "Model-weight license not explicit on linked model card", Verdict = "EXCLUDED: English-only autoregressive encoder-decoder, needs image-line crops and token generation; highly redundant. Model license and MOSS throughput/accuracy are not established.", State = ModelState.RepairRequired },
        new() { Name = "TrOCR Small Handwritten (Microsoft)", Languages = "English handwriting", Weights = "pytorch_model.bin 246 MB", License = "No explicit license shown on linked small-model card", Verdict = "EXCLUDED: English-only autoregressive model; linked checkpoint is PyTorch rather than ONNX and its required runtime/weight license are not established. Redundant for current multilingual OCR goals.", State = ModelState.RepairRequired },
        new() { Name = "Kraken Arabic historical manuscripts (Archatext Arams-28k)", Languages = "Historical Arabic handwriting", Weights = "arman_run1_best.mlmodel 20,139,390 B (174 output classes)", License = "CC-BY-NC-SA-4.0", Verdict = "EXCLUDED from the distributable catalog: non-commercial/share-alike model license conflicts with the app's general distribution; Kraken-native format also needs separate runtime and line segmentation. Domain-limited, not general Arabic print OCR.", State = ModelState.RepairRequired }
    };

    /// <summary>Builds every model entry. Worker-proven facts are parameters:
    /// ocriaReady (session loaded and verified by the worker), paddleState
    /// (worker paddle_status state string), windowsLanguages (installed packs).</summary>
    public static List<ModelEntry> Build(bool ocriaReady, string paddleState, IReadOnlyList<string> windowsLanguages)
    {
        var entries = new List<ModelEntry>();

        entries.Add(new ModelEntry { Id="auto", Name="Auto Hybrid OCR", Languages="PDF text + installed OCR", State=ModelState.Ready, EngineIndex=0 });
        var ocriaBytes = Directory.Exists(OcriaDirectory) ? Directory.GetFiles(OcriaDirectory)
            .Where(f => Path.GetExtension(f) is ".onnx" or ".bin").Sum(FileSize) : 0;
        var ocriaManifest = File.Exists(Path.Combine(OcriaDirectory, "manifest.json"));
        entries.Add(new ModelEntry
        {
            Id = "ocria", Name = "OCRia-nano 1.5", Languages = "Arabic, English", EngineIndex = 1,
            State = ocriaReady && ocriaManifest && ocriaBytes > 0 ? ModelState.Ready
                : ocriaManifest ? ModelState.VerificationRequired
                : ocriaBytes > 0 ? ModelState.PartiallyInstalled
                : ModelState.NotInstalled,
            SizeBytes = ocriaBytes,
            PrimaryDir = OcriaDirectory,
            Detail = $"Dir: {OcriaDirectory}\nManifest: {(ocriaManifest ? "present" : "MISSING")}\n" +
                     $"Runtime: local ONNX Runtime (bundled); readiness is proven by the worker session load, not by files alone."
        });

        var paddleFiles = new[] { "det.onnx", "det.yml", "rec.onnx", "rec.yml", "rec_dict.txt" }
            .Count(f => File.Exists(Path.Combine(PaddleDirectory, f)));
        entries.Add(new ModelEntry
        {
            Id = "paddle", Name = "PaddleOCR PP-OCRv5 Arabic", Languages = "Arabic", EngineIndex = 2,
            State = paddleState switch
            {
                "ready" => ModelState.Ready,
                "installed" => ModelState.VerificationRequired,
                "partial" => ModelState.PartiallyInstalled,
                "repair_required" => ModelState.RepairRequired,
                "downloading" => ModelState.PartiallyInstalled,
                _ => paddleFiles == 5 ? ModelState.VerificationRequired
                    : paddleFiles > 0 ? ModelState.PartiallyInstalled
                    : ModelState.NotInstalled
            },
            SizeBytes = DirectorySize(PaddleDirectory),
            PrimaryDir = PaddleDirectory,
            Detail = $"Dir: {PaddleDirectory}\nFiles present: {paddleFiles}/5 (det.onnx/det.yml, rec.onnx/rec.yml, rec_dict.txt)\n" +
                     "Integrity: SHA-256 pins + YAML/dictionary checks in the Rust worker; Ready only after the isolated --paddle-worker loads both ONNX sessions."
        });

        var hasArabic = windowsLanguages.Any(l => l.StartsWith("ar", StringComparison.OrdinalIgnoreCase));
        var hasEnglish = windowsLanguages.Any(l => l.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        entries.Add(new ModelEntry
        {
            Id = "win-ar", Name = "Windows OCR Arabic", Languages = "Arabic (ar-SA)", EngineIndex = 3,
            State = hasArabic ? ModelState.Ready : ModelState.RuntimeMissing,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = $"System engine (Windows.Media.Ocr). Installed language packs: {(windowsLanguages.Count == 0 ? "none detected" : string.Join(", ", windowsLanguages))}. " +
                     (hasArabic ? "Arabic pack present." : "No Arabic pack detected; add Arabic (Saudi Arabia) in Windows Settings > Time & language > Language.")
        });
        entries.Add(new ModelEntry
        {
            Id = "win-en", Name = "Windows OCR English", Languages = "English (en-US)", EngineIndex = 4,
            State = hasEnglish ? ModelState.Ready : ModelState.RuntimeMissing,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = $"System engine (Windows.Media.Ocr). Installed language packs: {(windowsLanguages.Count == 0 ? "none detected" : string.Join(", ", windowsLanguages))}. " +
                     (hasEnglish ? "English pack present." : "No English pack detected; add English in Windows Settings > Time & language > Language.")
        });

        entries.Add(new ModelEntry
        {
            Id = "native-pdf", Name = "Native PDF text", Languages = "Embedded text (any)", EngineIndex = 5,
            State = ModelState.Ready,
            SizeBytes = 0,
            PrimaryDir = "",
            Detail = "System engine: PDFium through the local Rust worker (text layer only; scanned pages are reported, not OCRed, by this engine)."
        });

        foreach (var (id, name, index, variant) in new[]
                 {
                     ("tess-fast", "Tesseract Arabic Fast", 7, "fast"),
                     ("tess-best", "Tesseract Arabic Best", 8, "best")
                 })
        {
            var resolved = TesseractResolve(variant);
            var viaTools = resolved.TessDir is not null && resolved.TessDir.StartsWith(TesseractToolsDirectory, StringComparison.OrdinalIgnoreCase);
            entries.Add(new ModelEntry
            {
                Id = id, Name = name, Languages = "Arabic, English (ara+eng)", EngineIndex = index,
                State = resolved.Exe is null ? ModelState.NotInstalled
                    : viaTools ? ModelState.Installed
                    : ModelState.Available,
                SizeBytes = resolved.Bytes - (resolved.Exe == null ? 0 : FileSize(resolved.Exe)),
                PrimaryDir = resolved.TessDir ?? TesseractToolsDirectory,
                Detail = $"Executable: {resolved.Exe ?? "(none)"}\nTessdata: {resolved.TessDir ?? "(none)"} (ara.traineddata + eng.traineddata)\n" +
                         $"Source: {resolved.Source}\n" +
                         "Inference accuracy is measured by the CER ladder (work/bench_engines.py), not assumed from file presence."
            });
        }

        var standard = TesseractResolve("standard");
        entries.Add(new ModelEntry { Id="tess-standard", Name="Tesseract Standard", Languages="Arabic, English (ara+eng)", EngineIndex=10,
            State=standard.Exe is null ? ModelState.NotInstalled : ModelState.Installed,
            SizeBytes=standard.Bytes-(standard.Exe == null ? 0 : FileSize(standard.Exe)),
            PrimaryDir=standard.TessDir ?? Path.Combine(TesseractToolsDirectory,"standard") });

        var probe = EasyOcrProbe();
        foreach (var (id,name,index) in new[] { ("easyocr","EasyOCR Arabic",9), ("easy-mixed","EasyOCR Arabic + English",11), ("easy-en","EasyOCR English",12) })
        {
            var english = index == 12;
            var present = english ? probe.EnglishPresent : probe.ArabicPresent;
            entries.Add(new ModelEntry {
                Id=id, Name=name, EngineIndex=index, Languages=english ? "English" : index==9 ? "Arabic" : "Arabic + English",
                PrimaryDir=EasyOcrDirectory,
                SizeBytes=FileSize(Path.Combine(EasyOcrDirectory,"craft_mlt_25k.pth"))+
                    FileSize(Path.Combine(EasyOcrDirectory,english ? "english_g2.pth" : "arabic.pth")),
                State=present && probe.DetectorPresent && (english ? probe.EnglishPresent : probe.ArabicPresent) ? probe.RuntimePresent ? ModelState.VerificationRequired : ModelState.RuntimeMissing
                    : present ? ModelState.PartiallyInstalled : ModelState.NotInstalled
            });
        }
        entries.Add(PaddleProfileEntry("paddle-en", "PaddleOCR PP-OCRv5 English", 13, "paddle-ppocrv5-en", 7_848_423, false));
        entries.Add(PaddleProfileEntry("sq-tiny", "Squiddle PP-OCRv6 Tiny", 14, "squiddle-ppocrv6-tiny-rec", 3_153_019, true));
        entries.Add(PaddleProfileEntry("sq-small", "Squiddle PP-OCRv6 Small", 15, "squiddle-ppocrv6-small-rec", 13_590_885, true));
        entries.Add(PaddleProfileEntry("sq-medium", "Squiddle PP-OCRv6 Medium", 16, "squiddle-ppocrv6-medium-rec", 64_149_038, true));
        entries.Add(NuqtaEntry("nuqta-0.8b", "Nuqta Arabic OCR 0.8B Q4_K_M", 17, Nuqta08Directory,
            "nuqta-ocr-0.8b-Q4_K_M.gguf", 559_595_520, "nuqta-ocr-0.8b-mmproj-f16.gguf", 204_986_688));
        entries.Add(NuqtaEntry("nuqta-4b", "Nuqta Arabic OCR 4B Q4_K_M (Advanced)", 18, Nuqta4bDirectory,
            "nuqta-ocr-4b-Q4_K_M.gguf", 2_899_676_000, "nuqta-ocr-4b-mmproj-f16.gguf", 672_423_072));
        return entries;
    }

    static ModelEntry NuqtaEntry(string id, string name, int index, string dir, string modelName, long modelSize, string projectorName, long projectorSize)
    {
        var model = Path.Combine(dir, modelName); var projector = Path.Combine(dir, projectorName);
        var modelOk = FileSize(model) == modelSize; var projectorOk = FileSize(projector) == projectorSize;
        var runtime = File.Exists(Path.Combine(NuqtaRuntimeDirectory, "llama-server.exe"));
        var complete = modelOk && projectorOk;
        var ram = index == 18 ? "~6 GB RAM" : "~1.6 GB RAM";
        return new ModelEntry
        {
            Id = id, Name = name, Languages = "Arabic (diacritics), English, mixed", EngineIndex = index,
            PrimaryDir = dir, SizeBytes = FileSize(model) + FileSize(projector),
            State = complete ? runtime ? NuqtaBenchmarkValid(index) ? ModelState.Ready : ModelState.VerificationRequired : ModelState.RuntimeMissing
                : modelOk || projectorOk ? ModelState.PartiallyInstalled : ModelState.NotInstalled,
            Detail = $"GGUF + required mmproj · {ram} published estimate · x64 CPU llama.cpp (2 threads); optional acceleration is not enabled. " +
                $"Runtime: {(runtime ? "present" : "install separately in Model Manager")}. Ready requires a successful local Arabic/English/mixed benchmark."
        };
    }

    /// Catalog entry for a Paddle-family recognizer profile sharing the Arabic
    /// profile's detector. Installed means the recognizer files match their
    /// pinned sizes; Ready additionally requires the Model Manager Verify
    /// (worker loads both ONNX sessions), which the caller tracks.
    private static ModelEntry PaddleProfileEntry(string id, string name, int index, string dirName, long expectedRecSize, bool dictTxt)
    {
        var dir = Path.Combine(DataDirectory, "models", dirName);
        var recPath = Path.Combine(dir, "rec.onnx");
        var recOk = File.Exists(recPath) && new FileInfo(recPath).Length == expectedRecSize;
        var dictOk = File.Exists(Path.Combine(dir, "rec_dict.txt"));
        var ymlOk = File.Exists(Path.Combine(dir, "rec.yml"));
        var dictPresent = !dictTxt || File.Exists(Path.Combine(dir, "dict.txt"));
        var ownComplete = recOk && dictOk && ymlOk && dictPresent;
        var anyOwn = Directory.Exists(dir) && Directory.EnumerateFiles(dir).Any();
        var detOk = File.Exists(Path.Combine(PaddleDirectory, "det.onnx")) && File.Exists(Path.Combine(PaddleDirectory, "det.yml"));
        return new ModelEntry
        {
            Id = id, Name = name, EngineIndex = index,
            Languages = id == "paddle-en" ? "English" : "Arabic + English (44 langs/10 scripts)",
            PrimaryDir = dir,
            SizeBytes = DirectorySize(dir),
            State = ownComplete ? detOk ? ModelState.Installed : ModelState.RuntimeMissing
                : anyOwn ? ModelState.PartiallyInstalled : ModelState.NotInstalled,
            Detail = $"Dir: {dir}\nDetector: shared PP-OCRv5 detector in {PaddleDirectory} ({(detOk ? "present" : "MISSING - downloading this profile first offers (with your confirmation) to install the shared detector; it is stored once and reused by all Paddle profiles")})\n" +
                     "Recognizer pinned by exact size + SHA-256 (publisher LFS hash) in the Rust worker; YAML/dictionary contract-checked at install. " +
                     "Run Verify in the Model Manager: Ready only after the isolated --paddle-worker loads both ONNX sessions. No inference has been benchmarked yet."
        };
    }
}
