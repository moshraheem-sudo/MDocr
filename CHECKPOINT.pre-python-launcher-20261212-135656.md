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

### In progress — verified light accent contrast
- Backup: 
ative-wpf\Moss.Native\Themes\Light.xaml.pre-accent-20261212-122402.bak; current file hash recorded in command output.
- Defect observed: light-theme OCR Results heading used a low contrast pale accent. Planned edit: set the light accent brush to a stronger green while keeping its pale selected-state background.
- Next: edit dictionary, compile and stage candidate; native UI rerun is limited by stale Computer Use window handle.


## Final continuation results — 2026-12-12

### Build and artifacts

- WPF .NET 8 x64 Release published as a self-contained, single-file executable. Final distribution folder: `distribution\win-x64-updated`.
- Final executable: `distribution\win-x64-updated\Moss.Native.exe` — 169,365,002 bytes. Its SHA-256 is recorded by the build verification command immediately preceding this checkpoint entry.
- Adjacent worker: `moss-ocr-studio.exe` — 28,395,520 bytes. PDFium: `pdfium.dll` — 7,568,384 bytes. Combined three-file folder size: 205,328,906 bytes.
- The earlier distribution at `distribution\win-x64` was preserved unchanged. No model download or dependency reinstall occurred.
- Final standalone app was launched from the updated distribution path. Its native WPF window showed the local OCR model integrity-verified and Ready; no browser or local development server was involved.

### Verified in the updated application / worker

- Worker integrity check: OCRia-nano version 1.5.0 verified; model package 60,279,839 bytes and runtime 17,253,728 bytes. Warm load returned ready.
- Actual inference: Arabic fixture `مرحبا بالعالم - اختبار التعرف`; English image opened by the final WPF build and OCR returned `OCR SAMPLE 2026 - English` plus `Sh`; mixed fixture returned both English and Arabic. These runs used local files. Network access was not disabled.
- PDF: opened native eight-page PDF, visibly rendered pages and thumbnails, navigated from page 1 to page 2, and PDF native text extraction returned `Hello page 2 - native PDFium text selection`.
- Region OCR: selected the English line in scanned bilingual PDF; the selected rectangle measured 344 × 35 px. OCR returned `OCR SAMPLE 2026 - Englis`, excluding the Arabic line. The final character was missed by OCR.
- Image: final build opened `english-offline.png` and displayed its thumbnail/viewer content; Extract Text returned the English sample. Clipboard Paste Image displayed the available clipboard screenshot and OCRed visible UI text. Copy All set status to “All result text copied”.
- Dark theme was visually inspected in the candidate build. Light theme was visually inspected in the final build after correcting the low-contrast accent. The maximized final window showed the bottom status bar and its toolbar/panes.
- Cargo check and .NET Release build/publish passed offline/no-restore using existing caches.

### Remaining unverified items / defects

- OCR with Windows networking explicitly disabled: NOT VERIFIED. An earlier process-scoped firewall operation was denied access, so no network setting was changed.
- Smart Snip: NOT VERIFIED; Computer Use returned a stale/unusable window handle during that interaction.
- DPI at 125% and 150% and manual splitter resizing: NOT VERIFIED. The current display scale was not changed.
- Model download progress/cancel/retry was not exercised because the valid model was already installed; no duplicate download was started.
- English OCR still emits a stray `Sh`; region OCR omitted the final `h` in `English`. The structured mode is constrained by line-only OCR output and does not infer tables/headings. These are OCR/structure limits, not corrected in this pass.
- The updated artifact resides in a new folder so the previous release remains preserved. No claim is made that all requested behaviors were verified.

- Final WPF executable SHA-256: `F4110B13BBB5CE092940A44B9635D691AA84B0C6F43C24BC58C344D420BA3DE2`.
- Final Light.xaml SHA-256: `36663E9A02C1C419B9B35D0F5C98FB948F6D72B7B4EE265AD8B22B9A2D55AFFE`.

## UI redesign work in progress — 20261212-123521

- Preserve the existing WPF + Rust worker architecture, PDF viewer, OCR engine, and installed model.
- Backups created for the main window XAML/code-behind, both theme dictionaries, App.xaml, and this checkpoint.
- Intended changes: structured 2-row toolbar and SVG-like Path icons, dedicated model manager WPF window, tabbed OCR views and editor controls, centralized dark/light palettes and control templates, Smart Snip visual/result validation, and empty-output status correction.
- No dependencies or model files will be reinstalled or modified. Next action: implement native UI XAML and event handlers, then build isolated candidate.

## WPF continuation — 2026-12-12

- Preserved native WPF + Rust worker architecture, installed OCRia-nano 1.5.0 files, and PDFium. No Git operations, dependency install, or model download.
- Repaired a malformed closing Grid tag in MainWindow.xaml and missing button names/event handlers that prevented the in-progress UI from compiling.
- Added a native Model Manager window with Installed, Available, and Storage tabs. Installed size is read from the actual model folder; Verify Files invokes the existing worker integrity and readiness path. Repair and Install use the existing verified worker installer only on explicit button action. Unsupported update, removal, migration, import, and cache operations are disclosed as unavailable; no model files are changed by those buttons.
- Empty OCR output now reports “OCR found no text” for extraction and immediate image OCR. Smart Snip checks that its bitmap reached the viewer before OCR. Ready model indicator uses the success brush. Light window background now uses #F1F5F9.
- Added search, font size, and maximized editor handlers. Standalone .NET 8 Windows x64 self-contained single-file publish: PASS. No native UI interaction or 125%/150% DPI visual test was completed in this continuation, so those remain unverified. Smart Snip capture and actual OCR through the new final EXE also remain unverified.
- Final release folder: `distribution\win-x64-final-20261212`. EXE SHA-256: `8FE7BF2A10608961CD5753204DC9420FC9011B6000B7757930506598AA94AD7F`. Existing worker and PDFium were copied adjacent to the EXE. Start-Process succeeded; interactive window verification remains pending.
- Remaining work: replace the second-row horizontal scroll with a functional overflow menu, complete unsupported Model Manager operations in the worker, validate theme controls and layout at 100%/125%/150% DPI, test Smart Snip and empty-result status in the live app, and verify result editing state by tab.

### Startup correction and final artifact

- Initial single-file staging omitted native WPF support DLLs and failed at startup. After adding those DLLs, startup exposed an invalid XAML Margin value (`Auto,0,0,0`); it was corrected to `8,0,0,0`, then republished.
- Correct final folder: `distribution\win-x64-final-20261212-r2`. It contains `Moss.Native.exe`, adjacent native WPF support DLLs, the existing Rust worker, and PDFium. EXE SHA-256: `807771FCCA13982DA5C8D7131F59A9B4294EC04FB48C5A469CB7D71B17017F83`.
- Launched final EXE: process 22116 remained running after five seconds and exposed main window title `MOSS OCR Studio`. No interaction-level visual or OCR verification was completed in this pass.
