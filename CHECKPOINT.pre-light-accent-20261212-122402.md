# MOSS OCR Studio — Recovery Checkpoint

Updated: 2026-12-12
Status: IN_PROGRESS — OCR inference works; new native workspace improvements in progress.

## Project and preservation

- Target: `D:\App Window\MOSS OCR Studio`.
- Native architecture remains C# WPF/XAML + Rust LiteParse worker.
- Project sources, caches, locked dependencies, model files, prior checkpoint and prior Release EXE were preserved. No Git operations or dependency updates were performed.
- Checkpoint backups: `CHECKPOINT.pre-resume-<timestamp>.md` and `CHECKPOINT.before-ui-<timestamp>.md`.
- Original installed OCRia-nano 1.5 model remains at `data\models\ocria-nano`; worker status reported 77,552,015 bytes. No model transfer or reinstall occurred.

## Verified behavior

- Standalone WPF x64 Release starts directly. Previously measured `distribution\win-x64\Moss.Native.exe` was 169,332,234 bytes; it was not rebuilt during this session. Worker and PDFium remain adjacent to it.
- Prior direct PDFium fixture check: eight pages; native page text was `Hello page 5 - native PDFium text selection`; RGBA render at 800×1035 contained 5,021 non-white pixels; 90° render at width 600 yielded 600×464.
- Prior native-window test rendered a 15-page PDF and visible thumbnails; navigation changed 1/15 to 2/15; fit-page and rotate changed the displayed page; PDFium text extraction populated the editable text panel. User stopped Computer Use during the earlier session, so these interactions were completed before that interruption.
- Prior UI screenshot showed a clipped toolbar; source was changed to a wrapping action row with text labels and visually rechecked at 1280×680. Light theme and other DPI scales remain unverified.
- PDF pixel conversion validates `width*height*4`, converts RGBA to BGRA via WriteableBitmap and freezes the bitmap. PDFium initializes a white canvas. Worker pipe calls are serialized and stale render generations are discarded.
- **New inference defect fixed:** OCR selected the wrong ONNX Runtime DLL by name from Windows' process search path. `recognize_image` now points LiteParse directly to `<model-dir>\runtime\onnxruntime.dll`, shares inference for WPF and legacy command paths, and returns runtime-load errors without panicking.
- `cargo check --locked --offline --manifest-path src-tauri\Cargo.toml`: PASS with `CARGO_HOME` set to the existing project cache `.cache\cargo`.
- Rust Release build: PASS, `cargo build --release --locked --offline`; build duration 11m41s. The new worker was copied to `distribution\win-x64\moss-ocr-studio.exe` (27,799,552 bytes). WPF UI EXE was preserved unchanged.
- Real OCRia-nano 1.5 inference succeeded through the updated local worker with the existing model. Images were derived from the local GDI+ bilingual fixture. Outputs:
  - English crop (3.0s): `OCR SAMPLE 2026 - English` plus a stray `Sh` fragment.
  - Arabic crop (0.1s): `مرحبا بالعالم - اختبار التعرف`.
  - Mixed image (0.8s): `OCR SAMPLE 2026 - English` and `مرحبا بالعالم - اختبار التعرف`.
  Worker exited 0. These were local calls, but Windows networking was not disabled during this inference run.
- Scanned reportlab PDF worker render: 800×277, 7,788 non-white pixels. The earlier `scanned-ar-en.pdf` fixture was white and is invalid test material; do not cite it as a pass.

## Remaining verification / defects

- Process-scoped outbound network block plus OCR retest remains. Do not change machine-wide network configuration; use a temporary rule scoped to this worker and remove it afterward.
- Region selection initially failed with `Value does not fall within the expected range`. Crop math has now been changed to map image-local DIPs to bitmap pixels and clamp bounds; it must be verified with a candidate WPF build. Smart Snip, clipboard image paste, clipboard text copy, and UI responsiveness remain to be verified.
- Dark and light theme states, popup/highlight contrast, and Windows DPI 100%, 125%, and 150% remain unverified beyond one 1280×680 screenshot. Do not claim theme/DPI completion yet.
- No large-book stress run has been completed.
- English sample returned stray `Sh`; Arabic and mixed outputs matched expected text. This precision issue remains to assess.

## Current artifacts

- UI EXE (preserved): `distribution\win-x64\Moss.Native.exe`, last measured 169,332,234 bytes.
- Updated worker: `distribution\win-x64\moss-ocr-studio.exe`, 27,799,552 bytes.
- PDFium: `distribution\win-x64\pdfium.dll`, 7,568,384 bytes.
- Model: `data\models\ocria-nano`, worker-reported 77,552,015 bytes.

## Next actions

1. Add and verify a temporary outbound firewall block scoped only to the worker executable; run local OCR; always remove the rule.
2. Update checkpoint before any further UI testing.
3. Use automated native UI automation only for the remaining app-only interactions; record actual output and errors.
4. Fix verified defects; build the WPF EXE only if its source changes. Re-run targeted checks and update artifact sizes/checkpoint.




## Current task scope

- Requested: improve window layout, ordered toolbar, image and PDF workflows, extraction modes, result formatting/editing, model status/progress, asynchronous processing, and standalone release validation.
- Before this pass, only basic PDF display/worker OCR existed. A candidate WPF build with an unverified region coordinate adjustment exists under work\publish-candidate; production Release remains preserved.
- Planned files: 
ative-wpf\Moss.Native\MainWindow.xaml, 
ative-wpf\Moss.Native\MainWindow.xaml.cs, theme dictionaries, and if needed src-tauri\src\main.rs for image decoding/page-size rendering. No architecture/dependency changes planned.
- Next action: implement responsive WPF window and document/image workspace, compile a candidate without overwriting production; automate verification and promote only after passing checks.



## Current implementation checkpoint

- Implemented a maximized WPF shell that docks the status bar above the Windows work-area bottom, responsive toolbar/panels with splitters, image/PDF viewer actions, OCR scopes/DPI selector, result modes/actions, and model integrity/loading states.
- Added Rust worker contracts for image decoding, PDF page dimensions, model integrity and warm loading. Cargo image direct reference is pinned to existing cached 0.25.10; no version upgrade requested.
- Next action: validate Cargo resolution/build and .NET/XAML compile; then run candidate UI/inference checks before promoting the Release EXE.


## 2026-12-12 continuation

- dotnet build native-wpf\Moss.Native\Moss.Native.csproj -c Release -r win-x64 --no-restore -p:Platform=x64: PASS (XAML and C# compile).
- cargo check --locked --offline: PASS using the existing project Cargo cache.
- Rust Release worker rebuilt offline from existing cached dependencies: PASS, 28,395,520 bytes. Existing production EXE and model were preserved.
- Next: stage an isolated candidate, verify worker status and OCR against local samples, then run native UI checks. No new OCR results or offline-network test have been claimed yet.


## Candidate worker verification — 2026-12-12

- Built a fresh worker offline into an isolated candidate directory; the existing release app/worker and model files were preserved.
- Worker integrity response: `verified=true`, version `1.5.0`, model bytes `60,279,839`, runtime bytes `17,253,728`; `prepare_model` returned `ready=true`.
- Real local fixture OCR through the candidate worker: Arabic `مرحبا بالعالم - اختبار التعرف`; English `OCR SAMPLE 2026 - English` plus stray `Sh`; mixed English and Arabic both recognized. Worker exited 0.
- The worker was exercised with local files and the network was not disabled. Offline-with-network-disabled is therefore NOT VERIFIED.
- Candidate WPF publish: `work\publish-candidate-20261212\Moss.Native.exe` (169,365,002 bytes), worker (28,395,520 bytes), PDFium (7,568,384 bytes). Production distribution remains unchanged.
- Next: native UI testing of PDF/image open, region selection, clipboard, themes and maximized layout.
