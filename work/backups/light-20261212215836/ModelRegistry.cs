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
    public static string TesseractToolsDirectory => Path.Combine(DataDirectory, "tools", "tesseract");
    public static string TesseractPortableDirectory => Path.Combine(DataDirectory, "models", "Tesseract-OCR");
    public static string EasyOcrDirectory => Path.Combine(DataDirectory, "models", "easyocr_models");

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

    /// <summary>Resolves a Tesseract variant ("fast"/"best"). The execution
    /// path used by the Rust worker is data/tools/tesseract (tessdata_fast /
    /// tessdata_best); the user-added portable install under
    /// data/models/Tesseract-OCR is recognised as a secondary source and is
    /// never copied automatically.</summary>
    public static (string? Exe, string? TessDir, string Source, long Bytes) TesseractResolve(string variant)
    {
        var exe = Path.Combine(TesseractToolsDirectory, "tesseract.exe");
        var tessDir = Path.Combine(TesseractToolsDirectory, "tessdata_" + variant);
        var ara = Path.Combine(tessDir, "ara.traineddata");
        var eng = Path.Combine(tessDir, "eng.traineddata");
        if (File.Exists(exe) && File.Exists(ara) && File.Exists(eng))
            return (exe, tessDir, "data/tools/tesseract (worker execution path; tessdata_" + variant + ")",
                FileSize(exe) + FileSize(ara) + FileSize(eng));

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
    /// English recognition (latin_g2.pth) is absent in the current folder, so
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
            var site = Path.Combine(Path.GetDirectoryName(probe.PythonExe) ?? "", "Lib", "site-packages");
            probe.TorchVersion = DistInfoVersion(site, "torch");
            probe.EasyOcrVersion = DistInfoVersion(site, "easyocr");
            var hasTorch = Directory.Exists(Path.Combine(site, "torch"));
            var hasEasy = Directory.Exists(Path.Combine(site, "easyocr"));
            probe.RuntimePresent = hasTorch && hasEasy;
            if (!hasTorch) probe.Missing.Add("torch (CPU build) in " + site);
            if (!hasEasy) probe.Missing.Add("easyocr package in " + site);
        }

        probe.DetectorPresent = File.Exists(Path.Combine(EasyOcrDirectory, "craft_mlt_25k.pth"));
        probe.ArabicPresent = File.Exists(Path.Combine(EasyOcrDirectory, "arabic.pth"));
        probe.EnglishPresent = File.Exists(Path.Combine(EasyOcrDirectory, "latin_g2.pth"));
        if (!probe.DetectorPresent) probe.Missing.Add("detection weights craft_mlt_25k.pth in " + EasyOcrDirectory);
        if (!probe.ArabicPresent) probe.Missing.Add("Arabic recognition weights arabic.pth in " + EasyOcrDirectory);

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

    /// <summary>Builds every model entry. Worker-proven facts are parameters:
    /// ocriaReady (session loaded and verified by the worker), paddleState
    /// (worker paddle_status state string), windowsLanguages (installed packs).</summary>
    public static List<ModelEntry> Build(bool ocriaReady, string paddleState, IReadOnlyList<string> windowsLanguages)
    {
        var entries = new List<ModelEntry>();

        var ocriaManifest = File.Exists(Path.Combine(OcriaDirectory, "manifest.json"));
        entries.Add(new ModelEntry
        {
            Id = "ocria", Name = "OCRia-nano 1.5", Languages = "Arabic, English", EngineIndex = 1,
            State = ocriaReady ? ModelState.Ready
                : ocriaManifest ? ModelState.VerificationRequired
                : Directory.Exists(OcriaDirectory) ? ModelState.PartiallyInstalled
                : ModelState.NotInstalled,
            SizeBytes = DirectorySize(OcriaDirectory),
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
            var viaTools = resolved.Exe is not null && resolved.Exe.StartsWith(TesseractToolsDirectory, StringComparison.OrdinalIgnoreCase);
            entries.Add(new ModelEntry
            {
                Id = id, Name = name, Languages = "Arabic, English (ara+eng)", EngineIndex = index,
                State = resolved.Exe is null ? ModelState.NotInstalled
                    : viaTools ? ModelState.Installed
                    : ModelState.Available,
                SizeBytes = resolved.Bytes,
                PrimaryDir = resolved.TessDir ?? TesseractToolsDirectory,
                Detail = $"Executable: {resolved.Exe ?? "(none)"}\nTessdata: {resolved.TessDir ?? "(none)"} (ara.traineddata + eng.traineddata)\n" +
                         $"Source: {resolved.Source}\n" +
                         "Inference accuracy is measured by the CER ladder (work/bench_engines.py), not assumed from file presence."
            });
        }

        var probe = EasyOcrProbe();
        entries.Add(new ModelEntry
        {
            Id = "easyocr", Name = "EasyOCR Arabic (CPU)", Languages = "Arabic (English weights absent)", EngineIndex = 9,
            State = probe.RuntimePresent && probe.WeightsPresent ? ModelState.VerificationRequired
                : !probe.RuntimePresent && probe.Missing.Count > 0 && probe.PythonExe is not null && probe.WeightsPresent ? ModelState.RuntimeMissing
                : probe.WeightsPresent ? ModelState.RuntimeMissing
                : probe.RuntimePresent ? ModelState.PartiallyInstalled
                : ModelState.NotInstalled,
            SizeBytes = DirectorySize(EasyOcrDirectory),
            PrimaryDir = EasyOcrDirectory,
            Detail = $"Dir: {EasyOcrDirectory}\n{probe.Summary}\n" +
                     "Execution: isolated lazy-loaded Python worker (work/easyocr_worker.py), gpu=False, download_enabled=False. " +
                     "No PyTorch/CUDA/weights are ever downloaded automatically; use Setup / Requirements in Model Manager."
        });

        return entries;
    }
}
