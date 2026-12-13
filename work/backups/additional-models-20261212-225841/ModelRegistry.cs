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
    public static string TesseractToolsDirectory => Path.Combine(DataDirectory, "tools", "tesseract");
    public static string TesseractExe
    {
        get
        {
            var choice = Path.Combine(TesseractToolsDirectory,"runtime.txt");
            var dir = File.Exists(choice) ? File.ReadAllText(choice).Trim() : TesseractToolsDirectory;
            return Path.Combine(dir,"tesseract.exe");
        }
    }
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
        probe.EnglishPresent = FileSize(Path.Combine(EasyOcrDirectory, "english_g2.pth")) == 128720600;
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

    /// <summary>Evaluated 2026-12-12 (sources: publisher model cards / HF repos;
    /// see CHECKPOINT.md matrix). Exact byte sizes/hashes are pinned only
    /// where the publisher exposes them; approximate card sizes are marked ~.</summary>
    public static List<CandidateEntry> Candidates() => new()
    {
        new() { Name = "Squiddle PP-OCRv6 Small recognizer (ONNX)", Languages = "Arabic + Latin (44 langs, 10 scripts)", Weights = "~14 MB rec (3.2M params); reuses existing Paddle det", License = "Apache-2.0", Verdict = "READY TO INTEGRATE NEXT: ONNX + inference.yml + dict.txt published; Kraken test CER 5.4%. Needs dict.txt support + tensor-contract check on download.", State = ModelState.Available },
        new() { Name = "Squiddle PP-OCRv6 Medium recognizer (ONNX)", Languages = "Arabic + Latin (44 langs, 10 scripts)", Weights = "~64 MB rec (15.8M params); reuses existing Paddle det", License = "Apache-2.0", Verdict = "READY TO INTEGRATE NEXT: best published CER 3.9%. Same integration as Small; diplomatic/historical transcription may differ from modern-doc expectations - benchmark on ladder first.", State = ModelState.Available },
        new() { Name = "Squiddle PP-OCRv6 Tiny recognizer (ONNX)", Languages = "Arabic + Latin (44 langs, 10 scripts)", Weights = "~3 MB rec (0.7M params); reuses existing Paddle det", License = "Apache-2.0", Verdict = "READY TO INTEGRATE NEXT (speed profile): Kraken test CER 8.7%. Same integration as Small.", State = ModelState.Available },
        new() { Name = "Kraken PP-OCRv6 native safetensors (small-models-for-glam/kraken-ppocrv6-small)", Languages = "Arabic + Latin", Weights = "13.1 MB small.safetensors", License = "Apache-2.0", Verdict = "SUPERSEDED by the Squiddle ONNX conversions above (same weights, ONNX Runtime path). Native safetensors would need the Kraken/PyTorch runtime - not integrated.", State = ModelState.RuntimeMissing },
        new() { Name = "PaddleOCR v5 English recognizer (en_PP-OCRv5_mobile_rec_onnx)", Languages = "English", Weights = "rec.onnx 7,848,423 B, sha256 b5f833df...abc557f; reuses existing det", License = "Apache-2.0 (PaddlePaddle HF)", Verdict = "READY TO INTEGRATE NEXT: exact size+hash published; same CTC/yml contract as the Arabic profile already running. Needs profile generalization in the Rust worker (en dir + LTR decode).", State = ModelState.Available },
        new() { Name = "PaddleOCR v6 Small det+rec (official ONNX)", Languages = "CJK + 46 Latin (NO Arabic)", Weights = "det ~9.88 MB; rec 21.2 MB sha256 5435fd74...fa24634", License = "Apache-2.0 (PaddlePaddle HF)", Verdict = "DEFERRED: no Arabic in v6 unified release; rec is CTC+NRTR multi-head (export output contract unverified). v6 det may later pair with Squiddle recognizers as a detector upgrade.", State = ModelState.VerificationRequired },
        new() { Name = "Arabic PP-OCRv6 Small rec (medyas, experimental fine-tune)", Languages = "Arabic", Weights = "repo 43.3 MB incl. 30.7 MB .pdparams (Paddle pickle, not ONNX)", License = "UNVERIFIED on model card", Verdict = "EXCLUDED for now: third-party experimental fine-tune, no ready ONNX export, license unverified; Squiddle Arabic v6 recognizers cover this slot in ONNX/Apache-2.0.", State = ModelState.RepairRequired },
        new() { Name = "ocrs (robertknight) + RTen models", Languages = "Latin only (upstream README)", Weights = "det+rec ONNX/RTen (sizes n/a - excluded)", License = "Code Apache-2.0; weights CC-BY-SA-4.0", Verdict = "EXCLUDED: no Arabic, RTen instead of ONNX Runtime, CC-BY-SA weights, new Rust crates (ocrs/rten) absent from the offline D: cache.", State = ModelState.RepairRequired },
        new() { Name = "docTR Mobile ONNX (openmasq/doctr-onnx)", Languages = "Latin script only", Weights = "db_mobilenet_v3_large.onnx + crnn_mobilenet_v3_small.onnx (exact sizes unverified)", License = "Apache-2.0 (Mindee docTR)", Verdict = "DEFERRED: competently packaged (pinned sha256) but Latin-only and a separate DB+CRNN pipeline; redundant with the PaddleOCR v5 English profile on the existing pipeline.", State = ModelState.VerificationRequired },
        new() { Name = "TrOCR Small Printed / Handwritten (microsoft/Xenova)", Languages = "English (SROIE printed; English handwriting)", Weights = "61.4M params (~246 MB FP32; quantized ONNX smaller, exact unverified)", License = "see HF cards (unverified here)", Verdict = "EXCLUDED: autoregressive encoder-decoder (not CTC - incompatible with the line pipeline), English-only checkpoints, redundant with existing English engines.", State = ModelState.RepairRequired },
        new() { Name = "Kraken Arabic historical manuscripts (Archatext Arams-28k)", Languages = "Historical Arabic handwriting", Weights = "~12 MB Kraken .mlmodel (174 classes)", License = "CC-BY-NC-SA-4.0 (NON-COMMERCIAL)", Verdict = "EXCLUDED: non-commercial license prohibits this use; also Kraken-native format (no ONNX conversion published). Historical-manuscript niche only.", State = ModelState.RepairRequired }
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
        return entries;
    }
}
