# MDocr v1.0 RC1 — release preparation

Status: source checkpoint prepared. No RC1 binary or installer has been built.

## GitHub release assets

| Asset | Local path | Status |
| --- | --- | --- |
| Base installer | `dist/rc1/MDocr-v1.0-RC1-Setup.exe` | Pending final Safe Mode build, validation, and Inno Setup compilation |
| EasyOCR CPU runtime | `dist/runtimes/MDocr-EasyOCR-Runtime.zip` | Existing separate archive; 266,910,464 bytes; SHA-256 `E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329` |
| Tesseract runtime | `dist/runtimes/MDocr-Tesseract-Runtime.zip` | Existing separate archive; 75,663,404 bytes; SHA-256 `FC2C2C1E275A4C2006B2CEAD863095E23F96B01D2B8D3C6EB6A0AB935F8E1E0C` |
| Runtime catalog | `dist/runtimes/runtime-catalog.json` | Existing size/hash/version metadata; remote URLs intentionally null |
| Source checkpoint | `releases/MDocr-v1.0-RC1/release-manifest.json` | Prepared source and archive hashes |

After uploading the runtime assets, configure `MDOCR_EASYOCR_RUNTIME_URL` and `MDOCR_TESSERACT_RUNTIME_URL` with the actual HTTPS asset URLs. Do not publish placeholder URLs or include either ZIP in the base installer.

The RC1 installer definition is `installer/MDocr-v1.0-RC1.iss`. It requires an explicit `distribution/win-x64-rc1` staging directory with the WPF executable and metadata, Rust worker, EasyOCR worker script, Windows OCR helper, PDFium, and core ONNX Runtime. Its file rule excludes models, optional runtimes, caches, corpus, ZIPs, and debug symbols. The existing `dist/MDocr-v1.0-Setup.exe` and `distribution/win-x64-current` are older outputs and are not RC1 assets.

## Consolidated final verification checklist

1. Clear the `SYSTEM_STABILITY_REPORT.md` executable-testing gate and check the `SAFE_DEVELOPMENT_POLICY.md` RAM, virtual-memory, and disk limits. Run one build or test at a time.
2. Run the limited offline safe build (`BUILD_EXE.bat` / `SAFE_BUILD.ps1`); confirm source hashes, required files, icon/version metadata, worker staging, and no stale `MISSING` entries in its build manifest. Do not overwrite the last known working distribution.
3. Validate the staged WPF app at Safe Mode L1, then copy the approved staged output to `distribution/win-x64-rc1`. Check startup, About, main/tray/taskbar icon, window titles, theme, PDF import/navigation/native text, and OCRia-nano startup and page latency against its prior baseline.
4. Validate DOCX, TXT, Markdown, and RTF exports using edited Arabic, English, and mixed text. Check Unicode text, RTL/LTR, justification and supported formatting; TXT/Markdown preserve text content but do not encode rich formatting. Confirm PDF export remains absent.
5. Install each existing runtime ZIP into an isolated data root via local import. Check exact hash, path-safe extraction, no duplicate root, auto-discovery, executable startup without system Python/Tesseract, Browse, Repair, Cancel, Delete, and preservation of model weights. Distinguish files installed, runtime verified, and OCR ready.
6. Under the Safe Mode inference ladder, verify Arabic and English OCR one engine at a time. Record corpus accuracy, cold/warm latency, peak memory and stability before marking any model OCR Ready.
7. Compile `installer/MDocr-v1.0-RC1.iss` only from the verified RC1 staging directory. Inspect installer contents to ensure core files are present and model weights, optional runtimes, caches, corpus and personal data are absent. Test install, launch, uninstall, and upgrade compatibility on an isolated machine or VM.
8. Hash the finished installer, add its exact bytes and SHA-256 to `release-manifest.json`, upload the three release assets, then configure real HTTPS runtime URLs and verify download integrity. Do not mark RC1 published before these checks pass.
