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

## Python development entry point — 2026-12-12

- Backed up this checkpoint to `CHECKPOINT.pre-python-launcher-<timestamp>.md` before root-file edits.
- Added `MOSS_OCR_Studio.py`, which locates the existing WPF project and runs its Release source via the installed .NET SDK, with actionable startup errors and existing project build caches. It does not open a stale EXE.
- Added `RUN_DEV.bat`, `BUILD_EXE.bat`, and dependency-free `OCR_Engine.py` result normalization/adapter helpers. UI changes belong in `native-wpf\Moss.Native\MainWindow.xaml` and `MainWindow.xaml.cs`; current OCRia/Rust inference belongs in `src-tauri\src`; optional Python secondary adapters belong in `OCR_Engine.py`; text normalization/formatting belongs in that module or the WPF result-formatting handlers. WPF remains the UI source.
- Python syntax compilation: PASS. Helper smoke check: PASS. Native .NET Release build (`--no-restore`, x64): PASS, 0 warnings/errors.
- Secondary OCR engines, Windows.Media.Ocr, Model Manager extensions, and comparison mode are not implemented or claimed by this stage. Python development entry point requires Python and .NET SDK; standalone EXE packaging is handled by `BUILD_EXE.bat` and requires the SDK to build.
- Next: validate the launcher and standalone publish contents before starting engine integrations; audit official upstream model/license/runtime details before any model or dependency changes.

### Python launcher and standalone Release — verified stage 1

- `MOSS_OCR_Studio.py` started the Release WPF app using `dotnet run`; the process stayed alive until intentionally stopped after the smoke window. It builds current source and does not open an old EXE.
- `BUILD_EXE.bat` completed `dotnet publish` successfully using existing local restore/build caches. The staged standalone folder is `distribution\python-build-win-x64` and now contains WPF `Moss.Native.exe` (169,385,482 bytes), existing Rust worker `moss-ocr-studio.exe` (28,395,520 bytes), and PDFium `pdfium.dll` (7,568,384 bytes). Existing release folders were not overwritten.
- Standalone WPF EXE launch: PASS (process remained alive for five seconds). EXE SHA-256: `58B776773387E729A40821F9756823B2968F76123C6FA68F675F569170FAC3F6`.
- Python syntax and helper smoke checks: PASS. .NET Release build: PASS, zero warnings/errors. `CHECKPOINT.md` backup exists at `CHECKPOINT.pre-python-launcher-<session timestamp>.md`.
- Limits discovered for follow-up: `MainWindow.xaml.cs` and `ModelManagerWindow.cs` currently hardcode the model/cache root to `D:\App Window\MOSS OCR Studio\data`; portable model placement on arbitrary D: paths is not yet supported. The development launcher supplies environment paths but current WPF code does not consume them. The existing standalone build packages the UI, worker, and PDFium; it does not embed the model. It continues to use the existing project model directory. Python is required only for the Python entry point; published application runtime is self-contained.
- Remaining requested stages (OCR diagnosis work beyond checkpoint, additional engines, Windows.Media.Ocr/package identity, integrated manager expansion, comparison/Auto mode, engine-specific benchmarks, real scanned corpora/CER/WER, and offline-network testing) remain unimplemented or unverified. No model was downloaded or replaced.

## OCR continuation — 2026-12-12 (partial; do not treat engines as complete)

- Read prior checkpoint and preserved `data\models\ocria-nano` and its files. Created `.pre-ocr-stage-20261212.bak` backups for the main WPF/Rust sources, manager, and checkpoint before edits.
- Fixed storage-root resolution: WPF now passes `MOSS_DATA_DIR` to the worker; both WPF and Python read optional persistent `data\settings.json` field `model_storage_path`, falling back to app-local `data`. Model Manager paths follow the same root. Existing data/model folder was not copied, moved, or downloaded. No UI to change/save the setting yet.
- Adjusted Formatted view to retain blank-line paragraph boundaries and split at sentence-ending punctuation and list markers while joining ordinary wrapped lines. This is a formatting heuristic; no ground-truth or mixed-bidi corpus evaluation has been completed.
- Verification: .NET 8 x64 Release build PASS, zero warnings/errors; Cargo check/build with existing `CARGO_HOME=.cache\cargo`, locked offline dependencies PASS; Python launcher/helper syntax compilation PASS. No OCR quality claims from new UI/Rust build.
- Confirmed local cache contains no PaddleOCR/Tesseract OCR packages; project Cargo cache has no OCR runtime crate. Windows OCR language packs/API and Windows package identity integration are not implemented. No official external engine weights were downloaded. Per-engine metadata, engine selection/Compare/Auto, actual engine sizes/verification, and model manager catalog are not implemented. EasyOCR remains absent.
- Next safe step requires official model/license/manifest checksums and a compatible, pinned inference runtime. Current model path setting is read-only configuration and does not persist a new user-selected folder. OCRia original model remains preserved at the existing location.

## Phase 1 — critical runtime recovery — 2026-12-12 — VERIFIED

- Root cause from code and screenshot: PDF and OCR commands both depend on the Rust worker; Worker() previously searched only AppContext.BaseDirectory\\moss-ocr-studio.exe. The packaging script copied a worker from a fixed older distribution path, making output depend on that stale folder and allowing a UI EXE without its matching worker. The same missing worker surfaced as a misleading PDF-open error and prevented OCR readiness. Model loading additionally depended on an explicit model environment path; the worker's fallback is a machine-specific path.
- Added worker resolution beside the app, through app ancestor directories, and in the project Rust Release output; the process working directory is now explicitly the worker directory. Model storage is resolved independently from the worker executable, validates/reuses existing OCRia files, reads configured MOSS_DATA_DIR or data\\settings.json, then discovers existing ancestor data\\models\\ocria-nano without moving files.
- Reworked BUILD_EXE.bat to build the current locked Rust worker from the local Cargo cache and publish WPF source to the new distribution\\win-x64-repaired folder, then stage that worker and 
ative-wpf\\Moss.Native\\Assets\\pdfium.dll. Old distributions were preserved.
- BUILD_EXE.bat: PASS. .NET x64 self-contained publish: PASS. Rust release build: PASS. Launched standalone WPF from %TEMP%: PASS. Live window showed OCRia 1.5 Installed / Ready and a rendered PDF page with thumbnail while launched from %TEMP% without explicit model environment variables.
- Worker protocol test from %TEMP%: model integrity verified; model warm-up passed; 8-page fixture opened; page dimensions returned; page 1 rendered at 600x776; native PDF text returned Hello page 1 - native PDFium text selection. Arabic, English, and mixed fixture inference all returned expected-language content. English still has existing stray Sh. These were local tests; no network was disabled.
- Python MOSS_OCR_Studio.py launched successfully from %TEMP% (window remained running until manually interrupted). It uses project-root discovery and existing .NET build cache.
- New EXE SHA-256: $hash. Standalone folder has WPF EXE, worker, and PDFium. The model remains at the existing project data path; no models were downloaded, deleted, or relocated.

## Phase 2 — theme and UI review — PARTIAL

- Existing Themes\\Dark.xaml and Light.xaml already centralize palettes and define custom styles/templates for buttons, ComboBoxes and popups/items, text boxes, list/menu items, scrollbars, sliders, tooltips, context menus, tabs, and disabled/hover/focus/pressed states. The new candidate's live window showed dark themed controls and no visible white-on-white controls. This is a runtime spot check, not a full state-by-state audit at all DPI scales. No complete visual test of every popup, dialog, or interaction state was performed.
- Toolbar is native XAML with grouped action rows and vector Path icons. In the live 1120px capture some right-side OCR controls were clipped by the display width. Responsive clipping and all scroll/zoom/wheel/navigation behaviors remain to verify and improve.

## Phases 3–6 — REMAINING

- Model Manager still only fully supports current OCRia installed/available info, verify, install/repair flow and folder opening. Removal and persistent storage UI/migration are not implemented. No other engine catalog exists.
- Windows OCR, PaddleOCR ONNX, Tesseract Fast/Best, EasyOCR, language selection, Auto/Compare, and per-engine benchmarks/metadata are not implemented. Do not claim those completed.
- No CER/WER ground-truth scoring has been run. Only expected-string fixture comparisons and elapsed OCR calls are recorded above.
- Next: complete responsive UI checks/fixes; add safe persistent storage UI and actual OCRia removal; integrate and verify engines one at a time using official artifacts, then run same-input benchmarks and package final release.

### Phase 2 follow-up — 2026-12-12

- Added Ctrl+mouse-wheel zoom while preserving ordinary mouse-wheel routing to the viewer/editor scroll containers. Release publish after edit: PASS.
- A publish attempt while the candidate EXE was still running failed because Windows locked the bundled output; stopped only the test process launched for this validation and reran the script successfully. Existing other release folders remained unchanged.
- Re-launched the rebuilt candidate from %TEMP%; accessibility state showed model integrity verified and OCRia ready. Existing theme dictionary is active in this standalone build. Ctrl-wheel interaction and every hover/pressed/disabled popup state have not been exhaustively driven, so phase 2 remains partial.
- Current candidate SHA-256: $hash. Contents: .

### Rebuild artifact record

- After adding Ctrl+mouse-wheel zoom, standalone build succeeded and launched from %TEMP%; OCRia status was Ready. Ctrl-wheel behavior remains NOT VERIFIED through direct input automation.
- Artifact: distribution\win-x64-repaired\Moss.Native.exe SHA-256 D7E61D01352EEB84BB80D3EC02A66A200864E8B05317B137F3748A3D21695E70; adjacent worker and PDFium were included by BUILD_EXE.bat.


`n## Unicode and extraction defaults — 2026-12-12`n- Explicit UTF-8 configured for worker stdin, stdout, and stderr in WPF. Rust JSON/stdout remains UTF-8; Python subprocess already used text encoding UTF-8 for direct worker verification. Previous raw-worker Arabic recognition matched expected Unicode, while the user screenshot showed mojibake in WPF, locating corruption at the .NET pipe decoding boundary.`n- Opening a PDF selects Entire Document; showing any image selects Current Image. Existing file-open code already clears region selections. User-selected region remains opt-in. Full-document OCR already loops pages with progress and cancellation.`n- Toolbar model text now follows actual Checking, Not Installed, Corrupted, Ready, and Failed states. Direct UI comparison of the new WPF Arabic display/export is still NOT VERIFIED.`n- BUILD_EXE.bat current standalone publish: PASS. EXE SHA-256: 117C17259762CD12E23FA2CBD75CA28525BCA6D1CF7F9166D4BBC794516BC543`n

## Stage A tab theme refinement — 2026-12-12
- Replaced default TabControl/TabItem rendering in both theme dictionaries with explicit selected, hover, keyboard-focused, and disabled templates. Dark selected tab uses the accent background and white text.
- Reduced PDF thumbnail sidebar width from 170 to 140 DIP; existing splitters and independent ScrollViewer/ListBox scrolling remain. Other requested panel reorganization and DPI checks are pending.
- .NET x64 build and BUILD_EXE.bat publish: PASS. Standalone launch from TEMP: 
True
. Visual state and Arabic export are not yet verified.
- Current EXE SHA-256: 
138108CB7352F6B4640EBD31D7160D4ED5AAC49C3608B6ED2C1469955CA8268F
.
- Model Manager expansion and additional OCR engines remain pending.

## Python launcher correction — 2026-12-12
- User requested every application update remain openable through MOSS_OCR_Studio.py and to open the application for visual review.
- Found dotnet run was opening stale bin/Release output with missing worker. Python launcher now publishes current WPF source into work/dev-launch, copies the current Rust Release worker and PDFium there, and launches that exact executable.
- Python syntax check: PASS. Launched from TEMP: PASS. Live WPF window showed the current tabbed UI and OCRia 1.5 Ready; the earlier stale launcher window was closed.
- The development app is left open for user review. Future UI changes should update/verify this Python entry point and open the resulting app.

## Compact active WPF layout — 2026-12-12
- Active source confirmed: native-wpf/Moss.Native/MainWindow.xaml is compiled by Moss.Native.csproj and published by BUILD_EXE.bat. MOSS_OCR_Studio.py publishes the same project.
- Main toolbar uses content-sized StackPanel buttons at 34 DIP with 16 DIP icons. Secondary buttons use 28 DIP; theme Button minimum height changed to 28 DIP.
- Thumbnail sidebar defaults to 125 DIP and collapses to 30 DIP. Results sidebar collapses to 30 DIP. Both retain GridSplitters and can be restored.
- Results editor occupies the star-sized row; tabs, search/direction/font/undo/redo occupy compact upper rows. Format, Copy dropdown, Export dropdown, and PDF Text are grouped below the editor. The native PDF extraction and existing actions remain wired.
- Verification: .NET build and BUILD_EXE.bat publish PASS. Launched new standalone EXE from TEMP, observed OCRia Ready and captured live screenshot of compact layout. Exercised both collapse toggles and restored panels. Python syntax PASS.
- Release EXE modified: 
2026-12-12 14:32:31
. SHA-256: 
A9044BA70CFFD56289A3FDEB27F7E0D6E396D6C9EE68F565A0CFF0F56EB56CDC
.
- DPI 125/150%, clipboard/export, and all hover/pressed themes were not exercised in this pass. Additional OCR engines remain pending.

## Typography and clipping refinement — 2026-12-12
- Backed up MainWindow.xaml, MainWindow.xaml.cs, Dark.xaml, and Light.xaml before edits.
- Active WPF themes now set Button font to 12 DIP, padding 8,4, centered horizontal/vertical content alignment, compact margin 3. ComboBoxItem padding changed to 8,4. Main buttons explicitly use 34 DIP and 12 DIP font; compact glyph buttons use 14 DIP symbols with zero internal padding.
- Results collapse now hides the maximize control and removes border padding while collapsed so the 30 DIP column can release its old width. Thumbnail toggle has zero margin/padding in the 30 DIP column.
- .NET Release build: PASS. BUILD_EXE.bat publish: PASS. Standalone EXE launched from TEMP and live screenshot visually inspected in dark theme. OCRia Ready. Labels/icons visible in the observed window; exact 125/150% DPI and light-theme visual checks remain NOT RUN.
- Release EXE SHA-256: 
6307055CD30601BA28B124A0E242DD747F3FBEABFA23F7BB7E930EB63C8291F4
. Modified at 2026-12-12 14:36:39 local time.
- No OCR pipeline changes. Additional OCR engine integrations remain pending.

## Reference transfer, hybrid pipeline and Windows OCR — 2026-12-12 (VERIFIED STAGE)

Read the whole reference app (`D:\App Window\Ocr Md`, MIT) and the target sources first. The reference was not changed.
New documents: `REFERENCE_APP_AUDIT.md`, `ENGINE_INVENTORY.md`, `FEATURE_PARITY.md`, `BENCHMARK_REPORT.md`.

### Reference finding (measured)
- Default engine is Windows OCR (`winocr` -> Windows.Media.Ocr); `local_native` uses PyMuPDF and `pymupdf4llm`.
- Speed comes from native PDF text only: PyMuPDF `get_text` read 200 pages in 0.085 s. The `pymupdf4llm` path took 71.9 s and the full `NativePDFEngine` 161.9 s on the same 200-page file because it ran RapidOCR page after page.
- No parallelism, caching or GPU use. `Model` folder holds baidu/Unlimited-OCR (MIT) but default modes never load it.
- Reference `app.spec` bundles `pymupdf4llm` and `rapidocr_onnxruntime`; `torch`/`transformers` are excluded.

### Transferred
- New `native-wpf/Moss.Native/TextTools.cs`: garbled-Arabic detection, Arabic word reordering from OCR boxes, paragraph reconstruction, Arabic normalization helper, language detection. Ported from `app/utils/arabic_layout.py` and `post_processor.py`. Normalization is NOT applied to results because it would delete diacritics.
- New `native-wpf/Moss.Native/WindowsOcr.cs` and `Assets/winocr.ps1`: real Microsoft Windows OCR (Arabic ar-SA, English en-US) through PowerShell + WinRT, because .NET 8 here has no Windows SDK projection pack. Batched job file, word boxes, JSON output, language-pack detection.
- Rust worker: new `text_pages` command returns embedded text for every page in one call.
- WPF: engine selector (Auto hybrid, OCRia-nano 1.5, Windows OCR Arabic, Windows OCR English, Native PDF text, Compare engines), hybrid extraction (`Auto` reads native text first and OCRs only blank/garbled pages), per-batch Windows OCR pipeline with one process in flight behind the renderer, progress with pages/s, cancellation, engine identity next to the results heading.
- Structured result mode now shows page sections; Original stays byte-for-byte OCR output; Formatted uses the ported paragraph join.
- Model Manager rewritten: Installed / Available / Engines / Storage, real size, verify, repair, removal with confirmation (stops the worker first), Open Model Folder, offline import, download-cache clear, Windows language-pack detection and settings link, default engine saved to `data/ui-settings.json`, storage path saved to `data/settings.json` (takes effect after restart, no files moved).
- Typography: secondary-button style at 11 DIP in both themes (padding 7,3, min height 26), toolbar 12, tabs/dropdowns 11, section heading 12 semibold, status bar 10, editor default 12 with the 10..24 list, editor font size and default engine persisted. `LineHeight` was removed from the editor TextBox because WPF TextBox has no such property; line spacing follows Segoe UI metrics (~1.3x). Combos use MinWidth instead of fixed Width so labels are not clipped.
- `BUILD_EXE.bat` and `MOSS_OCR_STUDIO.py` now stage `winocr.ps1` beside the application.

### Verified by running it
- `dotnet build ... -c Release -r win-x64 --no-restore -p:Platform=x64`: PASS, 0 warnings/errors. `cargo check --locked --offline`: PASS. `cargo build --release --locked --offline`: PASS.
- `BUILD_EXE.bat` ran and published `distribution\win-x64-repaired` (EXE 169,446,965 bytes, 2026-12-12 15:16, SHA-256 `8E1AD9588E105ACD5B01AA22CD45F8A417855A3A2A358F392A2D58FCEB76498`), worker `moss-ocr-studio.exe` 28,497,920 bytes (SHA-256 `8B02E4206F00C2FB2BD449A10CBC1EDBD773F436F383CFDD6A30FA8568DEF81F`), `pdfium.dll`, `winocr.ps1` (SHA-256 `160E44BE378E2BDE...`).
- Copied that folder to a temporary independent directory: window title `MOSS OCR Studio`, responding, 124 MB working set. Its worker answered `status` (verified, 60,279,839 model bytes), `prepare_model` ready, and `text_pages` returned 200 pages in 0.056 s. The staged `winocr.ps1` reported languages `ar-SA`, `en-US` from that folder.
- `MOSS_OCR_STUDIO.py` published current source to `work\dev-launch` and launched the app (PID 10396, title `MOSS OCR Studio`). It is left open for the user.
- `TextTools` headless test (`work/TextTest`): Arabic line rebuilt to `مرحبا بالعالم - اختبار التعرف` (raw Windows order is reversed), English order kept, paragraph join correct, garbled detection correct, language detection `en`/`ar` correct.
- Windows OCR speed: 5 scanned A4 pages in 2.24 s (2.23 pages/s) with process start; the reference `winocr` measured 2.85 pages/s. Output text matched.
- OCRia-nano → scanned A4 page at 200 DPI: 1.19 s, correct Arabic word order.

### NOT verified / remaining
- The WPF window was not clicked through in this pass: extraction, engine switching, compare mode and the Model Manager buttons are compiled and partly exercised through the worker/helper, but not driven through the UI. Computer interaction was not used.
- Dark and light theme states and 125%/150% DPI were not re-inspected.
- Smart Snip, clipboard paste, region selection: unchanged code, not re-exercised.
- CER/WER, peak memory and CPU/GPU profiling were not measured; no ground-truth corpus was scored.
- PaddleOCR PP-OCRv5, Tesseract Fast/Best and EasyOCR are NOT integrated. The UI lists them as unavailable; no engine is substituted silently.
- DOCX/PDF export not transferred. Windows OCR needs the `winocr.ps1` helper beside the EXE (staged by the build).
- Model removal, offline import and storage-path apply were implemented but not exercised (they change files); no model files were touched.

### Next executable task
Drive the built app through Windows UI Automation: open `work\bench\native-10-ar.pdf`, run `Auto (hybrid)`, check the Arabic text in the editor and the engine label, then repeat with `Windows OCR Arabic`. Then screenshot both themes.
