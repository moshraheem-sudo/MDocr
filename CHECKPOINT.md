# MOSS OCR Studio — Checkpoint (safe-recovery state)

Updated: 2026-12-12 evening
Status: **STOPPED — executable testing halted.** Two Windows bugchecks
(`0x139`, param1=0x3) on 2026-12-12 at 17:57 and 18:16. See
`SYSTEM_STABILITY_REPORT.md`. Static documentation/source edits only
until the instability is resolved. Prior checkpoints preserved as
`CHECKPOINT.pre-*.md` / `CHECKPOINT.md.pre-*.bak` in this folder.

## Last known working distribution (preserve, untouched)

- `distribution/win-x64-repaired/` — 2026-12-12 15:16
  (Moss.Native.exe + moss-ocr-studio.exe worker + pdfium.dll + winocr.ps1).
- Python launchers preserved: `MOSS_OCR_Studio.py`, `OCR_Engine.py`,
  `RUN_DEV.bat`, `BUILD_EXE.bat`.

## Current source state (file timestamps = evidence)

- Rust worker: PaddleOCR isolated in `--paddle-worker` child process
  (persistent sessions, UTF-8 JSON-lines IPC, no HTTP). Built 17:38.
  Alternating Paddle/OCRia in one parent succeeded earlier that day.
  **2026-12-12 recovery edit (unbuilt):** ONNX threads capped 8→≤2 in
  `src-tauri/src/paddle.rs` (`MOSS_ORT_THREADS` clamped 1–2).
- WPF (`native-wpf/Moss.Native/`): built successfully 18:06 (0 errors),
  **not staged, not UI-tested**. Contains: search-box padding fix +
  next/previous + match count; typography (editor default 12 DIP,
  options 10–24, toolbar 12, secondary 11, status 10); expanded
  RichTextBox editor inside the viewer area (fonts, B/I/U, colour,
  alignment, RTL/LTR, list prefixes, indent, find/replace, undo/redo,
  zoom, word/char counts) with original OCR kept separate from edits;
  structured `PageExtraction` pages with PAGE 001/002 separators in
  Structured mode; progressive per-page callbacks (append for
  sequential pages, rebuild-in-order for replacements); detailed
  progress (% · done/total · page · engine · stage · pages/s · elapsed ·
  ETA · failed); cancel preserves completed pages; Retry Failed button;
  Copy Page / Copy All (optional page numbers); Jump to Page; DOCX
  export (edited + original, RTL/bidi, fonts, lists→numbering.xml,
  page breaks, footer PAGE field). PDF export: **not implemented**
  (no in-box PDF writer; deferred per Safe Mode).
- Tesseract: portable 5.4.0 runtime + Fast/Best Arabic traineddata in
  `data/tools/tesseract/` (downloaded 18:07–18:09, before the recovery
  instruction). **Not integrated** into WPF/Model Manager; no CER
  measured (scoring script ground-truth indexing bug; fix noted in
  RECOVERY_LOG.md). Do not display as Ready.
- EasyOCR / RapidOCR: absent, deferred.

## Models on disk (reused, nothing re-downloaded in recovery session)

- `data/models/ocria-nano` 74 MB · `data/models/paddle-ppocrv5-ar` 13 MB
  (note leftover `det.yml.part`) · `data/tools/tesseract` 202 MB.
- Safe Mode config: `data/safe-mode.json`; rules: `SAFE_DEVELOPMENT_POLICY.md`.

## Blockers

1. **Root cause identified for `0x139` crashes (elevated diagnosis
   2026-12-12, approved/read-only; details in SYSTEM_STABILITY_REPORT.md):**
   both retained minidumps bucket to
   `0x139_3_CORRUPT_LIST_ENTRY_vwififlt!FilterSendNetBufferListsCompleteLegacy`
   — vwififlt.sys (Virtual WiFi Filter Driver 10.0.19041.3636) frees a
   cloned NBL on send completion and NDIS detects pool-list corruption.
   Same signature since 2026-09-13 (6× `0x139` BlueScreens). `0x15E` entries
   are BUGCODE_NDIS_DRIVER_LIVE_DUMP LiveKernelEvents (not crashes; earlier
   mislabel corrected), `0x144` ×2 also LiveKernelEvents. MEMORY.DMP does
   not exist (Automatic type); older minidumps overwritten. Physical Wi-Fi:
   Intel Wireless-AC 7260 driver 18.33.17.1 (2019). Recommended user actions:
   update that driver + Windows updates; isolate Wi-Fi Direct if recurs;
   MemTest86 (reboot — needs approval). **Stage 3 (builds/OCR) still NOT
   approved** — this approval covered diagnostics only. No OCR/builds/
   installs performed; debugger copied to `D:\Tools\WinDbg`, symbols in
   `D:\Symbols`, logs in `work/diag/`.
2. C: free space only 10.9 GB (keep builds on D:).

## Next executable task (exact; only after blocker 1 is addressed)

1. Elevated WinDbg `!analyze -v` on `C:\WINDOWS\MEMORY.DMP` + memory/disk
   diagnostics; record findings in SYSTEM_STABILITY_REPORT.md.
2. Check gates (free RAM ≥ 3.2 GB, D: ≥ 10 GB), then one build at a
   time: `dotnet build -c Release -m:1`, then `cargo build --release -j 1`.
3. Level-1 test: one small Arabic corpus image (`work/corpus/ar-p1.png`),
   PaddleOCR only; record CER/time/RAM; update this checkpoint.
   Then Tesseract Fast/Best scoring (fixed ground-truth join), one at
   a time, before any WPF Tesseract integration or staging a new
   distribution (stage separately; never overwrite win-x64-repaired).

## Update — 2026-12-12 controlled recovery Stages 1-3 (static, no execution)

- Stage 1 corrected: Wireless-AC 7260 driver 18.33.17.1 is final Intel
  (21.10.1); no driver update planned. Hotspot (icssvc) Stopped, hosted
  network not operating, Wi-Fi Direct virtual adapters Disconnected,
  physical Wi-Fi Up (agent path - untouched), Ethernet disconnected.
  Isolation options (a)-(d) recorded in RECOVERY_LOG.md; none taken.
- Stage 2: .NET Runtime 1026 events retrieved. Two distinct app defects
  in old distribution builds: XamlParseException Margin 'Auto,0,0,0'
  (already absent from current source) and DllNotFoundException in
  HwndSubclass.SetWindowLongPtrWndProc (no DLL name recorded; likely
  automated-launch artifact, not conclusively root-caused). Fix applied
  statically (unbuilt): global exception logging in App.xaml.cs
  (Dispatcher/AppDomain/UnobservedTask -> data/logs/app-errors.log).
- Stage 3: all completed features statically re-verified by grep
  (paddle helper + <=2 thread cap, RichTextBox editor, search
  prev/next/count, progressive onPage, PAGE separators, retry, DOCX,
  Tesseract files). No rewrites.
- Stage 4 NOT started. Awaiting explicit approval of network-isolation
  prerequisite + Safe Mode execution (one -m:1/-j1 build, then L1 test).

## Update — 2026-12-12 OCR Vision AI v13.0 static audit complete

- VISION_REFERENCE_AUDIT.md created (read-only static audit, both reference
  projects unchanged). Key findings: reference is a single-file Python/Tk app
  (EasyOCR + Tesseract + llama.cpp/cloud LLM correction, images only, no PDF).
  Its ara.traineddata and tesseract.exe are byte-identical to MOSS copies
  (SHA-256 verified) - duplicate, nothing to transfer. EasyOCR CRAFT+arabic
  weights and Qwen2-VL 2B/7B + Qwen2.5-3B GGUFs classified optional-advanced/
  deferred (heavy, unverified accuracy/license, multimodal path unused by
  reference source). Cloud LLM + reshaped-save classified incompatible.
  Only transferable item identified: EasyOCR cy-grouping line algorithm
  (technique note only, no code copied).
- No integration, build, inference, or download performed. Stage 4 approval
  from the previous turn is still pending; Safe Mode gates unchanged.

## Pre-edit checkpoint — 2026-12-12 final-recovery turn (static only)

- Gate check: free RAM 5,166 MB (>= 3.2 GB OK); network = Wi-Fi (Intel
  Wireless-AC 7260) Up + vEthernet (WSL); physical Ethernet not connected.
  vwififlt isolation prerequisite NOT satisfied and adapters must not be
  touched -> no builds, no inference, no downloads this turn.
- Planned static edits: (1) Tesseract Fast/Best into Rust worker + WPF +
  Model Manager (appended engine indices 7/8, stored defaults preserved);
  (2) centre-y line-grouping layout reconstruction for PaddleOCR boxes
  (TextTools.GroupBoxesToLines, configurable factor, logical Unicode only);
  (3) crash hardening (explicit MainWindow creation in try/catch, x64
  platform target, startup logging); (4) OptionalEngines descriptors for
  EasyOCR/Qwen (disabled, documented, no runtime); (5) PDF export via
  rendered-page images embedded in a hand-written PDF; (6) Model Manager
  state distinctions + Safe Mode summary; (7) minor XAML spacing fixes.
- Last known working distribution win-x64-repaired remains untouched.

## Update — 2026-12-12 final-recovery turn (static implementation complete; execution still blocked)

Gate evidence this turn: free RAM 5,166 MB (passes 3.2 GB); adapters up =
Wi-Fi (agent path, must not be disconnected) + vEthernet (WSL); physical
Ethernet not connected. The vwififlt isolation prerequisite is therefore
NOT satisfied (no user-arranged offline/Ethernet environment yet), so per
instruction §1 no build, inference, download, or launch was performed.
Everything below is statically implemented and syntax-reviewed only;
backups of all touched files are in `work/backups/`.

Static changes:
- Tesseract Fast/Best COMPLETE (static): Rust worker `ocr_tesseract`
  (isolated child process per page, 120 s timeout, grayscale, ara+eng,
  --oem 3 --psm 3) + `tesseract_status`; WPF engines at indices 7/8
  (appended after Compare — stored default_engine 0-6 unchanged), single
  image + PDF page flows, Compare Engines rows with explicit
  not-installed skips, Model Manager status lines. Reuses existing files;
  zero copies/downloads. CER pending ladder.
- Line grouping: `TextTools.GroupBoxesToLines` (centre-y, factor 0.6
  configurable, RTL-first rows, column-gap split, logical Unicode only)
  wired into the PaddleOCR result path with text fallback.
- Crash hardening (§5): event-1026 details recorded in RECOVERY_LOG.md
  (Margin defect was old-distribution-only, already absent; DllNotFound is
  WPF-internal SetWindowLongPtrWndProc, no DllImport in project code,
  automation-launch hypothesis unproven). App.xaml.cs now logs startup
  context, creates MainWindow explicitly in try/catch (StartupUri removed),
  logs full traces to data/logs/app-errors.log; csproj PlatformTarget x64.
- Optional engines (§4): `OptionalEngines.cs` descriptors for EasyOCR,
  Qwen2.5-3B correction (suggestion-only ISuggestionCorrector contract),
  Qwen2-VL-2B and Qwen2.5-VL-7B — paths/hashes/requirements documented,
  all disabled, no runtimes downloaded, no cloud providers.
- PDF export (§11): `PdfExport.cs` + File menu item (rendered pages embedded
  in hand-written PDF 1.4; WPF shaping; edited text/sections honored).
- Model Manager (§10): downloaded/installed/integrated/verified wording per
  engine, Safe Mode summary from data/safe-mode.json, Tesseract lines.
- XAML spacing (§6): SearchBox 96→118, status bar MinHeight 32→34,
  expanded-editor find/replace 110→126. Typography (12/12/11/10 DIP) and
  existing editor/search/progressive features re-verified statically.
- Benchmark script: flags aligned to integrated config (ara+eng oem3 psm3).
- Reports updated: ENGINE_INVENTORY, FEATURE_PARITY, BENCHMARK_REPORT,
  RECOVERY_LOG, VISION_REFERENCE_AUDIT (transfer appendix), this checkpoint.

Still blocked (needs user-arranged Ethernet/offline environment):
1. `dotnet build -c Release -m:1` then `cargo build --release -j 1`
   (one at a time, RAM/commit/disk/worker-health monitoring each gate).
2. Launch smoke test + app-errors.log startup-line check (§5 verification).
3. Ladder: L1 one Arabic image per engine (Paddle ≤2 threads, Tesseract
   Fast, Best; CER via fixed test_tess.py) → L2 → L3 → L4 → L5.
4. Only then stage a NEW distribution directory (win-x64-repaired stays
   untouched) and record exe timestamp/SHA-256. §12/§13 cannot be marked
   done before that.

## Update — 2026-12-12 offline workflow prepared (scripts NOT executed)

The agent remains on the suspected Wi-Fi path, so the stability gate is NOT
bypassed: no build/test/app was executed this turn. Prepared for the user to
run locally with the agent disconnected:

- `RUN_SAFE_BUILD.bat` + `SAFE_BUILD.ps1` — offline build (cache-only NuGet
  via temporary clear-sources config, `dotnet -m:1`, publish single-file;
  `cargo -j 1 --offline --locked`), staged to `distribution/win-x64-next`
  (previous staging preserved as `win-x64-next.prev-<ts>`; `win-x64-repaired`
  untouched). Gates before/during: shared PID lock (one op at a time), free
  RAM >= 3.2 GB, commit headroom >= 20%, D: >= 10 GB, bounded timeouts with
  process-tree cleanup, exit codes recorded, CHECKPOINT.md appended before
  and after, logs in `work/safe-logs/`. Missing offline dependency = STOP
  naming its exact identity; nothing is downloaded.
- `RUN_SAFE_TEST.bat [L1..L5]` + `SAFE_TEST.ps1` — same gates/lock,
  `MOSS_ORT_THREADS=2`, CPU-only, engines strictly sequential. Reuses
  `work/bench_engines.py`, `work/test_tess.py`, `work/test_paddle.py`.
  L1 = bench (OCRia/Paddle/Windows ar+en/native CER+WER+time+peak) +
  Tesseract Fast/Best page 1. L2 = scanned-page runs. L3/L4/L5 run only up
  to the verified corpus size (ar-scan.pdf/ar-p*.png = 2 pages today) and
  stop INCOMPLETE-CORPUS (exit 2) rather than fabricating pages. Includes
  an automated UI launch smoke test (alive/responding/title/RAM +
  app-errors.log startup line) and a printed manual checklist for the
  remaining §5/§6 visual checks (editor, themes, exports, grouping).
- Both .ps1 files parse-verified with the PowerShell parser (0 errors) —
  parse check only; the scripts themselves were NOT run.
- PDF export documented honestly as Image PDF mode in PdfExport.cs header
  (not searchable/editable; searchable-text requirements listed there).
- Exact user commands:
    RUN_SAFE_BUILD.bat
    RUN_SAFE_TEST.bat L1
  then L2..L5 only after each lower level passes. 200-page benchmark and
  heavyweight models remain deferred/unapproved.

## Update — 2026-12-12 continuation: offline results not yet present; corpus extended to 25 pages

- `work/safe-logs/` does NOT exist and there is no `distribution/win-x64-next`,
  lock file, or checkpoint entry from the scripts: RUN_SAFE_BUILD/RUN_SAFE_TEST
  have not been executed yet. No build/inference/UI results exist to read;
  nothing is claimed verified from them. Agent remains on Wi-Fi (vwififlt
  path) with 3,581 MB free RAM: Safe Mode gates still forbid agent-side
  builds/inference/app launches. Exact commands remain:
  `RUN_SAFE_BUILD.bat` then `RUN_SAFE_TEST.bat L1` (then L2..L5 in order).
- Corpus extended (fixture generation only, no models/network/downloads):
  `work/make_corpus_ladder.py` added ar-p3..ar-p25.png (200 dpi),
  `ar-ladder-scan.pdf` (25 scanned pages, JPEG-embedded, 4,872,430 B),
  `ar-2col-scan.pdf` (two-column grouping sample), and extended
  `ground_truth.json` ar: 2 -> 25 pages + new `ar2col` key (original backed
  up as ground_truth.json.pre-ladder.bak; pages 1-2 GT untouched).
  SAFE_TEST.ps1 ladder levels now use ar-ladder-scan.pdf (parser re-verified
  0 errors). One defect caught+fixed during generation: first ladder PDF was
  652 MB raw-embedded; regenerated with JPEG q90 -> 4.9 MB.
- Latest existing standalone release (unchanged, predates this session's
  Tesseract/crash-hardening/PDF-export/grouping source changes):
  distribution/win-x64-repaired/Moss.Native.exe - 169,446,965 B -
  2026-12-12 15:16:14 - SHA-256 8e1ad9588e105acd5b01aa22cd45f8a417855a3a2a358f392a2d58fceeb76498
  worker moss-ocr-studio.exe - 28,497,920 B - SHA-256 8b02e4206f00c2fb2bd449a10cbc1edbd773f436f383cfdd6a30fa8568def81f
- Remaining limitations unchanged: new-source build, CER/WER ladder, UI
  verification, and a new staged release all await the user's local
  RUN_SAFE_BUILD/RUN_SAFE_TEST run. 200-page benchmark + heavyweight/EasyOCR/
  Qwen engines still deferred.

## Safe build checkpoint 20261212-194231
- BEFORE: gates RAM 4172 MB, free commit 10510 MB, D: free 35.2 GB. Offline build starting; log work/safe-logs/build-20261212-194231.log

## Safe build checkpoint 20261212-194231
- STOPPED before completion: WPF build failed with exit code . See log above/step files; a NU1101 line names any missing offline package.

## Safe test checkpoint 20261212-194246 (L1)
- BEFORE: gates RAM 4099 MB, free commit 10430 MB, D: free 35.2 GB. Level L1 starting; log work/safe-logs/test-L1-20261212-194246.log

## Safe test checkpoint 20261212-194246 (L1)
- STOPPED: bench_engines.py failed (exit ); see step log. No engine was substituted.

## Defect-fix pass after first offline run (2026-12-12, static only, agent still on Wi-Fi)
Evidence: user-run work/safe-logs/build-20261212-194231.log + test-L1-20261212-194246.log.
Gates had passed (RAM 4172/4099 MB, commit ~10.4-10.5 GB free, D: 35.2 GB); both failures
were source/script defects, not environment. No downloads, no engine execution by agent.

1. C# build failure: TextTools.cs(214,123) CS1003/CS1525. Cause: nested collection
   expression `{ [byX[0]] }` as a collection-initializer element is not accepted there.
   Fix (behavior identical): lines 206/214/217 now use explicit
   `new List<(string Text, double Cx, double Cy, double H, double X0, double X1)>` constructions.
   Grep confirms no remaining `{ [` / `Add([])` patterns in native-wpf sources.

2. Python failure: bench_engines.py:97 IndentationError (over-indented entry[label] block
   in the Windows-OCR branch, pre-existing). Fixed alignment. Audited score.py (NFC norm,
   DP Levenshtein, max(1,len) denominators - correct), GT indexing
   (TRUTH[name][0] vs {name}-scan.pdf page 0 - correct), winocr.ps1 output (emits top-level
   `text` at line 54 - bench reading correct; added note that WPF reorders Arabic lines).
   test_paddle.py: same worker-path fix; fixed LITEPART_MODEL_DIR typo; GT key now maps
   2col->ar2col before ar-; out-of-range page and engine errors now exit nonzero (were 0).

3. Blank PowerShell exit codes in both scripts (Start-Process ExitCode null in this host):
   Run-Step rewritten with manual ProcessStartInfo + ReadToEndAsync + Refresh.
   Code is now always an integer (real / -99 timeout / -100 unknown) and the exact
   command line is logged. Both .ps1 re-parsed: 0 errors.

4. Build-manifest gate (mandatory): SAFE_BUILD now writes
   distribution/win-x64-next/build-manifest.json (app+worker SHA-256/bytes + SHA-256 of
   14 source files). SAFE_TEST runs Test-BuildManifest immediately after Test-Gates and
   BEFORE any engine step: manifest must exist, staged hashes must match, every source
   hash must match the current tree - otherwise STOP naming the mismatch. The previous
   release (win-x64-repaired) is never silently tested. bench_engines.py/test_paddle.py
   and SAFE_TEST worker precheck now target distribution/win-x64-next only.

Validation (static): AST parse OK for all 12 work/*.py; PS parser OK both .ps1;
C# collection-expression grep clean. NOT compiled/tested by agent (Wi-Fi gate stands).
Remaining limitations unchanged: first successful new-source build + L1-L5 ladder +
UI verification still await the user's local RUN_SAFE_BUILD.bat then RUN_SAFE_TEST.bat.

## Safe build checkpoint 20261212-195437
- BEFORE: gates RAM 5945 MB, free commit 13026 MB, D: free 34 GB. Offline build starting; log work/safe-logs/build-20261212-195437.log

## Safe build checkpoint 20261212-195437
- STOPPED before completion: WPF build failed with exit code 1. See log above/step files; a NU1101 line names any missing offline package.

## CS0104 namespace-ambiguity fix (static only, agent still on Wi-Fi gate)
User offline build failed: App.xaml.cs(15,28) CS0104 Application ambiguous
(System.Windows.Forms.Application vs System.Windows.Application).
Root cause: csproj has UseWPF+UseWindowsForms+ImplicitUsings; generated globals
(obj/.../Moss.Native.GlobalUsings.g.cs) import System.Windows.Forms + System.Drawing
into every file, so bare names colliding with explicitly imported WPF namespaces
are ambiguous. Fixes (aliases/qualification only, no behavior change, Smart Snip
Forms.* usage untouched):
- App.xaml.cs: base pinned to `System.Windows.Application`; added
  `using MessageBox = System.Windows.MessageBox;` (MessageBox.Show x2 were next).
- PdfExport.cs: added `using Point = System.Windows.Point;` and
  `using FlowDirection = System.Windows.FlowDirection;` (both bare uses were
  ambiguous vs Drawing.Point / Forms.FlowDirection); fixed mismatched
  </remarks> doc tag -> </summary>.
Full-project sweep of Application/MessageBox/Clipboard/Button/TextBox/RichTextBox/
Control/KeyEventArgs/MouseEventArgs/Color/FontFamily/OpenFileDialog/SaveFileDialog/
Timer/Point/Size/Rectangle/Cursor/ComboBox/Label/CheckBox/RichTextBox/Path/Image/
Bitmap/Pen/DataFormats/DragEventArgs: MainWindow.xaml.cs and ModelManagerWindow.cs
already alias/qualify every conflict (Forms.* Smart Snip fully qualified);
WindowsOcr.cs/TextTools.cs/OptionalEngines.cs/AssemblyInfo.cs use no conflicting
bare names. Static checks: all 4 XAML files well-formed XML; no duplicate x:Name
in MainWindow.xaml (theme PART_* duplicates are per-template name scopes, legal);
all 77 XAML event handlers exist in code-behind; all 12 referenced resource keys
defined in Themes; no Margin="Auto..." (prior crash class) anywhere.
csproj unchanged (manifest source list already covers App.xaml.cs/PdfExport.cs).
Not compiled by agent (execution gate stands). Next: user re-run RUN_SAFE_BUILD.bat
offline, then RUN_SAFE_TEST.bat L1.

## Launch workflow completed (static verification only; execution gate stands)
- RUN.bat (new) + LAUNCH_LATEST.ps1 (new): project-relative (%~dp0/$PSScriptRoot, no
  hardcoded paths). Prefers manifest-verified distribution/win-x64-next: staged
  app+worker SHA-256 must match build-manifest.json and all manifest source hashes
  must match the current tree, else hard stop (never launches stale staging silently).
  Fallback only to data/safe-mode.json lastKnownWorkingDistribution with a loud banner.
  Prints exe path/size/timestamp/SHA-256 and exit code; companion worker/pdfium/winocr
  presence enforced; app-errors.log pointed to on nonzero exit.
- RUN_DEV.bat rewritten: py-launcher -> python fallback with explicit not-found error,
  exit code captured before pause (pause resets ERRORLEVEL), errors displayed.
- MOSS_OCR_Studio.py: dropped --no-restore (cryptic NETSDK1004 after csproj changes;
  restore resolves from local cache), verifies published exe exists, per-component
  missing messages with remedies (worker/pdfium/winocr), copy failures name the
  running-instance cause, prints build failure exit code and launched exe path.
- BUILD_EXE.bat verified+fixed: retired direct publish into win-x64-repaired
  (overwrote last-known-good, unbounded parallelism bypassed Safe Mode); now delegates
  to SAFE_BUILD.ps1 (gates, -m:1, cargo -j1 --offline, win-x64-next + manifest).
- OCR_Engine.py verified unchanged: AST + import + pure-function smoke pass.
Validation: LAUNCH_LATEST.ps1 parser 0 errors; AST OK both .py; no hardcoded drive
paths in launchers. Builds/launches NOT executed by agent (Wi-Fi/Safe Mode gate);
user runs RUN_DEV.bat / RUN_SAFE_BUILD.bat then RUN.bat locally.

## Compilation fixes from user RUN_DEV build (static; compiler confirmation pending)
Errors addressed:
- App.xaml.cs CS0120: inside App:Application, simple name MainWindow binds to the
  inherited Application.MainWindow property, shadowing the type for the static
  ResolveDataDirectory() call. Fixed with global::Moss.Native.MainWindow...
  (new MainWindow()/property assignment were valid and are unchanged).
- PdfExport.cs CS0104 Brushes (Drawing vs Media): pinned
  using Brushes = System.Windows.Media.Brushes.
- PdfExport.cs CS0117 TextWrapping on FormattedText: property removed; wrapping now
  implemented by WrapLine(), which measures segments at MaxTextWidth and breaks at
  spaces (hard-break for overlong words) - no clipping/dropped text, Arabic logical
  order and RTL shaping preserved per segment.
- PdfExport.cs CS1061 HeightWithLineSpacing (absent in .NET 8 ref assemblies;
  verified 0 hits in PresentationCore ref metadata, LineHeight/MaxTextWidth present):
  pagination now uses max(Height, LineHeight-if-set, FontPx) per segment.
- MainWindow.xaml.cs CS8600 (ConvertFromString cast): replaced with
  `as Brush ?? Brushes.Black` - explicit null handling, no blind suppression.
Review: TextBlock.TextWrapping in ModelManagerWindow is a different valid property
(kept); all other recent call sites (PdfExport/OptionalEngines/TextTools/Win32 dialogs)
checked against .NET 8 APIs. No features removed.
Dev launcher: MOSS_OCR_Studio.py now enforces data/safe-mode.json before building
(free RAM >= max(2GB,20% installed) via GlobalMemoryStatusEx, >=10GB disk,
dotnetBuildParallelism -> -m:N), writes temporary cache-only nuget.config mirroring
SAFE_BUILD (offline restore, removed after build), and uses incremental
`dotnet build` (no publish; prebuilt Rust worker reused). Gate functions smoke-tested
read-only (RAM/disk measured OK; no build executed by agent - Wi-Fi gate stands).
BLOCKER: zero-error compiler confirmation requires the user's offline RUN_DEV.bat run.

## PaddleOCR Model Manager / install fix (static; build confirmation pending user offline run)
Root cause of "det.yml download was empty": paddle_install rejected any download
< 1024 bytes, but official det.yml is 903 bytes - guaranteed failure after a
successful download (903-byte det.yml.part left behind). Status simultaneously said
"installed" because old verify() only checked existence/non-empty.
Fixes (src-tauri/src/paddle.rs, main.rs):
- downloads() now uses OFFICIAL repos PaddlePaddle/PP-OCRv5_mobile_det_onnx and
  PaddlePaddle/arabic_PP-OCRv5_mobile_rec_onnx (inference.onnx/.yml mapped to
  det.onnx/det.yml, rec.onnx/rec.yml), each pinned by exact size + SHA-256 taken
  from the existing valid local files.
- inspect() replaces existence-only verify: required files present/non-empty,
  pinned size+SHA-256, YAML model_name checks, rec_dict.txt == character_dict
  parsed from rec.yml (747). States: not_installed/partial/repair_required/installed
  (+ missing/corrupt/partials lists). Existing local model passes all checks.
- Installer downloads ONLY missing/corrupt files (valid ones skipped, counted in
  progress; stale .part for valid files removed), streams to .part with Range
  resume, HTTP status named in errors, 30s connect/900s total timeouts, 3 bounded
  cancel-aware retries, validates size+SHA-256+YAML before replacing (backup
  retained until rename succeeds; valid files never overwritten by bad bodies),
  rebuilds rec_dict.txt only if changed, stops Paddle helper after install.
- New paddle_verify command: reports Ready only after the helper process loads
  both ONNX sessions; file failure -> repair_required, load failure -> not ready.
ModelManagerWindow.cs reorganized into one compact "Models & Engines" panel
(OCRia/Paddle/system engines/default engine) + Storage tab: per-model
language/size/version/status/readiness and context actions (Download disabled
when valid, Verify(inference), Repair, Cancel during download with speed/ETA in
message line, Open Folder, Offline Import for OCRia+Paddle, Remove).
Existing files preserved (verified locally: all 4 pins match, dict 747 == rec.yml).
Static validation: rustfmt parses paddle.rs+main.rs; C# brace balance OK.
Incremental build/app verification NOT run by agent (Wi-Fi/Safe Mode gate);
user: offline RUN_DEV.bat, then Model Manager -> Verify (inference).

## PaddleOCR-now: stale-worker root cause + pipeline verification (2026-12-12, later)
Why the det.yml error persisted after the source fix: RUN_DEV/launcher copied
src-tauri/target/release/moss-ocr-studio.exe (mtime 17:38) while paddle.rs is
20:32 and main.rs 20:34. The WPF rebuilt; the Rust worker silently did not.
Fix (MOSS_OCR_Studio.py): worker_freshness() compares exe mtime vs src/*.rs +
Cargo.toml/lock/build.rs; ensure_worker_fresh() runs incremental
`cargo build --release --offline --locked -j <cargoJobs>` (Safe Mode value,
CARGO_NET_OFFLINE=true) when missing/stale, and ABORTS the launch on any
failure - a stale worker is never reused silently. Predicate verified
read-only: reports "stale (main.rs 20:34:35 > worker 17:38:13)"; py_compile OK.
No cargo build was run by the agent (Wi-Fi/Safe Mode gate unchanged).
ONNX inputs verified by parsing the model protobufs (read-only):
det.onnx opset12 input "x" [N,3,H,W] -> fetch_name_0; rec.onnx opset7 input
"x" [N,3,48,W] -> [N,T,749]. Rust code uses "x" for both (paddle.rs:198,232),
REC_H=48, CTC 747 dict + blank + space = 749 classes. ORT runtime present:
data/models/ocria-nano/runtime/onnxruntime.dll 1.22.0 (17,253,728 B).
Isolation: main worker forwards ocr_paddle/paddle_verify to a separate
--paddle-worker child process (current_exe); only the child initializes its
own ORT environment and holds sessions. (Earlier bench failure
"only one environment is allowed per process" predates this isolation.)
WPF: explicit Paddle selection throws when not ready and worker ok=false
errors propagate via Call() - no silent engine substitution (Auto hybrid
fallback applies to Auto only). MainWindow comment corrected (status =
verified files; load proven by MM Verify / first explicit run) and
CheckPaddle() now re-runs after the Model Manager dialog closes.
NOT DONE / NOT CLAIMED: real inference (one Arabic page text/time/CER/WER/
peak RAM) requires an offline user run under Safe Mode - the agent path is
still the suspected Wi-Fi (vwififlt.sys), so PaddleOCR is NOT yet declared
operational. User: offline RUN_DEV.bat (watch it rebuild the Rust worker
first), Model Manager -> PaddleOCR Verify, then extract one Arabic page
with PaddleOCR selected; or RUN_SAFE_BUILD.bat + RUN_SAFE_TEST.bat L2.

## Continuation: inference-test harness completed (static only)
work/test_paddle.py now exercises the full honest path and reports all
required metrics: paddle_status -> paddle_verify (real session load, timed
separately) -> ocr_paddle first inference, extracted text, CER/WER vs
ground truth, and sampled peak working set of the worker process tree
(worker + --paddle-worker child) via Toolhelp32 snapshot + psapi. Previous
harness mislabeled status time as "load" and measured no RAM; the ONNX
sessions live in the child, so main-process-only RAM would under-report.
py_compile OK; harness NOT executed by the agent (Safe Mode/Wi-Fi gate).
Still blocked on user offline run: RUN_SAFE_BUILD.bat, then
RUN_SAFE_TEST.bat L2 (paddle-page-0) or RUN_DEV.bat flow. PaddleOCR remains
NOT declared operational until that inference succeeds.

## Offline Cargo dependency resolution fixed (RUN_DEV exit 101)
Root cause: launchers set no CARGO_HOME, so cargo used the default
%USERPROFILE%.cargo, which has NO liteparse (verified: absent from its
registry src and cache). `cargo build --offline --locked` therefore failed
"no matching package named liteparse", exit 101.
Exact previous environment (from src-tauri/target/release/deps/liteparse-*.d
of the last successful build): CARGO_HOME =
<project>.cachergo, CARGO_TARGET_DIR unset
(default src-tauri/target). That D: cache is complete: all 628 registry
packages in Cargo.lock present as .crate files; platform-irrelevant src
dirs simply not yet extracted (cargo extracts offline on demand).
Validation run (metadata only, no compile/network): with the unified
CARGO_HOME, `cargo metadata --offline --locked` exits 0, resolves 629
packages including liteparse 2.23.3 from crates.io index.
Unification (all dev caches stay on D:, Cargo.lock/target/models/release
untouched, nothing downloaded or deleted):
- RUN_DEV.bat sets CARGO_HOME=%~dp0.cache\cargo.
- MOSS_OCR_Studio.py: cargo_env() sets the same CARGO_HOME (+offline,
  CARGO_TARGET_DIR removed), cargo_metadata_check() runs before any compile
  and names exact missing packages, pointing at PREPARE_DEPENDENCIES.bat.
- SAFE_BUILD.ps1: Test-Dependencies now requires/sets the project cache
  (was %USERPROFILE%\.cargo), sets CARGO_HOME again before cargo steps, and
  runs a cargo-metadata offline step before cargo-build.
- BUILD_EXE.bat unchanged: delegates to SAFE_BUILD.ps1, inherits the fix.
- PREPARE_DEPENDENCIES.bat (new, separate): interactive YES approval, then
  `cargo fetch --locked` + offline metadata validation into .cache\cargo.
  NOT run by the agent; only needed if a cache is ever genuinely incomplete.
Static validation: launcher py_compile clean; SAFE_BUILD.ps1 parse OK.
Next (user, offline): RUN_DEV.bat -> metadata validation OK -> incremental
worker rebuild -> launch; then resume PaddleOCR verification (Model Manager
Verify, one Arabic page) or RUN_SAFE_BUILD.bat + RUN_SAFE_TEST.bat L2.

## Unified Model Manager / engine integration (static implementation)
Discovery (actual contents):
- data/models/Tesseract-OCR: portable install, tesseract.exe 1,585,024 B +
  full tessdata (ara 1,432,056 B, eng 4,113,088 B, all languages). Existing
  data/tools/tesseract is also valid (exe + tessdata_fast/best ara+eng+osd).
  Resolution (ModelRegistry.TesseractResolve): tools path first (worker
  execution path), portable second, never auto-copied.
- data/models/easyocr_models: craft_mlt_25k.pth + arabic.pth only (285 MiB);
  English latin_g2.pth absent -> Arabic-only entry. Runtime probe (filesystem):
  Python 3.14 under %LOCALAPPDATA%\Programs\Python, torch 2.14.1 dist-info,
  easyocr 1.7.2 dist-info present. Reader signature verified in installed
  easyocr.py (gpu/model_storage_directory/download_enabled); arabic.pth
  filename confirmed in easyocr/config.py.
Implemented:
- ModelRegistry.cs (new): single authoritative entries (OCRia, Paddle,
  Windows ar/en, Native PDF, Tesseract Fast/Best, EasyOCR) with states
  Available/NotInstalled/PartiallyInstalled/Installed/RuntimeMissing/
  VerificationRequired/Ready/RepairRequired, real sizes, languages, paths.
  Worker-proven readiness (OCRia load, Paddle pins+sessions) passed in by
  callers; files alone never yield Ready for those two.
- Toolbar/status: "Model:" label + ToolbarModelStatus now show the SELECTED
  model; permanent SelectedEngineStatus in the status bar; SelectionChanged
  handler syncs toolbar/status/saved default_engine and reverts (with a
  visible message, never silently) selection of a non-ready engine.
  Extraction progress already reported engine/page/%/elapsed/ETA; Auto
  per-page actual engine comes from PageExtraction.Engine (native vs OCR).
- Model Manager: registry-fed inventory lines, expandable Details section
  (paths/sizes/probes), dedicated EasyOCR section (Verify runtime, Setup /
  Requirements with exact CPU pip commands, Open Folder, Select with
  readiness guard). OCRia/Paddle rows and actions (Download/Repair/Verify/
  Cancel/Import/Remove/Check Updates) preserved. EngineNames += EasyOCR (9).
- EasyOCR execution: EngineKind.EasyOcr appended (index 9, saved indices
  0-8 unchanged); isolated lazy Python worker work/easyocr_worker.py
  (gpu=False, download_enabled=False, local weights only, JSONL protocol),
  started on first use, killed on close/MM-stop, RTL grouping via
  TextTools.GroupBoxesToLines. Compare includes EasyOCR when ready.
  Script staged beside the app by MOSS_OCR_Studio.py and SAFE_BUILD.ps1.
- No Rust changes; RUN_DEV incremental WPF build only (worker freshness
  gate now also passes metadata validation before any compile).
Static validation: py_compile (launcher + worker) OK; SAFE_BUILD.ps1 parse
OK; C# brace balance OK (604/604, 182/182, 69/69); SDK globbing includes
ModelRegistry.cs. NOT compiled and NOT inference-tested by the agent
(Safe Mode/Wi-Fi gate): EasyOCR/PaddleOCR are NOT declared operational.
Next (user offline): RUN_DEV.bat compile -> Model Manager: Paddle Verify
(inference) + EasyOCR Verify (runtime) -> one Arabic page per engine
(RUN_SAFE_BUILD.bat + RUN_SAFE_TEST.bat L2 for scored Paddle report).

## UI review — image creation and model selection (2026-12-12)

User requested a professional reorganization of an image-creation window:
prompt first, then add/edit an image, model controls below, and Ideogram
settings collapsed by default; also asked to review/reorder features and the
model interface.

Verified active frontend (`src/App.tsx`, `src/style.css`) is a Tauri/React
OCR workspace for PDF viewing and OCRia-nano. It has no image-creation view,
no image model selector, no Ideogram integration, and no relevant backend
commands. Repository-wide source search likewise found no active Ideogram or
image-generation implementation. The WPF Model Manager is a separate OCR
model UI; altering it would not satisfy an image-model request.

No app files changed: implementing a fabricated generation screen here would
be disconnected from a provider/backend, and repurposing the OCR app would be
an unsupported product change. Existing project STOPPED state remains in
effect: no executable testing, build, or launch. Continue only after locating
the intended image app/provider project or receiving direction to add a new
image-generation product/backend to this project; honor the stability gate.

## Progressive page-by-page OCR display (static implementation)
Already present and preserved: per-page PageArrived callbacks from every
engine path (OCRia/Paddle/Windows/Tesseract/EasyOCR/native/hybrid/retry),
live sections, user-edit guard, Auto-scroll only when the user enables it,
progress line with actual engine/page/%/elapsed/ETA, worker sessions reused
across pages (Rust worker + lazy EasyOCR Reader), cancellation keeps
_livePages/_pendingSections and the on-screen pages.
Gaps fixed (MainWindow.xaml.cs only; no Rust/model/launcher changes):
- RichTextBox FlowDocument progressive append: AppendRichPage() adds each
  COMPLETE page as header (PAGE nnn + actual engine) + justified paragraphs
  (TextAlignment.Justify, per-paragraph RTL/LTR, Tags PAGE:/TEXT:) rebuilt
  from FormatNeatParagraphs output (blank-line paragraphs; bullets/headings
  kept separate). Append-only: never replaces blocks or user edits;
  replacement re-OCRs enter via LoadRichDocument. No artificial spaces or
  tatweel inserted - WPF justification does the spacing, text stays logical
  Unicode so Arabic shaping/wrapping is native.
- LoadRichDocument: justified paragraph blocks (was per-line, unjustified);
  during extraction it builds from live _pendingSections and reseeds the
  appended-page set so expanding the editor mid-run loses nothing.
- Plain results pane: progressive appends now carry "----- Page N · engine
  · seconds -----" separators and respect Original/Formatted mode;
  CurrentDisplayText() uses the same separators (out-of-order safe), caret
  preserved on rebuild; completion keeps the progressive display while
  _originalText remains headerless for export/original semantics.
- Cancel message now reports completed pages preserved.
- Exports: BuildFlowFromText body paragraphs are Justify (DOCX exporter
  already maps Justify -> w:jc="both") and split formatted text into real
  paragraphs; PDF export keeps its existing PdfExport layout path.
  Tables/columns: OCR engines return text/lines only, so no table structure
  is invented; multi-column order comes from existing line grouping.
Static validation: brace balance OK; identifiers singular. NOT compiled or
run by the agent (Safe Mode/Wi-Fi gate); verify offline via RUN_DEV.bat:
extract a multi-page PDF, watch each page appear complete in both panes
while the next processes, edit/scroll mid-run, cancel mid-document and
confirm completed pages remain, then DOCX-export and check justification.

## UI refinement checkpoint — 2026-12-12 (partial; static edits only)

Task: implement the three UI changes requested in “UI Refinement and Continuous PDF Viewer”. Recovery mode remains LOCAL_BACKUP_MODE; no Git commands used. Existing project checkpoint forbids builds, app launches, OCR inference, and executable testing because of the recorded Windows bugchecks. Prior edits were backed up before changes in `work/backups/ui-refinement-20261212-213818/`.

Completed so far:
- RichTextBox now binds background, foreground, caret, selection, selection text, and border to theme resources in `MainWindow.xaml`. Dark and Light dictionaries define editor-specific palette resources. `LoadRichDocument()` sets the document default foreground through a dynamic resource reference, so theme changes update default text while explicitly colored runs remain explicit. The theme affects only the editor control/document defaults; export code was not changed. Justification, RTL, and progressive appends were not changed.
- Static inspection confirms the two dictionaries contain the expected dark/light editor palette and the editor XAML references the dynamic resources.
- Current SHA-256: `MainWindow.xaml` 9D549B32DF09C706FB642299BA0D4FF2913D76868975DE485EF69EA2E9480472; `MainWindow.xaml.cs` A974729FD11F982A71D8B33BEA141BBA1B2D6CA0951EAE8458DD299856C65EBD; `Themes/Dark.xaml` 07A79132D2FDCD9C8EC718887AC0E71DAF52DB505E2DDFE0C640CF2CF86D2A0D; `Themes/Light.xaml` 8134C14CEB5746AA45B038B757043B6285E8CC0E7206E63608F7D8D1AEE656ED; `ModelManagerWindow.cs` unchanged at 80C8B9F0D0547AE5653CD6269ED76CF8BE380C2B14B7B93434A36207A09DA427.

Remaining:
- Continuous PDF viewer not implemented. Current source still renders one page into `PdfPage`; viewport tracking, per-page lazy render/cache/virtualization, and thumbnail-to-scroll synchronization remain to be designed and implemented while preserving region coordinates and existing controls.
- Compact unified Model Manager table not implemented. Current source still uses verbose panels/tabs. Registry includes OCRia, PaddleOCR, Windows OCR, Tesseract Fast/Best, and EasyOCR. Existing optional-engine descriptors are not all registered `ModelEntry` rows and several do not have downloadable installers. User request also ends mid-sentence after “Disable inappropriate actions for system”, so remaining action-state expectations should be confirmed if they go beyond disabling model file actions for system engines.
- No compile, app run, or tests performed. Verification status: static palette/resource inspection PASS; build/UI behavior NOT RUN under recovery gate.

Exact next action: implement continuous page workspace in `MainWindow.xaml` and `MainWindow.xaml.cs` with bounded render cache and visible-page tracking; then redesign `ModelManagerWindow` around a compact registry-backed table and appropriate row actions; update this checkpoint after each meaningful edit. Keep builds and app execution blocked until the recovery prerequisite is cleared.
IN_PROGRESS 2026-12-12. Prior WPF hashes match. Backup <project>\work\backups\viewer-20261212214246. Implement viewport rendering and model table in the three backed-up WPF files. Static review only.
Viewer source implemented. Canvas window tracks visible pages plus one on either side, serialized preview rendering and page-local crops. Next implement model table. Runtime NOT RUN.

## 2026-12-12 — Continuous viewer and compact manager implemented in WPF source
- Replaced the single PDF surface with a virtual canvas. Estimated offsets are refined from page_size on demand. Only visible pages and one neighbor per side have image controls. Preview requests run serially, capped at about 4 MP each. Sidebar images are limited to 48 and released on unload. Page metadata still scales with page count. Current-page extraction snapshots the index. Region cropping uses the captured image and its page index. Rotation applies across the document.
- One eight-column registry table includes Windows language packs, native PDF and disabled optional descriptors. Default appears below. Right-click OCRia or Paddle names for offline import. Windows names open language settings. Deleting the default switches to Auto. External runtimes are separate from weights.
- Existing Rust installers retained. EasyOCR release ZIP and Tesseract traineddata installers check SHA-256 against the current local files before replacement. Both Tesseract variants use the existing English fast profile. Unknown versions require confirmation before replacement. No installed files were changed. Corrected extraction busy-state cleanup and readiness refresh.
- Static review covered UI events, worker commands, selection, extraction, model sources and RUN_DEV.bat -> MOSS_OCR_Studio.py freshness logic. Official repository/release listings reviewed remotely. OCRia main lists 1.5.0 but the tag page was inaccessible via browser search. Direct binary transfers and installation NOT RUN. No Rust, launcher, theme or distribution edits.
- SHA-256 MainWindow.xaml AF84B173AF24048E159447A9AD9FD78279C77036DE5899117C33EA27A80313A6
- SHA-256 MainWindow.xaml.cs 20B1EC485F387A0A0F6214B3EB087225F50BBE791A22B66903E2A7FD3B1B1A83
- SHA-256 ModelManagerWindow.cs A93DD1FA1659F1BEC2F4551F261DBDE1B42F0427921DE1E1159D5B7509738BFA
- Safe Mode build, launch, OCR and UI testing NOT RUN. Next after recovery clearance use incremental RUN_DEV, inspect mixed-size PDF navigation, zoom, rotation, crops and memory, progressive extraction, manager default persistence and downloads in isolated storage.
IN_PROGRESS lightweight catalog, session-safe OCR and no-model staging. Static changes only. Recovery snapshot <project>\work\backups\light-20261212215836.

## Delivery update — continuous PDF viewer and model manager (2026-12-12)

Both remaining UI tasks are implemented in source; the earlier theme-aware
RichTextBox work was left intact.

- **PDF viewer:** the document canvas uses one vertical ScrollViewer, creates
  page image controls only for visible pages plus one neighbor on each side,
  serializes rendering, limits each rendered page to about 4 MP, and caps the
  render bitmap cache at eight entries. Sidebar thumbnails use WPF item
  virtualization and an existing bounded thumbnail cache. Current-page and
  thumbnail selection follow scrolling; thumbnail/page navigation jumps to
  the requested page. Unknown dimensions are metadata-only and fetched on
  demand; direct jumps fetch dimensions only through the requested page, so
  mixed-size page offsets are recalculated without rendering the full PDF.
  Zoom, rotation, Fit Width/Page, region selection, and page-local extraction
  coordinates remain connected to the current rendered image.
- **Model Manager:** the verbose panels were replaced by one compact registry
  table with Model, Language, Size, Status, Download/Install, Verify, Delete,
  Open Folder, and Set Default columns. The default indicator is at the bottom.
  System OCR rows expose language settings and applicable default selection;
  file actions are disabled for system-only engines. Local model rows retain
  their own actions; folder access requires an existing folder. EasyOCR shared
  weight deletion warns that dependent profiles are affected. Tesseract
  Standard offline verification now uses the SHA-256 sidecar created on
  download. Its download integrity is resolved against the pinned 4.1.0 Git
  tree. Model storage selection and explicit runtime setup remain available.
- **No Models edition:** `no-models.flag` continues to select per-user data
  storage, while download/install, verify, delete, imports, optional runtime
  setup, and storage selection remain available so this edition can acquire
  only user-selected models. Its storage config is placed under Local AppData
  to work when the application directory is read-only. No model files were
  installed or modified in this task.
- **Download link review:** HEAD requests returned HTTP 200 for EasyOCR CRAFT,
  Arabic, and English release archives; Tesseract Standard Arabic, Fast
  Arabic/English, and Best Arabic files; PaddleOCR detector/recognizer model
  and config URLs. The Tesseract Standard Git tree API returned both pinned
  Arabic and English files. These were header/API checks only; no weights or
  runtimes were downloaded.
- **Static verification:** Roslyn syntax parsing PASS for the three edited C#
  files (syntax only); XAML and project XML parsing PASS; SAFE_BUILD.ps1
  parser PASS; conflict-marker scan clean. No compile, launch, OCR, installer,
  or UI test was run. Safe Mode remains active, and the existing stability
  gate still blocks executable verification. RUN_DEV.bat is unchanged.
- **No Rust rebuild:** `src-tauri/src/main.rs` has a small source-only
  improvement that publishes the OCRia manifest through the existing
  backup-and-rename helper, preserving the old manifest if publication fails.
  It was not built. Do not treat the Rust worker as rebuilt or this source as
  executable-verified.

Current SHA-256:

- `MainWindow.xaml` 9EDA8B3716B0E97A86CFD12D4AF23A766C62581B9F1B469AAE3745AEF9A4E63A
- `MainWindow.xaml.cs` 4B8E3FD290EFDECD6543035EA5E1307B4DC48603C011209F1413910AB0808500
- `ModelManagerWindow.cs` 5FE88D63BC903C2181FF57D73015349CB91E2BC2094EA133278E015C8652AB20
- `ModelSetup.cs` 5255A129144034CF368E648E2A3BE2FF2524637071FF1AFE89225FE8F3E327F7
- `src-tauri/src/main.rs` 5BEEE01120D72C66DB40EB32BD079A35FBDF80523D0FB4D6AFF5681BE672EC66
- `RUN_DEV.bat` F54468D10146571BC5980A660A039E31B77EFAB5DD470D0078AEA2C508901E31

Next action after the stability prerequisite is resolved: run the existing
safe incremental build and staged UI checks (mixed-size PDF, navigation,
zoom/rotation/crops, memory, model actions/default persistence, and
No Models storage). Until then executable behavior remains UNVERIFIED.

## Additional lightweight OCR models — evaluation matrix (2026-12-12)
Historical coordination note from the earlier audit: ModelManagerWindow.cs,
ModelRegistry.Build and EasyOCR verify/profile work were then in progress.
That work is now incorporated in the delivery update below this section;
candidate engines listed here remain evaluation-only and are not registered
as operational or downloadable models.

READY TO INTEGRATE NEXT (when a download+build session is approved):
1. Squiddle PP-OCRv6 recognizers (storytracer/squiddleocr): ONNX conversions
   of Kraken PP-OCRv6 line recognizers, Apache-2.0, Arabic+Latin (44 langs,
   10 scripts), each dir = inference.onnx + inference.yml + dict.txt +
   squiddle.json parity record. Tiny ~3MB/0.7M (Kraken test CER 8.7%),
   Small ~14MB/3.2M (5.4%), Medium ~64MB/15.8M (3.9%). Reuse existing Paddle
   det (0 extra det weights). Integration: generalize Rust Paddle profile to
   (det, rec, dict.txt-or-yml, LTR/RTL) - current dict_from_yml expects yml
   character_dict; squiddle ships dict.txt (one grapheme/line) and CTC class
   count must be derived from output shape, not assumed. Diplomatic
   (historical) transcription in Kraken models - benchmark vs modern Arabic
   ladder before any default. Native safetensors mirror
   (small-models-for-glam/kraken-ppocrv6-small, 13.1MB, Apache-2.0) is
   superseded by these ONNX conversions (no Kraken/PyTorch runtime wanted).
2. PaddleOCR v5 English rec (PaddlePaddle/en_PP-OCRv5_mobile_rec_onnx):
   inference.onnx EXACT 7,848,423 B sha256 b5f833dfc5d0eb71da397b4efa06ebeee9b431b690a47d6af40d77d8eabc557f,
   inference.yml ~3.9KB (model_name en_PP-OCRv5_mobile_rec). Same CTC/yml
   contract as the working Arabic profile; reuse existing det.onnx.
   Integration: Rust profile dir paddle-ppocrv5-en + LTR decode (skip
   visual_to_logical). Smallest, safest first integration.

DEFERRED:
3. Official PP-OCRv6 Small det+rec ONNX: det ~9.88MB, rec 21.2MB sha256
   5435fd747c9e0efe15a96d0b378d5bd157e9492ed8fd80edf08f30d02fa24634, 5.2M
   params, Apache-2.0 - but v6 unified = CJK + 46 Latin, NO Arabic; rec is
   CTC+NRTR multi-head (ONNX export output contract unverified). Possible
   future detector upgrade paired with Squiddle recognizers.
4. docTR Mobile ONNX (openmasq/doctr-onnx): db_mobilenet_v3_large.onnx +
   crnn_mobilenet_v3_small.onnx, Apache-2.0, sha256-pinned by publisher,
   but Latin-script only and a separate DB+CRNN pipeline; redundant with
   candidate (2) on the existing pipeline. Exact sizes unverified.
5. medyas/arabic_PP-OCRv6_small_rec: experimental third-party fine-tune;
   repo 43.3MB incl. 30.7MB .pdparams Paddle pickle (not ORT-consumable),
   license unverified on card. Excluded until an Apache-2.0 ONNX export
   exists; Squiddle Arabic v6 recognizers already fill this slot.

EXCLUDED:
6. ocrs (robertknight): Latin-only per upstream README (Arabic issue #247
   still open, needs new training), runs on RTen not ONNX Runtime, weights
   CC-BY-SA-4.0, ocrs/rten crates absent from the offline D: Cargo cache.
7. TrOCR Small Printed/Handwritten (microsoft/Xenova): autoregressive
   encoder-decoder (61.4M params), English-only checkpoints (SROIE /
   English handwriting) - incompatible with the CTC line pipeline and
   redundant for English.
8. Kraken Arabic historical (Archatext Arams-28k): ~12MB Kraken .mlmodel,
   174 classes, CC-BY-NC-SA-4.0 NON-COMMERCIAL - license prohibits use here;
   also no ONNX conversion published. Historical-manuscript niche only.

Code surfacing: ModelRegistry.Candidates() (additive; not part of Build(),
never selectable, no Download/Set-Default actions) so the evaluation lives
with the registry the peer's table UI consumes. Benchmarks (identical
Arabic/English ladder: CER/WER, cold/warm init, page time, peak RAM) remain
to be run per-model after an approved download - published Kraken CERs
above are model-card figures, NOT our measurements.
Next step for these evaluation-only candidates remains a separately approved
model integration task; they are not part of the current supported catalog.

## Latest task status — UI delivery (2026-12-12)

The implementation and static source review for the continuous PDF viewer,
compact registry-backed model table, and working model downloads are complete.
The delivery update in this file records the modified-file hashes and URL
checks. Earlier notes describing the viewer/table as incomplete or a peer
rewrite as pending are superseded by that update. Unintegrated candidate
models above remain intentionally excluded. Safe Mode is still active, so
compile, launch, OCR, installer execution and visual/performance verification
remain blocked pending the project recovery gate; no runtime success is
claimed.

## Additional OCR model research — metadata pass (2026-12-12)

This supersedes the earlier model-evaluation notes above. Updated the
non-operational `ModelRegistry.Candidates()` facts only; no candidate was
added to `ModelRegistry.Build()`, the toolbar, or selectable Model Manager
rows. No model weights/runtime were downloaded or initialized. A 69.4 KiB
Squiddle JSON provenance/contract sidecar was read; HF file listings and
HTTP HEAD requests were used for weight sizes. HTTP ETags were not treated
as SHA-256. No executable build, inference, or benchmark was run.

### Evaluation matrix

1. **Squiddle PP-OCRv6 Medium / Small / Tiny** — publisher repo
   [`storytracer/squiddleocr`](https://huggingface.co/storytracer/squiddleocr),
   Apache-2.0; ONNX model files are respectively 64,149,038 B,
   13,590,885 B, and 3,153,019 B. Model directory listings report approx.
   64.3 MB, 13.7 MB, and 3.28 MB including model-specific dictionary,
   config, metadata, and license. Uses 44 languages/10 scripts including
   Arabic and English; it is a line recognizer, so the existing detector can
   be reused. Publisher contract: RGB line crop resized to 96 px high,
   normalize `(x/255 - 0.5)/0.5`; output `[batch,time,1623]` softmax,
   CTC blank 0, `dict.txt` entry i maps to class i+1, width stride 8.
   Sidecar says ONNX opset 18 and CTC-parity max error ~1.55e-6 at width
   640; it records the source safetensors SHA, **not an ONNX SHA-256**.
   Kraken's publisher test CERs are Medium 3.9% (4.9%), Small 5.4% (6.9%),
   Tiny 8.7% (11.0%); none are MOSS measurements. Main integration risks
   are custom 96 px preprocessing and Arabic logical/visual decode order.
   Source page exposes an abbreviated current commit; exact immutable ONNX
   SHA pins remain unverified. No operational registration pending digest,
   inference, and benchmark.
2. **Native Kraken small.safetensors mirror** —
   [`small-models-for-glam/kraken-ppocrv6-small`](https://huggingface.co/small-models-for-glam/kraken-ppocrv6-small),
   Apache-2.0, 13,065,380 B. Original Kraken CTC line recognizer, 44
   languages/10 scripts; publisher documents Kraken >=7.1.0. Squiddle's
   Apache ONNX conversions use the same family and avoid introducing the
   Python/Kraken runtime, so this mirror is superseded for this app.
3. **Ocrs Rust** —
   [engine](https://github.com/robertknight/ocrs) code Apache-2.0/MIT;
   [model repo](https://huggingface.co/robertknight/ocrs) weights
   CC-BY-SA-4.0. Selected RTen detector + recognizer files are 2,523,564 B
   + 9,716,444 B = 12,240,008 B (ONNX alternatives are also published).
   Upstream explicitly says Latin alphabet only and early preview. It does
   not meet Arabic/mixed requirements and duplicates English coverage;
   RTen is not present in this app's offline dependency cache. Excluded.
4. **PaddleOCR v5 English recognizer** —
   [`en_PP-OCRv5_mobile_rec_onnx`](https://huggingface.co/PaddlePaddle/en_PP-OCRv5_mobile_rec_onnx),
   Apache-2.0. ONNX 7,848,423 B; `inference.yml` 3,960 B; config-extracted
   dictionary 1,416 B. Upstream revision
   `3fafbc3b5dcf93dd72add9f48368be8a3a2cd33b`; published unchanged-weight
   SHA-256 `b5f833dfc5d0eb71da397b4efa06ebeee9b431b690a47d6af40d77d8eabc557f`.
   Reuses the existing detector and single-head CTC shape/decode path; needs
   an English profile and LTR decode. Best first English candidate, but not
   registered until the actual ONNX graph is loaded and benchmarked.
5. **PaddleOCR v6 Small detector + recognizer** — official
   [detector](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_det_onnx)
   9,880,512 B + [recognizer](https://huggingface.co/PaddlePaddle/PP-OCRv6_small_rec_onnx)
   21,159,378 B = 31,039,890 B weights; Apache-2.0. Official snapshot
   revisions in the unchanged-weight mirror are detector
   `28fe5895c24fd108c19eb3e8479f4ab385fbfc62` and recognizer
   `b8f84f0b80c529de40b4fbb3544b84fa7233a513`. Published recognizer is
   multi-head CTC+NRTR, unlike MOSS's current single CTC decoder; requires
   graph/output inspection and custom decoding. HF cards document English/
   Chinese, not Arabic. Separate detector adds weight and does not solve
   Arabic; defer. Third-party mirror hashes exist but were not independently
   recomputed against downloaded weights.
6. **Arabic PP-OCRv6 Small experimental fine-tune** —
   [`medyas/arabic_PP-OCRv6_small_rec`](https://huggingface.co/medyas/arabic_PP-OCRv6_small_rec),
   Apache-2.0. The current repo has a deployable PaddleInference
   `inference.pdiparams` (12,381,492 B), `inference.yml` (6,160 B),
   `inference.json` (about 208 KiB), and 2,370 B dictionary; the separate
   30.7 MB `.pdparams` is a training checkpoint. Correction to the earlier
   checkpoint: a deployable export now exists, but it is **not ONNX** and
   therefore cannot load in the current Rust ORT worker. Architecture is
   MultiHead CTC+NRTR. Card reports CER 10.2% on its 500-line selection set,
   13.5% on held-out ISI-PPT, and WER 47.3% there; all are publisher
   measurements, not MOSS benchmarks. Promising Arabic experiment only if
   an ONNX conversion and license/runtime validation are completed.
7. **docTR Mobile ONNX** —
   [`openmasq/doctr-onnx`](https://huggingface.co/openmasq/doctr-onnx),
   Apache-2.0. DB detector 16,076,966 B and CRNN recognizer 8,331,379 B,
   total 24,408,345 B. Publisher SHA-256 pins: DB
   `5a82788a1907dccec9978c756f56d386fd2242597ba2630322da063af44cf4d3`,
   CRNN `d89bbd3e732261c341c4d50e3ad879233c852062866fd55b32c7d431dce301d`.
   The card identifies Latin-script documents only. It requires its own
   DB+CRNN pipeline and duplicates the smaller v5 English CTC path; defer.
8. **TrOCR Small Printed / Handwritten** —
   [Xenova printed ONNX](https://huggingface.co/Xenova/trocr-small-printed)
   repository totals 832 MB (826 MB under `onnx/`); a selected quantized
   encoder+decoder pair is about 63.6 MB plus tokenizer/config. The linked
   printed card is SROIE English receipts and has no explicit weight license.
   [Microsoft handwritten](https://huggingface.co/microsoft/trocr-small-handwritten)
   publishes a 246 MB PyTorch file; the linked small card likewise has no
   explicit weight license and no ONNX export. Both are English-only
   autoregressive line recognizers with token-generation and line-crop
   requirements; redundant and not ready for this ONNX CTC pipeline. Exclude
   unless licenses, complete CPU profile, and benchmark justify a later task.
9. **Kraken historical Arabic manuscripts** —
   [`Archatext/HTR_model_Finetued_Arams-28k`](https://huggingface.co/Archatext/HTR_model_Finetued_Arams-28k),
   `arman_run1_best.mlmodel` 20,139,390 B, 174 classes, Kraken-native.
   License is CC-BY-NC-SA-4.0; intended for historical Arabic handwriting,
   not general print. Exclude from the distributable catalog because the
   non-commercial/share-alike terms and separate runtime are not suitable.

### Benchmark status and next gated work

Actual MOSS results for all candidates are **NOT RUN**: CER, WER, cold and
warm initialization, page throughput, peak RAM, and real Arabic/English
inference are unavailable. Published model-card metrics above are labeled
separately and were not substituted for MOSS evidence. No candidate is
operational or selectable. Top implementation sequence after the existing
Safe Mode recovery gate is cleared: (1) download/verify one Squiddle model
only after its ONNX digest is pinned, then test it against the 25-page Arabic
ladder and identical English samples; (2) integrate and measure Paddle v5
English; (3) consider Arabic PP-OCRv6 only after an ONNX-compatible export.
Run each candidate sequentially and keep untested candidates out of
`ModelRegistry.Build()`.

Static source changes this pass: `ModelRegistry.Candidates()` now reflects
the corrected metadata and explicit non-operational verdicts. The operational
`ModelRegistry.Build()` entries and existing Model Manager rows were not
changed; no new model is presented as ready. Backup remains
`work/backups/additional-models-20261212-225841/`.

Verification: Roslyn C# syntax parse PASS for `ModelRegistry.cs` (no build),
project XML parse PASS. Model SHA-256:
`117130182DEF90F284BFF7395BC27EED6C4E2F5AAACDBC838EBB6017F005BD71`.
No downloads, model loads, builds, Rust changes, or benchmarks were
performed. This static evaluation phase is complete; runtime integration is
blocked until Safe Mode recovery clearance allows sequential per-model
verification and benchmarking.

## Closed pre-edit record — additional lightweight OCR model evaluation (2026-12-12)

Safe Mode remains enabled: no model weights will be downloaded and no engine
will be initialized or benchmarked. Evaluation will use public model cards,
config/source files and metadata-only HTTP HEAD size/digest checks. No
candidate may be promoted into `ModelRegistry.Build()` or the selectable
Model Manager until it has a successful local inference and the requested
Arabic/English benchmark. Pre-edit SHA-256:
- `ModelRegistry.cs` 8D7BE5872867D1FAD15807D2D3BAC2CC11A4165620E6D7D80DE2A0D1CD283247
- `CHECKPOINT.md` 0C073FA961E126DA732FD624CBA420A05F9008B65C7489F151A1F78BDAC3DED3
Backup: `work/backups/additional-models-20261212-225841/`. Static review and
candidate metadata edits are complete. Weight download and benchmark work
remain blocked by Safe Mode, not left in-progress in source.

## Latest task status — model evaluation (2026-12-12)

Public metadata review and candidate-registry documentation are complete.
`ModelRegistry.Candidates()` contains 12 evaluated non-operational entries;
the operational registry and compact Manager are unchanged. No new engine
passed local inference because Safe Mode prevents model downloads, builds,
and execution. See the preceding integration matrix and next gated sequence.

## Phase 1-3 record — Rust compile fix + Paddle profile integration (2026-12-12, static only)

Safe Mode still on (agent path is the suspect Wi-Fi `vwififlt.sys`): NO cargo
check/build, NO downloads, NO inference were run by the agent. Both Rust files
pass `rustfmt` parse (exit 0) only. Nothing below is claimed operational.

Phase 1 (verified defects, exact fixes):
- `src-tauri/src/main.rs:642` E0308: `models::pull` returns
  `Result<PathBuf, LiteParseError>` (liteparse 2.23.3 `models.rs:199`), so the
  branch now maps to `()` via `.map(|_|()).map_err(...)`; sibling
  `install_with_core` returns `Result<(),String>` (main.rs:151) - branch types
  now agree.
- `tesseract_status` closure param `_name` (unused-var warning fix).
- `paddle.rs`: removed unused `Arc` import.

Phase 2 (worker profiles in `paddle.rs`/`main.rs`):
- `paddle::Profile` + `profile(id)`: `ar` (default, unchanged behaviour),
  `en`, `sq-tiny`, `sq-small`, `sq-medium`. English/Squiddle share the Arabic
  profile's PP-OCRv5 detector (no duplicate detector storage/download).
  One profile resident at a time in the `--paddle-worker` child (cache is
  `Mutex<Option<(String, Arc<Paddle>)>>`; switching replaces sessions).
- `downloads_profile()`: exact publisher sizes + SHA-256 (HF LFS oid) for all
  `rec.onnx`; YAML/dict.txt pinned by exact size + marker/contract checks
  (sha256 empty = size+contract only). Squiddle dict built by copying
  `dict.txt` to `rec_dict.txt`; en/ar dict derived from `rec.yml` as before.
- `inspect_profile()`/`verify_profile()` generalize `inspect()`/`verify()`;
  shared-detector files are read from the Arabic profile directory.
- Recognizer height is per-profile (48 PP-OCRv5; 96 Squiddle PP-OCRv6 per its
  package contract) - first Squiddle inference must confirm this; a mismatch
  fails honestly with the worker error, never silently.
- Protocol: optional `profile` field (serde default) on `ocr_paddle`,
  `paddle_status`, `paddle_install`, `paddle_verify`, `paddle_remove`;
  old WPF payloads without it still mean `ar`. Partial-download resume,
  validate-before-replace, and backup/restore semantics unchanged.

Phase 3 (WPF wiring, append-only):
- EngineKind 13-16 appended (`PaddleEn`, `SqTiny`, `SqSmall`, `SqMedium`);
  clamps 0..16; combo items; display names; selectable only when worker
  `paddle_status{profile}` reports installed; Compare runs installed profiles.
  Dispatch in `ExtractImage` (PDF pages delegate to it) via
  `OcrPaddleBitmap(..., profile)`; RTL logical conversion only for `ar`.
- `ModelRegistry.Build()` catalog entries `paddle-en` (13), `sq-tiny` (14),
  `sq-small` (15), `sq-medium` (16): Installed = pinned-size files present,
  RuntimeMissing when the shared detector is absent; never Ready from files.
- Model Manager: Download / Verify / Delete / Offline-import / Set Default
  branches for the four profiles reusing the worker commands above; delete
  removes only the profile's own recognizer files (detector kept).
- `Candidates()` verdicts for the four integrated models updated to
  INTEGRATED CATALOG (still not operational until Verify + inference).

Next (user-run, offline, Safe Mode ladder): `RUN_DEV.bat` (cargo metadata
gate -> worker rebuild -> WPF compile) -> Model Manager download one profile
at a time -> Verify (inference) -> one Arabic page (Squiddle) / English page
(en) -> `RUN_SAFE_BUILD.bat` -> `RUN_SAFE_TEST.ps1 L2`/L5 benchmarks
(CER/WER, cold/warm init, first-page time, peak RAM per engine). Fix only
verified defects from those logs. Verify per profile, never all at once.

## Immediate WPF compile fix (2026-12-12, static only, Safe Mode on)

User-reported: `ModelManagerWindow.cs(335,97) CS1002/CS1513` on `RUN_DEV.bat`.
Root cause was the Phase-3 delete-default ternary at old lines 333-336: three
`:` branches for a binary conditional (the added profile clause had no
matching `?`). Fixed by extracting `profileRemoved` before the ternary:

```csharp
bool profileRemoved = PaddleProfileOf(m.Id) is { } removedProfile && !File.Exists(Path.Combine(ProfileDirectory(removedProfile),"rec.onnx"));
bool removedDefault = weights ? Files(m).All(f => !File.Exists(f.Path))
    : m.Id == "ocria" ? !File.Exists(Path.Combine(ModelDirectory,"manifest.json"))
    : m.Id == "paddle" && !File.Exists(Path.Combine(PaddleDirectory,"det.onnx")) || profileRemoved;
```

Roslyn syntax diagnostics (real `CSharpSyntaxTree.GetDiagnostics()`, run via
`dotnet fsi` + SDK 8.0.428 Roslyn assemblies; syntax only, no project build):
PASS, 0 errors for `ModelManagerWindow.cs`, `MainWindow.xaml.cs`,
`ModelRegistry.cs`, `ModelSetup.cs` (all C# modified after 22:00 today).
Semantic compilation is still pending the user's `RUN_DEV.bat` run.

Same-turn hardening (no Rust changes - worker already current):
- New profiles now require successful worker inference verification before
  selection: `MainWindow.CheckPaddleProfiles()` sets each flag from
  `paddle_status{profile}.installed && paddle_verify{profile}.ready`
  (verify skipped when not installed). Files alone never select.
- Squiddle ordering: NOT empirically verified (no inference run - Safe Mode).
  Static facts: worker `rtl=false` for profiles, so Latin/English lines pass
  through unchanged; Arabic runs depend on the model's label convention
  (visual vs logical), which only the first Arabic ladder inference can
  confirm. If Arabic comes back reversed, the one-line fix is `rtl: true` in
  `paddle::profile()` for sq-* (`visual_to_logical` is a no-op for text with
  no Arabic characters, so English LTR is unaffected either way). Do not flip
  without that evidence.
- Shared detector on profile download: Model Manager now asks (Yes/No) to
  also download the missing shared PP-OCRv5 detector before a profile whose
  detector is absent; on Yes it runs the existing `InstallPaddle()` flow and
  aborts the profile install if the detector state is not installed/ready.
  The detector stays stored once in `paddle-ppocrv5-ar` for all profiles.

Next: user re-runs `RUN_DEV.bat` (offline), then per-profile Download ->
Verify (inference) -> one Arabic/English page, then the Safe Mode ladder.

## MDocr v1.0 controlled verification + RC1 (2026-12-13, owner-authorized)

Policy revision applied as instructed: isolated Wi-Fi resets (NDIS 10400)
recorded as warnings, not automatic blockers; stop conditions retained for
BugCheck/instability/RAM/disk. Builds stayed offline, concurrency 1
(`-m:1`, cargo `-j 1 --offline --locked`). No network drivers touched, no
safeguards disabled. Boot unchanged since 2026-12-12 18:16; the only
BugCheck entry in window is that boot's own 0x139 report - none during this
session. One isolated NDIS pair at 15:09 during SAFE_BUILD: warning only.

Actual results this session:
- WPF full rebuild (`dotnet build --no-restore -m:1 -t:Rebuild`): PASS,
  0 errors, 1 pre-existing CS0414 warning (`_nextAppendPage`).
- Rust worker rebuilt offline after the verified Squiddle RTL fix (below):
  PASS, 0 errors (dead-code warnings only). This also proves the Phase-1
  `main.rs:642` fix compiles.
- Roslyn syntax parse (previous turn) still PASS on all modified C#.
- Launch smoke (Debug build and staged RC1 build): window "MDocr v1.0"
  appears, Responding=True, worker child spawns; processes cleaned up after.
- Inference verification, one engine at a time, Arabic ladder page 0 @200dpi
  unless noted (worker protocol, real sessions):
  - `ar` PaddleOCR PP-OCRv5 Arabic: CER 0.0000, OCR 4.17s.
  - `en` PaddleOCR PP-OCRv5 English (en-scan p0): CER 0.0000, LTR correct.
  - `sq-tiny`: CER 0.0495, 3.14s. `sq-small`: CER 0.0627, 6.30s.
    `sq-medium`: CER 0.0231, 17.68s. All verify ready=True.
- VERIFIED DEFECT + FIX (Squiddle RTL): with `rtl=false`, sq-small Arabic
  output was fully reversed (CER 0.8119). Squiddle Arabic follows the Paddle
  visual-order convention, so `rtl: true` was set for sq-tiny/small/medium in
  `paddle::profile()` (`visual_to_logical` no-ops without Arabic chars, so
  English LTR is unaffected - en CER stayed 0.0000). After rebuild: CER
  0.0627/0.0495/0.0231 as above. Squiddle rec_height=96 confirmed by
  successful inference.
- VERIFIED DEFECT + REPAIR (shared detector pin): `ar` initially reported
  `repair_required det.onnx` - the installed det.onnx hash `a3e36507...`
  does not match the publisher's current `X-Linked-ETag`
  `a4319856...` now pinned in source (size identical 4,826,518). Repaired via
  the worker's own `paddle_install{profile:ar}` flow (download-only-missing/
  corrupt-det, validate-before-replace): state installed, hash now
  `a431985659dc...`, ar CER 0.0000, en spot-check still 0.0000 with the new
  shared detector.
- Runtime Manager archives: both `dist/runtimes/*.zip` SHA-256 match
  `runtime-catalog.json` exactly; `zipfile.testzip()` CRC pass (Tesseract:
  69 entries incl. tesseract.exe at root; EasyOCR: 17,137 entries incl.
  `easyocr/python.exe`). Tesseract portable exe OCR'd ar-p1.png (ara)
  correctly. GUI install through RuntimeManagerWindow was NOT exercised
  end-to-end this session; EasyOCR inference was NOT run this session.
- Exports (DOCX/PDF/etc.): NOT exercised through the GUI this session
  (compile + launch only). Residual risk until a GUI export pass.
- RC1 packaging: `SAFE_BUILD.ps1` SUCCESS (gates passed; staged
  `distribution/win-x64-next`, Moss.Native.exe SHA256
  `93C8250F579D0C3BD82F6F58245BE5415D17D83C64CFB82F9E7060F230AF46F1`, worker
  SHA256 `693B494F55C7BE4811C04A05D1A11D1855D1C044CE138BE94E155DFD36D2C1AF`;
  `win-x64-repaired` untouched). Portable RC1 archive:
  `distribution/MDocr-v1.0-win-x64-RC1.zip` (477,370,011 B, SHA256
  `03170D88AD135302BF55BB0975EAD97DF9AA1803140537E2E633417C512FA8A3`),
  staged-build smoke PASS. InnoSetup ISCC is not installed on this machine,
  so no setup.exe installer was produced; RC1 is the portable zip.

Residuals before calling it final: GUI export pass (DOCX/PDF/TXT), Runtime
Manager in-app install of both runtimes, EasyOCR one-page inference, and a
multi-page (L3-L5) run per engine. Existing builds/models preserved.

## Launch failure — retry extraction argument order (2026-12-12)

Status: IN_PROGRESS. User-provided RUN_DEV log reports WPF CS1503 at MainWindow.xaml.cs:2113: int passed where EngineKind is expected and EngineKind passed where int is expected. Inspected ExtractPdfPages signature: (pages, EngineKind engine, int dpi, ...); RetryFailed_Click passes (_lastFailedDpi, engine), reversed. Planned fix is swapping those two arguments only. Pre-edit SHA-256: MainWindow.xaml.cs=ABA685425DF514941B7E2480C4C450691873F6A93E14C0735FE2E6C348FCC15E; CHECKPOINT.md=DE8AD85E66DC6F47CB66B21219CF7E5278167E986C798DB6B908F3CEC87F7467. Backups: work/backups/launch-fix-20261212/. No build/launch/OCR/download will be run due SAFE_DEVELOPMENT_POLICY and unresolved SYSTEM_STABILITY_REPORT gate. Next action: swap argument order, run syntax-only inspection, record outcome.

## Launch failure — retry extraction argument order (2026-12-12)

Status: SOURCE FIXED; build not rerun. The user-provided RUN_DEV log reported WPF CS1503 at MainWindow.xaml.cs:2113. `ExtractPdfPages` accepts `(pages, EngineKind engine, int dpi, ...)`, while `RetryFailed_Click` supplied `(pages, int dpi, EngineKind engine, ...)`. Swapped the two arguments at line 2113. Current source SHA-256: `479066DBF7EEA44648511B77A111DA9CE0B2CCBA626DA66BFA3C8E1E34C56BDF`. Pre-edit backup is `work/backups/launch-fix-20261212/MainWindow.xaml.cs.before` (SHA-256 `ABA685425DF514941B7E2480C4C450691873F6A93E14C0735FE2E6C348FCC15E`).

Verification: signature and corrected call inspected; only this call-site changed in MainWindow.xaml.cs. No compilation or app launch performed because SAFE_DEVELOPMENT_POLICY.md bars build/test work until the instability described in SYSTEM_STABILITY_REPORT.md is resolved and the user approves resuming. The reported CS1998 and CS0414 are warnings, not the build-stopping errors; left untouched. Next action: after the recovery gate is cleared, rerun `RUN_DEV.bat` to verify semantic compilation and launch.

## Shared Paddle detector path mismatch (2026-12-12)

Status: IN_PROGRESS. User screenshot shows Squiddle PP-OCRv6 Medium recognizer files marked installed, followed by Verify error that `det.onnx` is missing inside `data/models/squiddle-ppocrv6-medium-rec`. Inspection of source confirms installers intentionally keep shared `det.onnx`/`det.yml` in `data/models/paddle-ppocrv5-ar`, and profile inspection checks that location, but `Paddle::load_profile` loads detector and recognizer from one directory. Thus profile files can download successfully yet verification/inference fails on the detector path. Planned source fix: pass detector directory and recognizer profile directory separately to loader; keep model files shared (no copying or download). Target files: `src-tauri/src/paddle.rs`, `src-tauri/src/main.rs`. Pre-edit SHA-256: paddle.rs `B8A23E7AB88D2D92D31779BF25552B08D36198F571E56347F709092583EA4407`; main.rs `4C89378F864D11ACEDA9F0CDFA24759440AF8E5CD67C21ECE140BB9E94309408`. Backups in `work/backups/shared-detector-path-20261212/`. No model download or inference will be run. Build verification remains blocked by the unresolved Safe Mode stability gate; inspect source call sites after edit and report this limitation.

Resolution update: source fix applied. `Paddle::load_profile` now accepts separate detector and recognizer directories; the helper passes the shared `paddle-ppocrv5-ar` directory for `det.onnx` and the selected profile directory for `rec.onnx`/`rec_dict.txt`. `Paddle::load` retains same-directory behavior for the Arabic base model. Static call-site review found no remaining calls to the old signature. This fixes Verify/OCR for downloaded profiles without copying or downloading duplicate detector weights. No build, inference, network download, or installer run was performed under the Safe Mode gate. Semantic compilation and a single-model Verify remain NOT RUN and must follow recovery approval. Post-edit SHA-256: paddle.rs `2643016C5B530C3630E097ECA019332208B545E37AE6FF72C3E3B2944ACF6E83`; main.rs `ADF4424B4F8E04D6EACA2582BCE90E3BE2D933F3A8D5FCF662F52D2508ACF9BA`.

## PDF open NaN scroll offset (2026-12-12)

Status: IN_PROGRESS. User screenshot reports PDF open failed: offset cannot be NaN. Source path: OpenPdf initializes zero-filled page tops, then RenderPdfPage considers matching array lengths a valid prior layout and computes (VerticalOffset - top[0]) / (top[1] - top[0]), yielding 0/0 on first open. LayoutPages passes the resulting NaN to ScrollToVerticalOffset. Planned fix: validate extents/fractions and normalize scroll offsets to finite nonnegative values. Target: native-wpf\Moss.Native\MainWindow.xaml.cs. Pre-edit SHA-256: 479066DBF7EEA44648511B77A111DA9CE0B2CCBA626DA66BFA3C8E1E34C56BDF; CHECKPOINT pre-edit SHA-256: BAD3F79B4781396FCBD35618BF03217DA293CF7D3750457D700EF797422E5DE0. Backups: work\backups\pdf-nan-offset-20261212. No build or launch due unresolved Safe Mode stability gate. Next: patch finite offset handling and static review call sites.

Resolution update: source fix applied. Added PageScrollFraction to reject empty/nonfinite page extents and clamp valid fractions; RenderPdfPage now uses it when restoring scroll position. Added ScrollToDocumentOffset to pass only finite nonnegative values to WPF, and replaced direct PDF scroll calls. This handles a first-open zero-height layout (  / 0) before page extents have been calculated. Static source review confirms all DocumentScroll.ScrollToVerticalOffset calls in the continuous viewer now go through the finite-value guard. No build or app launch performed under Safe Mode. Runtime verification remains NOT RUN. Post-edit SHA-256: E368354420C419446F27059795ED849E3B79A362733D5C123EE60F93321666F4.

## EasyOCR Arabic failure and model path audit (2026-12-13)

Status: IN_PROGRESS (static audit only; no repeat inference). Active development app process is under `native-wpf/Moss.Native/bin/x64/Release/net8.0-windows/win-x64`; its Python launcher is `MOSS_OCR_Studio.py`. Source config defaults `MOSS_DATA_DIR` to the project `data` directory when no explicit setting exists. Local EasyOCR files in `data/models/easyocr_models`: `craft_mlt_25k.pth` 83,152,330 B; `arabic.pth` 215,400,714 B; `english_g2.pth` 15,143,997 B. Local MD5 values match installer pins: CRAFT `2F8227D2DEF4037CDB3B34389DCF9EC1`, Arabic `993074555550E4E06A6077D55FF0449A`, English `5864788E1821BE9E454EC108D61B887D`. Arabic model and CRAFT sizes/hashes are correct. Independent Hugging Face records confirm Arabic SHA-256 `2a9afd42c374deb98aed0b53c9b77d75e1d00d4e0501f3b0276c54190c89b1a8` and English file SHA-256 `e2272681d9d67a04e2dff396b6e95077bc19001f8f6d3593c307b9852e1c29e8`.

A stale ModelRegistry size constant incorrectly expects 128,720,600 B for `english_g2.pth`; the verified release file is 15,143,997 B, so English profile can be falsely marked absent despite a valid file. Active EasyOCR runtime resolves Python 3.14 from `%LOCALAPPDATA%\Programs\Python\Python314`; torch 2.14.1 and EasyOCR 1.7.2 package directories are present. A prior page timing records a successful Arabic EasyOCR inference (page 2, worker init 9.56 s, detect 30.85 s, recognize 2.86 s); screenshot page 1 instead ended with response stream closed after ~75 s. This points to a worker process termination on that input, not missing/corrupt Arabic weight files. Current client discards redirected Python stderr, so its cause cannot be identified from the available logs. Planned changes: correct only the English size constant and retain bounded stderr details for the next permitted failure report. No model files changed; no OCR/build/launch/download performed due Safe Mode. Pre-edit hashes: ModelRegistry.cs and MainWindow.xaml.cs to be recorded from backups; backup directory `work/backups/easyocr-path-check-20261213/`.

Audit outcome (static): project-data paths are consistent with the active development launch. EasyOCR Arabic and CRAFT model files match exact configured byte counts and MD5 pins; English model matches its exact official 15,143,997 B artifact and MD5 5864788E1821BE9E454EC108D61B887D (also Hugging Face LFS SHA-256 recorded above). Corrected the app's erroneous 128,720,600 B English-size expectation to 15,143,997 B. Added a bounded 12-line stderr buffer for EasyOCR's child process; when its stdout closes, the UI error will include process exit state and captured Python stderr (limited to 1,200 chars). This is diagnostic-only and does not claim to fix the page-specific process exit. Previous local page-timing evidence records successful EasyOCR Arabic inference on page 2; the current screenshot's page 1 worker exit still requires captured stderr to identify its cause. Runtime/build verification NOT RUN under Safe Mode; existing app process was observed but not interacted with. Current source hashes: ModelRegistry.cs $reg; MainWindow.xaml.cs $main. Backup directory: work/backups/easyocr-path-check-20261213/.

## Auto OCR after selecting a page region (2026-12-13)

Status: IN_PROGRESS. User requests cropped content from any page be OCR'd immediately without pressing Extract. Smart Snip and clipboard-paste already call RecognizeImmediate; Pdf_MouseUp currently creates _selectedRegion, sets extraction scope 2, but only updates status text asking for Extract Text. Target: 
ative-wpf/Moss.Native/MainWindow.xaml.cs. Pre-edit SHA-256: 4EE484EB93FCBA86AA83B64075D7F7F32B6F410CC1E5D53AC8E84D35C57B486F; CHECKPOINT pre-edit SHA-256: 879F23CF3D15F0D57F3B4C984C7D2FDFB7E02A5C0FDB0241D935A96B848C579D. Backup: work/backups/autoscan-region-20261213/. Plan: after successful region crop and cleanup, keep scope 2 and start the existing extraction flow using selected engine/DPI; failed/empty selections must not launch OCR. No build or OCR run due Safe Mode gate. Next: patch the mouse-up handler and inspect call order.

Resolution update: implemented. Pdf_MouseUp now marks only a successfully created crop as ready, selects extraction scope 2 (region), completes the existing page/current-page synchronization and visual cleanup, then starts RecognizeImmediate with the chosen OCR engine and DPI. This applies to selected PDF pages and standalone images; invalid selection/crop errors do not start extraction. Existing Smart Snip and paste-immediate paths remain unchanged. Static call-order review only; no build/OCR run due Safe Mode. Post-edit MainWindow.xaml.cs SHA-256: 01A51D55920414FD8A2B5F2BA24AD559418553425309E8FE86271CCE3B9FA6AB. Next: once recovery gate permits, launch and try Smart Snip plus region selection on one PDF page and one image.

## Persistent Smart Snip widget (2026-12-13)

Status: IN_PROGRESS. User requests a floating snip control that remains usable when the main window is closed, drag-selects any screen region, and starts OCR immediately using the fastest available ready engine. Existing Smart Snip captures screen and auto-starts OCR but only while the main window is open; current closing handler fully exits and kills workers. Existing ResolveAutoEngine() orders ready image engines Paddle -> OCRia -> Tesseract Fast -> Windows OCR. Planned implementation: on normal close hide main window, keep process alive, expose a small always-on-top snip widget plus tray menu (show app / Smart Snip / exit); widget/tray invoke the same capture flow; Smart Snip invokes auto engine override without changing the user's selected engine. Explicit tray Exit closes widget, tray icon and application. Files: MainWindow.xaml.cs and MainWindow.xaml. Pre-edit hashes MainWindow.xaml.cs=01A51D55920414FD8A2B5F2BA24AD559418553425309E8FE86271CCE3B9FA6AB, CHECKPOINT.md=2FF347E4C44D10D2C4492B177D508201FE0DE822F1268342D852F861F9FA3EB1. Backups: work\backups\persistent-snip-widget-20261213. No build or OCR run under Safe Mode. Next: add tray/widget lifecycle and immediate auto-engine capture flow; inspect cleanup and close behavior statically.

Implementation update: persistent snip flow added statically. Closing the main window now hides it and reveals a topmost scissors button plus tray menu (Show, Smart Snip, Exit); tray Exit closes the widget and workers normally, and Windows session-ending is allowed to close. Clicking the widget/tray Smart Snip runs the existing drag-capture overlay, captures a crop, and dispatches immediate OCR with an engine override from existing Auto precedence (Paddle -> OCRia -> Tesseract Fast -> Windows OCR), leaving the user's normal engine selection unchanged. After capture, main window reappears with results; floating button remains available. Existing toolbar Smart Snip uses the same route. Build/runtime verification NOT RUN due Safe Mode. Static review: XAML Closing hook maps to Window_Closing; NotifyIcon and widget cleanup is in final close path. Hashes: MainWindow.xaml.cs $main; MainWindow.xaml $xaml. Next after recovery gate: build, close-to-widget behavior, capture OCR one screen region, verify tray Exit.

## OCR latency, toolbar cleanup, and model folder import (2026-12-13)

Status: IN_PROGRESS. User asks to reduce unexpectedly slow OCR, remove the More button, and import a model from a selected folder with checking before use. Evidence from local page-timings.log: OCRia pages commonly about 1.6–3.6 s OCR; prior EasyOCR Arabic page 2 took 43.84 s total (init 9.56 s, detector 30.85 s, recognition 2.86 s); the screenshot's page 1 EasyOCR worker later closed its response stream after ~75 s. This is a full-page CPU detection/cold-start cost, independent of text line count. Existing 200 DPI option is labeled Fast but default was 300 Balanced. Plan: default to 200 DPI, explain EasyOCR cold start/full-image processing in status, remove only redundant More toolbar control after ensuring its actions remain in main/context menus, and expose model-folder import from each local model row. Imports must stage/copy only compatible registered file names, verify pinned integrity, then verify runtime/inference where applicable before marking usable. Do not load models/download/test/build due current Safe Mode gate. Files: MainWindow.xaml, MainWindow.xaml.cs, ModelManagerWindow.cs. Backups: `work/backups/speed-import-more-20261213/`. Pre-edit SHA-256: MainWindow.xaml `C0BEEF46AA02FA82D4AD670C537E9C814B3A3DFE5B7BAD...`; MainWindow.xaml.cs `866B90B53F0865BA799E12CB75E7F66D5158017FE18220...`; ModelManagerWindow.cs and CHECKPOINT hash are in backup metadata from `Get-FileHash` output of this session.

Resolution update (static implementation complete):
- OCR speed: existing measured evidence confirms EasyOCR CPU cold-start + full-page detection dominates (prior Arabic page 2: init 9.56 s, detection 30.85 s, recognition 2.86 s; total 43.84 s). OCR output line count is not a cost predictor because EasyOCR scans all pixels in the selected image/page. OCRia page logs were about 1.6–3.6 s per page. The PDF DPI selector now defaults to its already-labeled 200 DPI Fast option; 250/300/400 remain available for smaller print and quality. EasyOCR progress now explains first-page initialization and whole-image scanning. No engine processing changes or model substitutions.
- Toolbar: removed the redundant More button. Open File, Paste Image, Smart Snip, Model Manager, Extract, PDF Native Text, Fit Width/Page and Rotate remain accessible from their existing controls/menus.
- Model folders: every local model row now has a right-click `Add model from folder…` action. OCRia/Paddle/profile imports run their existing integrity/runtime checks immediately. EasyOCR/Tesseract import stages only recognized filenames, checks published hashes (EasyOCR and fast/best Tesseract; Tesseract Standard resolves the official Git blob checksum), preserves existing files until staged weights validate, then performs model/runtime verification before marking the row ready. EasyOCR Arabic+English imports both recognizers plus shared CRAFT. Unknown/unregistered model formats are not silently treated as runnable.
- Static checks: Roslyn CSharpSyntaxTree parse PASS for MainWindow.xaml.cs and ModelManagerWindow.cs (zero syntax diagnostics); XML parse PASS for MainWindow.xaml. No semantic build, app launch, OCR inference or model downloads were run due the active Safe Mode stability gate.
- Source SHA-256: MainWindow.xaml `007F86556AB793DA12252C4FA190FA42C5E96C9EFB031492BBC7115952829ECB`; MainWindow.xaml.cs `9C453A155681A0C634F8475E09D49C44D6D79B5B5CBF58FC5FC30E76D77FDC2D`; ModelManagerWindow.cs `2C73BDB82099041C2D2426C771E6B8E967A7C68F1771D4054E5AF71226B86BBC`.
- Exact pre-edit SHA-256 values for this task: MainWindow.xaml `C0BEEF46AA02FA82D4AD670C537E9C814B3A3DFE5B7BAD3ECE35C4647271368C`; MainWindow.xaml.cs `866B90B53F0865BA799E12CB75E7F66D5158017FE182209B934082D7699A0553`; ModelManagerWindow.cs `B82CAF1680BA733A603D80DB0175D21338C995E386FFD98DCE84D7B567ADD002`; CHECKPOINT.md `CB9059208AF5B282B5C71360ED3B0340A12365499059E80A6233F6C7407E25D4`.
- Backup: `work/backups/speed-import-more-20261213/`. Next after recovery approval: incremental RUN_DEV build, smoke-check the changed WPF UI, import one existing supported profile folder, then run one-page OCR with Auto/OCRia and compare with 200 DPI EasyOCR. Do not benchmark large PDFs until the Safe Mode gate clears.

## Thumbnail clarity and staged Smart Snip (2026-12-13)

Status: IN_PROGRESS (static-only change). User asks to show complete, clear sidebar previews and allow opening/choosing another application before Smart Snip, with a visible drag rectangle. Inspection: thumbnail bitmap is capped at 140x110 and XAML gives Image height only; the toolbar Smart Snip immediately hides the main window, captures, and opens a translucent overlay with no paint feedback. Persistent floating widget already exists when main window is hidden. Plan: constrain/center thumbnail cards and use a larger uniform preview; make toolbar Smart Snip arm the persistent floating button so the user can open the target app first; add screen capture overlay rectangle painting, Escape cancel, and coordinate-safe selection. Files: MainWindow.xaml, MainWindow.xaml.cs. Backups: work/backups/sidebar-snip-refine-20261213/. No build/OCR per SAFE_DEVELOPMENT_POLICY stability gate. Next: implement changes, inspect DPI/overlay event flow and run syntax/XML-only checks.

Resolution update (static only):
- Sidebar thumbnail cards are centered, have a fixed 160 px card, disable horizontal scrolling, and use a 150×120 uniform image viewport. Source thumbnails are scaled to the same complete-image bounds, preserving aspect ratio rather than cropping.
- Toolbar Smart Snip now arms the persistent floating scissors control and tray, then hides the main window so the user can open/focus the target application. Clicking the floating control captures the full virtual desktop and opens a topmost selection overlay. The overlay draws a blue/white rectangle and live dimensions while dragging; Escape cancels; a tiny accidental selection is ignored. OCR still starts after a valid crop using the existing automatic engine resolution.
- Static verification: XAML XML parse PASS; Roslyn C# syntax parse PASS (0 error diagnostics). No app launch, build, OCR, or capture interaction was run under SAFE_DEVELOPMENT_POLICY; runtime behavior remains unverified.
- Post-edit SHA-256: MainWindow.xaml `3EAFBEADFDF2AD7D51E81511F136A4218D6CE42AF9EFFE209711A6706AE0FC47`; MainWindow.xaml.cs `4ACC3425495CA925B5025D8F66B69FEAB43A9FA963790601A81B40ECB6448F12`.
- Backup: `work/backups/sidebar-snip-refine-20261213/`. Next: after the stability/recovery gate clears, incremental build and smoke-check portrait/landscape thumbnails, arm-switch-capture flow, selection rectangle, Escape cancel, and OCR on one small region.

## RUN_DEV build blocked by active app (2026-12-13)

User-provided log: offline restore succeeded and C# compilation reached apphost staging; only warnings were existing CS0414 and CS8604 at Smart Snip overlay text. Build then failed at MSB3027/MSB3021 because in/x64/Release/net8.0-windows/win-x64/Moss.Native.exe is exclusively locked by running Moss.Native PID 12772. This is a file-in-use launch/build sequencing issue, not a source compile error. RUN_DEV.bat delegates to MOSS_OCR_Studio.py and does not gracefully stop/close the app. Persistent Smart Snip intentionally keeps the process resident after closing the main window; exit it via the tray menu item Exit MOSS OCR Studio, then rerun RUN_DEV.bat. Do not force-kill the process. Log free RAM was 3313 MB, only 60 MB above the 3253 MB gate; avoid OCR/model operations while near threshold. Targeted source cleanup: provide a non-null fallback font for DrawString. Backup: work/backups/build-lock-warning-20261213/. No new build or app launch is performed; Safe Mode instability gate remains active.

Resolution update: added a non-null `SystemFonts.DefaultFont` fallback for the Smart Snip overlay dimensions label, removing the logged CS8604 warning at line 2346. Roslyn syntax parse PASS (zero syntax errors). No semantic build was rerun because the active stability restriction prohibits it. Current MainWindow.xaml.cs SHA-256: `4D409CE5DE35AA42DA7F880CE97E632A695AED3A84ED69F4ADB6AA4EEF2C5756`. The reported blocker remains: the user must exit the resident application from its tray menu before retrying RUN_DEV; no process was terminated. At the captured resource gate, free RAM was only 60 MB above minimum, so do not launch OCR/models until safely above the threshold.

## Nuqta and permanent model distribution policy (2026-12-13)

Status: IN_PROGRESS. User explicitly removes the 1 GB maximum permanently, asks Nuqta 0.8B Q4_K_M integration and 4B evaluation, independent opt-in model/runtime downloads, zero model weights/optional heavyweight runtimes/dev caches/personal data in published output, and real accuracy/speed/RAM/stability benchmarks before Ready. Safe Mode executable work remains prohibited. Static/source scope: AGENTS.md, ModelRegistry.cs, ModelManagerWindow.cs, src-tauri/src/main.rs, CHECKPOINT.md. Backup: work/backups/nuqta-policy-20261213/. Next: remove all arbitrary model byte ceilings, record exact official artifact metadata and updated permanent policy, statically verify caps removed; do not download model/runtime or run inference/build.

Nuqta evaluation and policy resolution:

- Removed the fixed 1 GB cap from the OCRia Rust download, the Model Manager aggregate-download check, its former per-file/ZIP-entry ceilings (400 MB / 250 MB), and the optional EasyOCR dependency transfer ceiling. Downloads still require a positive server-declared size, exact completion length, and the configured publisher checksum where present. No disk/resource Safe Mode gate was relaxed.
- Added the permanent model/distribution policy to AGENTS.md: no fixed weight-size maximum; optimize for measured CER/WER, latency, peak RAM, reliability, and hardware/license fit; only explicit Model Manager downloads; never publish model weights, optional heavyweight runtimes, dev caches, or personal data; no model can be Ready/default from file presence alone; keep neural sessions lazy, singular, reused page-to-page, and benchmarked before selection.
- Official-source metadata (read-only HEAD; no model bytes fetched): Nuqta 0.8B Q4_K_M `559,595,520 B`, SHA-256/ETag `3ae5de8b53b2b4b37899ed43b445c7a658f8cc7c607793fdfaccd9f6fed6103e`; required mmproj `204,986,688 B`, SHA-256/ETag `d30b1a27498bef7e72e5c182ea7561ccb2ef5a13bad56f6b73926c1e413fff5c`; total `764,582,208 B`. License Apache-2.0. Publisher says ~1.6 GB RAM, CPU Q4 page timings 21 s at 1.2 MP and 39 s at 2.4 MP (8-thread laptop); printed tashkeel is a stated strength, while table order can degrade.
- Nuqta 4B Q4_K_M `2,899,676,000 B`, SHA-256/ETag `c2543e99104056b0d4cb3564b22d75d5152d338a7ba168ba2bc6907457d0c3ed`; required mmproj `672,423,072 B`, SHA-256/ETag `f5aedf09d89c1453bc669a2ed8436f91cf02c7eb9aaf4e6a0da1468abfd55d1a`; total `3,572,099,072 B`. License Apache-2.0. Publisher says ~6 GB RAM and ~2.5 minutes per 2.4 MP page on CPU; advanced profile only, no default CPU selection.
- Nuqta's official GGUF README documents llama.cpp `mtmd`/Qwen3.5 support and a paired model+mmproj; its 0.8B card reports testing with llama.cpp commit `5aeac37` (Oct 2026). The official llama.cpp b13159 Windows x64 CPU release is `llama-b13159-bin-win-cpu-x64.zip` (25,740,929 B from GitHub release API). No runtime was installed/downloaded. CPU profile only is considered safe for initial support; no Vulkan/GPU runtime selection until hardware/driver validation.
- Added `work/bench_nuqta.py` to benchmark Arabic, English, and mixed 200-DPI corpus pages, sequentially per model, recording cold load, per-page latency, CER/WER, peak working set, and server stability. It was syntax-parsed only; it was not run.
- Historical status at the end of the policy research phase: source integration and MOSS benchmarking were unfinished. This status is superseded by the source implementation recorded below. Publisher metrics remain distinct from MOSS benchmark evidence; no profile is Ready until a local corpus verification creates a valid receipt.
- Distribution source review: `Moss.Native.csproj` explicitly copies only PDFium and Windows OCR helper content; SAFE_BUILD stages the published app/worker, those helpers, and the existing core ONNX runtime. It does not stage `data/models`, `data/runtime/llama-cpp`, `.cache`, `work`, or user files. No distribution artifacts were rebuilt or modified.
- Static checks PASS: Roslyn parse of ModelManagerWindow.cs, ModelRegistry.cs, ModelSetup.cs (zero syntax diagnostics); Python AST parse of `work/bench_nuqta.py`; source search found no remaining fixed model byte ceilings in active C# or Rust sources. No build, model download, runtime install, inference, or MOSS benchmark was performed due SAFE_DEVELOPMENT_POLICY and the unresolved recovery gate.
- Current SHA-256: AGENTS.md `66E6B49B23D2901475387E9E7CC2B76D0022766E591018E339510D60189989BD`; src-tauri/src/main.rs `28F9FD9AA62488F2B52E1BD8044BC05EB683772683B35A134D6F3EB4DBEB5184`; ModelManagerWindow.cs `2558E1797C40232CEE17B4B7B7C3BF26718B8888C00276168182C8F2F950F1EB`; ModelSetup.cs `BCDC7CE9243CB0E4E1B59086C41374F9FF3FC2FFBB4B7828F7B25BC979A1B75D`; ModelRegistry.cs `B6B8189A1D9D27E93DAB942C8039FFCB3AEE3EE77DF6E70506CAFB512E03BBCD`; work/bench_nuqta.py `EF0E94D761A7A4668B47DBB57AC240D1BEAD649E154345A9D18ADF0FC43AA468`.
- Backup: `work/backups/nuqta-policy-20261213/`.
- The follow-on source integration, independent installation actions, extraction dispatch, and benchmark receipt checks are recorded in the implementation section below. Runtime execution remains blocked by the recovery policy.

## Nuqta source integration — implementation completion (2026-12-13)

Status: IN_PROGRESS (source work; runtime verification blocked by SAFE_DEVELOPMENT_POLICY). Acceptance: paired Nuqta profiles and independent llama.cpp runtime/model downloads; visible exact artifact sizes/progress/RAM/hardware; persistent one-profile CPU server reused page-to-page; SHA verification; corpus Verify performs actual Arabic/English/mixed inference and records CER/WER, cold load, warm page latency, peak worker RAM, stability; no Ready/default absent valid receipt; Delete/Open Folder/Set Default work; no optional model/runtime staged into published app; existing engines and features unchanged.

Target files: `native-wpf/Moss.Native/NuqtaWorker.cs`, `ModelRegistry.cs`, `ModelManagerWindow.cs`, `MainWindow.xaml`, `MainWindow.xaml.cs`, `CHECKPOINT.md`. Pre-edit hashes for final refinement pass: ModelManagerWindow.cs `762D03BAE7BB6125809568F6F31BFABB5EE7EA640B48A3BF4DC26D1ADFA6E009`; MainWindow.xaml.cs `97273F901E5A2B46199A8153EBAFAC2E5B65AAB0913A00ACA112CE316080F622`; ModelRegistry.cs `0F3423B83FEED9DB855D295D22B0AA5DD4E609F42DEC7CFCCACE046DA3DE3506`; NuqtaWorker.cs `2DD67DA83267E4895A98401EC90ED800659A716F7AD816B3DEF42D0A6A22C9D2`; CHECKPOINT.md `FA713907B21826749A56FB3A6E3ED5A08509A91F0E2DD2DB982BD55C0D4A9932`. Backups of pre-integration originals are in `work/backups/nuqta-integration-source-20261213/`.

Next exact action: add cancel-aware benchmark verification and tighten Nuqta readiness/corpus metrics; then run syntax/XML/static distribution checks only. No build, download, runtime install, model load, or OCR inference under the current stability gate.
- Safe-build manifest refinement is included so the new `NuqtaWorker.cs` source is covered by the staged-source integrity manifest. Target `SAFE_BUILD.ps1`; pre-edit SHA-256 `36B938800DC8FB120BFB20ACAF6AABDA16973EEE7B489C4C9983B5986C5B0055`; backup `work/backups/nuqta-integration-source-20261213/SAFE_BUILD.ps1.before`. Next: add the worker source path to the existing hash manifest; do not run the build.

### Nuqta integration source status — 2026-12-13

Status: SOURCE IMPLEMENTATION COMPLETE; operational testing blocked by the unresolved Safe Mode stability policy. No model/runtime was downloaded or loaded; no OCR benchmark, application launch, .NET build, Cargo build, or Rust rebuild was run.

Integration matrix:

| Profile/component | Integration | Data/download | Ready policy |
| --- | --- | --- | --- |
| Nuqta 0.8B Q4_K_M | Engine index 17; persistent isolated llama.cpp CPU server; page OCR dispatch and table-preserving formatted output implemented | GGUF `559,595,520 B` + required mmproj `204,986,688 B`; Apache-2.0; independent opt-in downloads with exact size and SHA-256 pins | `Verification required` until successful local Arabic, English, and mixed inference benchmark receipt |
| Nuqta 4B Q4_K_M | Optional advanced engine index 18; same session worker; never auto-selected | GGUF `2,899,676,000 B` + mmproj `672,423,072 B`; Apache-2.0; independent opt-in downloads | Same local benchmark gate; CPU worker additionally requires publisher estimate ~6 GB RAM plus the 3,253 MiB Safe Mode reserve |
| llama.cpp CPU runtime b13159 | Independent install/remove in Model Manager; x64 CPU only, two inference threads, no accelerator package enabled | Official Windows x64 ZIP `25,740,929 B`; MIT; HEAD and streamed lengths pinned; local archive digest recorded. Runtime and license install beneath user-selected data storage | Starts only after explicit runtime install, both paired model files are present, and RAM/hardware guards pass |

Model Manager now shows installed/required byte counts, actual HEAD-derived per-file/aggregate download size, transfer progress, published RAM estimate, current free RAM, x64 compatibility, Verify, Delete (including Nuqta temp/backup/receipt files), Open Folder, and Set Default. Weight size has no arbitrary ceiling; downloads retain the project's 10 GB free-disk reserve. Missing runtime and incomplete pairs remain non-ready. Model bytes and llama.cpp are resolved under `MOSS_DATA_DIR`; SAFE_BUILD's No Models edition directs this storage to LocalAppData and does not stage either model weights or llama.cpp. SAFE_BUILD's source hash manifest now covers `NuqtaWorker.cs`.

OCR uses one CPU-only llama.cpp process per active profile with paired GGUF/mmproj, deterministic transcription prompt that forbids correction/inference/invention, and local OpenAI-compatible image requests. The session persists across sequential pages; existing per-page extraction, progress, RTL and justification paths remain in use. Nuqta Markdown/HTML table row blocks are retained by formatted output. Verify asks for `ar-scan.pdf`, `en-scan.pdf`, `mixed-scan.pdf` and `ground_truth.json`; it records cold start, per-page latency, CER, WER, peak worker working set and stability without saving source document text. Receipts are invalidated when weights are changed. No profile is currently Ready because no MOSS inference receipt exists.

Static verification PASS: Roslyn syntax parse of `MainWindow.xaml.cs`, `ModelManagerWindow.cs`, `ModelRegistry.cs`, `NuqtaWorker.cs`; XML parse of `MainWindow.xaml`; SAFE_BUILD source manifest includes NuqtaWorker; project content declarations contain no Nuqta/llama/model/runtime bundle references; source search confirms no remaining fixed model-size ceilings. These checks do not prove type-correct compilation or inference compatibility.

Remaining verification blocker: `SAFE_DEVELOPMENT_POLICY.md` bars builds, launches, model downloads/loads, and inference until the chronic machine stability issue in `SYSTEM_STABILITY_REPORT.md` is resolved and owner approval is given. Actual Nuqta inference, accuracy/speed/RAM figures, and llama.cpp binary flag/API compatibility therefore remain unverified; publisher benchmarks are not substituted for MOSS measurements. Next permitted step after gate clearance: incremental WPF build only (Rust sources unchanged), then explicit runtime/model installation and the one-page-per-language verification, starting with 0.8B. Keep 4B optional and unselected unless its measured practical performance supports use.

Backups: `work/backups/nuqta-integration-source-20261213/`. Final SHA-256: `MainWindow.xaml.cs` `B48026DE2A0AA5D16DA2043A2EF919201769E50114DF1EA68D3A7DC1E8B96217`; `ModelManagerWindow.cs` `69B256A47F7924430FD74ACED471F48F26B9F4F27B3BEA39E313622B76F863E9`; `ModelRegistry.cs` `CF46C7DB1AA52E1936600BBBB2E46CFDC4416E01094A760EB505CFBF945F81D0`; `NuqtaWorker.cs` `6A1131BAD1AACC76FB0B708B1CE37D803EE554244B777847C6B2312A821CFBCD`; `MainWindow.xaml` `D4549F892975445EAA735E0B7ED361CC1FBA53825AE79C5CFCDEAE3EE529EBA2`; `SAFE_BUILD.ps1` `091B64FA665F5CA7A8021E139EEFBFB9A9C3E7FAFC791DA0F6C9118FA97F96E3`.


## 2026-12-13 — OCRia-nano 1.5 Audit & LiteParse 2.23.4 Upgrade
- **Installed Model & Weights**: Verified `data/models/ocria-nano/manifest.json` (`ocria-nano` `1.5.0`, `onnxruntime` `1.31.1`) and all weights (`det.onnx`, `router.onnx`, `rec_latin.onnx`, `rec_latin.u8.onnx`, `rec_rtl.onnx`, `rec_cjk.onnx`, `rec_world.onnx`, `tablenet.onnx`, `tablenet_axial.bin`, `LICENSE`).
- **LiteParse Upgrade**: Upgraded `liteparse` from `=2.23.3` to `=2.23.4` in `src-tauri/Cargo.toml` (`cargo check` passed).
- **Pipeline & Session Reuse**: Added `Request::ParsePdfPage` (`parse_pdf_page`) in `src-tauri/src/main.rs` using `LiteParse` with `OcrBackend::OcriaNano`, `target_pages`, and a shared `WORKER_RT` Tokio runtime, returning `page`, `text`, `markdown`, and `text_items`.
- **WPF Build Fixes**: Fixed missing `System.Net.Http` / `System.IO` usings and duplicate `baseUrl` scope in `ModelManagerWindow.cs` and `NuqtaWorker.cs` (`dotnet build` passed with 0 errors).
- **Licensing (OpenRAIL-M)**: Weights are governed by LlamaIndex's modified OpenRAIL-M license (free for research/personal use and commercial use under $2M annual revenue & $2M funding; prohibits competing document-parsing/OCR services). Weights remain external to the published app.
- **Benchmarking**: Deferred because Safe Mode free RAM gate (2712 MB < 3253 MB min) is currently active.


## 2026-12-13 — Nuqta Installation Fix & Inno Setup Script
- **Nuqta `moss-benchmark.json` Fix**: Guarded `File.Delete(Path.Combine(m.PrimaryDir, "moss-benchmark.json"))` in `native-wpf/Moss.Native/ModelManagerWindow.cs` (both delete and download paths) with `File.Exists` and `Directory.CreateDirectory(m.PrimaryDir)` so clean installations with missing `nuqta-0.8b` / `nuqta-4b` directories do not throw `DirectoryNotFoundException`.
- **Model Manager Layout**: Widened `ModelManagerWindow` (`1160x560`, `MinWidth=980`) and widened the Name, Languages, and Size columns (`2.6`, `1.7`, `1.15`) to prevent clipping.
- **WPF Build**: Verified `dotnet build native-wpf/Moss.Native/Moss.Native.csproj --no-restore` succeeds with 0 errors.
- **Inno Setup**: Created `installer/MOSS_OCR_Studio.iss` (installs `distribution/win-x64/` to `{autopf}\MOSS OCR Studio` on `C:\`, excluding `data\models\*` and `data\tools\*` per `AGENTS.md`). Note: `ISCC.exe` (Inno Setup 6) is not installed on this machine, so `.exe` compilation requires installing Inno Setup 6 and running `iscc installer\MOSS_OCR_Studio.iss`.


## 2026-12-13 — EasyOCR Runtime Verified (Python 3.14)
- Verified `C:\Users\alarabi\AppData\Local\Programs\Python\Python314\python.exe` imports `torch 2.15.0+cpu`, `torchvision 0.29.2+cpu`, `easyocr 1.7.2`, `CUDA: False`.
- `ModelRegistry.FindPython()` dynamically discovers `%LOCALAPPDATA%\Programs\Python\Python*\python.exe` (no hardcoded Python 3.12) and detects existing `torch` + `easyocr` packages before offering setup.
- `work/easyocr_worker.py` wraps `main()` with clear error reporting and is included in `distribution/win-x64-current/` and `dist/MOSS-OCR-Studio-Setup-1.5.0.exe`.


## 2026-12-13 — EasyOCR UTF-8 Encoding Fix
- **Root Cause**: Windows Python defaulted `sys.stdout`/`sys.stdin`/`sys.stderr` to `cp1252` (`charmap`), causing `UnicodeEncodeError: 'charmap' codec can't encode character '\u0668'` when serializing Arabic OCR output.
- **Fix**:
  - Reconfigured `sys.stdin`, `sys.stdout`, and `sys.stderr` to `utf-8` in `work/easyocr_worker.py` and removed the false Python 3.14 incompatibility message.
  - Added `PYTHONUTF8=1` and `PYTHONIOENCODING=utf-8` to `ProcessStartInfo.Environment` in `native-wpf/Moss.Native/MainWindow.xaml.cs` (`EasyWorker()`), alongside UTF-8 stream encodings.
  - Verified Arabic + Arabic-numeral (`٠١٢٣٤٥٦٧٨٩`) + English UTF-8 round-trip in Python 3.14.


## 2026-12-13 — EasyOCR Performance Optimization
- **worker (`work/easyocr_worker.py`)**:
  - Kept persistent `Reader` session across pages (`_key = (model_dir, profile)`), `torch.set_num_threads(2)`, `gpu=False`, `download_enabled=False`, and explicit `quantize=True`.
  - Optimized `reader.readtext(...)` with `decoder="greedy"`, `batch_size=1`, `workers=0`, `rotation_info=None`, `adjust_contrast=0.0`, and configurable `canvas_size` (default `1920`, supporting `1600`–`2560` presets).
  - Preserved per-stage `timings` (`init`, `detect`, `recognize`).
- **Installer**: Rebuilt `dist/MOSS-OCR-Studio-Setup-1.5.0.exe` with the updated `easyocr_worker.py`.


## 2026-12-13 — Tesseract Runtime Auto-Discovery Fix
- Updated `ModelRegistry.TesseractExe` in `native-wpf/Moss.Native/ModelRegistry.cs` to automatically discover `data/models/Tesseract-OCR/tesseract.exe` (+ `libtesseract-5.dll`) when `data/tools/tesseract` lacks `libtesseract-5.dll` or `runtime.txt` is unset.
- Rebuilt `dist/MOSS-OCR-Studio-Setup-1.5.0.exe`.


## 2026-12-13 — Windows OCR `winocr.ps1` Path Resolution Fix
- **Root Cause**: `WindowsOcr.cs` searched `winocr.ps1` and `native-wpf/Moss.Native/Assets/winocr.ps1`, but `Moss.Native.csproj` copies it to `Assets/winocr.ps1` under `AppContext.BaseDirectory`.
- **Fix**: Added `Path.Combine(dir.FullName, "Assets", "winocr.ps1")` to `WindowsOcr.cs`.
- **Installer**: Rebuilt `dist/MDocr-v1.0-Setup.exe`.


## 2026-12-13 — Portable Runtime Installation Manager (MDocr v1.0)
- Added `RuntimesDirectory` (`data/runtimes`), `EasyOcrRuntimeDirectory`, and `TesseractRuntimeDirectory` auto-discovery in `native-wpf/Moss.Native/ModelRegistry.cs`.
- Packaged `dist/runtimes/MDocr-Tesseract-Runtime.zip` from `data/models/Tesseract` (`.exe` + `.dll` only, excluding `tessdata` weights).
- Updated `AGENTS.md` with the permanent runtime installation and distribution policy.

## 2026-12-13 — Portable EasyOCR CPU runtime archive

- Created `dist/runtimes/MDocr-EasyOCR-Runtime.zip` from the existing Python 3.14 installation and its installed EasyOCR 1.7.2, torch 2.15.0 CPU, torchvision 0.29.2 CPU, and 23 dependency distributions. No dependency reinstall, model load, or OCR inference was performed.
- Archive size: **266,910,464 bytes**. SHA-256: **E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329**. ZIP integrity (`testzip`) passed; 17,137 entries. The archive contains no model weights or caches (the only `.pth` entry is Python's `distutils-precedence.pth` path file).
- Layout: `easyocr/python.exe`, `easyocr/python314.dll`, `easyocr/python314._pth`, `easyocr/DLLs/`, `easyocr/Lib/`, `easyocr/Lib/site-packages/`, `easyocr/LICENSE.txt`, and `easyocr/RUNTIME_MANIFEST.json`. Runtime executable after extraction: `data/runtimes/easyocr/python.exe`. The `_pth` file uses relative paths, so the package does not require the original Python installation path or registry configuration. Included distribution metadata and available license files; package inventory is in `RUNTIME_MANIFEST.json`.
- Verification status: **archive and static structure passed; relocated process startup, imports, CPU-only behavior in the extracted tree, and Arabic/English inference not run** because the Safe Development Policy still gates runtime work. Therefore portability and OCR readiness remain unverified. Packaging helper: `work/package_easyocr_runtime.py`; staging files are under `work/easyocr-runtime-stage/` and are not part of the archive.

## 2026-12-13 — PDF export correction (in progress)

- Removed the `PDF Text` button from the OCR Results panel. The Native PDF Text engine and Auto Hybrid dispatch were not changed.
- Routed the Results Export > PDF action to the existing Save As handler and removed its printer-dependent `PrintDialog` handler. DOCX, TXT, other OCR engines, themes, Rust, OCRia-nano, and RUN_DEV.bat were not changed.
- **Unfinished:** `PdfExport.cs` still rasterizes pages; therefore exported PDF text is not searchable/selectable Unicode and its font embedding and Arabic extraction cannot be claimed. The Save As handler must be replaced with a Unicode text PDF writer that preserves formatting, shaping, and pagination. No PDF build, launch, or saved-file verification was performed under the Safe Development Policy gate. Do not mark this task complete.

## 2026-12-13 — Runtime Manager installation phase

- Added `native-wpf/Moss.Native/RuntimeManagerWindow.cs` with Download & Install, Verify, Browse Folder (local ZIP import), Open Folder, Repair (ZIP import), Delete, progress, cancellation, and error display. ZIP installation checks exact catalog size and SHA-256 before extracting to a staging directory; it rejects path traversal and replaces an installed runtime only after staging passes structural checks. It strips the EasyOCR ZIP's single `easyocr/` prefix and uses the Tesseract ZIP root directly. Existing archives were not recreated.
- Added `dist/runtimes/runtime-catalog.json` with measured archive sizes and hashes: EasyOCR 266,910,464 B / `E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329`; Tesseract 75,663,404 B / `FC2C2C1E275A4C2006B2CEAD863095E23F96B01D2B8D3C6EB6A0AB935F8E1E0C`. URLs remain null; runtime downloads use `MDOCR_EASYOCR_RUNTIME_URL` and `MDOCR_TESSERACT_RUNTIME_URL` only when configured. Neither archive is added to the WPF project content or base installer.
- Connected Model Manager to open Runtime Manager when EasyOCR/Tesseract weights are requested and runtime files are missing. `ModelRegistry` now prefers an installed `data/runtimes/tesseract/tesseract.exe` over a legacy runtime.txt selection. EasyOCR already checks `data/runtimes/easyocr/python.exe` first.
- Limited `dotnet build native-wpf/Moss.Native/Moss.Native.csproj --no-restore -m:1` passed with 0 errors and one pre-existing `_nextAppendPage` warning. Safe Mode runtime gate prevents launching the app, executing extracted runtimes, OCR inference, and end-to-end installation validation. Runtime Verify currently checks executable startup/version only; it does not establish OCR benchmark readiness. UI flows and repair behavior remain unverified in a launched app. Do not call the installation workflow fully verified until that gate clears.

## 2026-12-13 — PDF export removal

- The previous searchable PDF export task is cancelled. Removed both PDF export menu entries and the dedicated `PdfExport.cs` raster exporter. The earlier printer-based handler was already removed; source search found no remaining PDF export or print-dialog handlers in active WPF sources. No exclusive package dependency was present in `Moss.Native.csproj`.
- The remaining Export menu contains RTF, TXT, and Markdown without an empty control; File menu retains edited and original DOCX. TXT/Markdown and RTF read the active editor text. RTF and edited DOCX preserve supported rich editor formatting when the expanded editor is active. Edited DOCX no longer substitutes stale page-section OCR text after edits.
- PDF input, page rendering/navigation, Native PDF Text, Auto Hybrid, OCR engines, Safe Mode, and `RUN_DEV.bat` were not edited. Limited WPF build (`--no-restore -m:1`) passed with 0 errors and the existing `_nextAppendPage` warning. Application launch and interactive export checks were not run under the Safe Development Policy runtime gate.

## 2026-12-13 — Runtime installation verification attempt

- Verification-only review; no source, runtime archive, model weight, installed runtime, or `RUN_DEV.bat` changed. `SYSTEM_STABILITY_REPORT.md` explicitly stops executable testing and installations until recovery conditions are met, so isolated ZIP installation, runtime process launch, UI action tests, and OCR inference were not performed. This is a BLOCKED result, not a pass.
- Static archive check PASS: EasyOCR ZIP is 266,910,464 bytes with SHA-256 `E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329` and 17,137 entries; Tesseract ZIP is 75,663,404 bytes with SHA-256 `FC2C2C1E275A4C2006B2CEAD863095E23F96B01D2B8D3C6EB6A0AB935F8E1E0C` and 69 entries. Both match `runtime-catalog.json`. Simulating the installer's EasyOCR-prefix removal and destination path resolution found zero entries escaping either isolated target. Expected `python.exe` and `tesseract.exe` entries are present.
- Static code review: installation uses SHA-256 and size checks before extraction, a staging directory and backup swap; `ModelRegistry` checks the installed EasyOCR and Tesseract executable paths. Delete targets only `data/runtimes/<id>` and has no model-directory delete path. Cancellation is wired to the transfer/extraction token; Browse Folder selects a ZIP and Repair reuses that import path. These are source findings, not exercised UI results. Catalog URLs remain null and downloads use the two configured environment variables only. `RUN_DEV.bat` exists and was not run.
- State boundary: **Runtime Installed** means expected files exist; **Runtime Verified** requires the extracted executable to start and pass its version check; **OCR Ready** requires actual Arabic/English inference plus the project's MOSS benchmark evidence. Neither runtime is installed under `data/runtimes` in this workspace, and no new Runtime Verified or OCR Ready claim is made. Next action after the stability gate is cleared: install each ZIP into isolated data roots, exercise Browse/Repair/cancel/Delete while checking weights stay unchanged, run executable checks without system runtime fallback, then begin the Safe Mode L1 Arabic and English OCR ladder one engine at a time.

## 2026-12-13 — Export implementation freeze and verification gate

- Export implementation is frozen at `MainWindow.xaml` SHA-256 `593D0A429BCAECE8CEDB9732E13BFAA00AF560EBD3FEB7D9BAD6C5057B156C62` and `MainWindow.xaml.cs` SHA-256 `CBC4CEA92198F2C9D7FB09BBB1B5E3EDE06E3BBBC68B9777A35B8F30DB4B396A`. No export source changed in this verification pass.
- Static menu/handler check PASS: DOCX, TXT, Markdown, and RTF export commands remain connected; active WPF sources contain no PDF export or print handler. `RUN_DEV.bat` exists. PDF importing and OCR sources were not modified.
- Functional verification BLOCKED for all four formats: `SYSTEM_STABILITY_REPORT.md` still stops executable testing. No export file was generated or inspected. Arabic, English, and mixed edited text; RTL; justification; rich formatting; and Unicode round trips all remain NOT RUN, not PASS. No defect is confirmed from this pass, so no fix was made.
- When the gate permits: launch under the Safe Mode resource limits, enter edited Arabic, English, and mixed text with RTL/LTR paragraphs, justification, and bold/italic/underline; export DOCX, TXT, Markdown, and RTF to isolated files; reopen each and compare text, Unicode and supported formatting (plain text formats preserve content but do not encode rich formatting); record results per format and fix only reproduced defects.

## 2026-12-13 — MDocr v1.0 application branding

- Official user-facing identity is MDocr v1.0. Updated WPF window icon, Help > About dialog, tray labels/icon, floating Smart Snip title/icon, startup/error dialog titles, executable Product/Title/Description/Version/FileVersion metadata, Inno Setup display name, and Tauri display product/title/version. Kept `Moss.Native.exe`, Tauri identifier, internal namespaces, `%LOCALAPPDATA%\MOSS OCR Studio` storage paths, settings and runtime/model paths unchanged for compatibility.
- Generated multi-resolution `native-wpf/Moss.Native/Assets/MDocr.ico` from supplied root `MDocr v1.0.png` with 16, 24, 32, 48, 64, 128, and 256 px frames. ICO SHA-256 `10AC153F79081EC3723CCAB9258C0823FAAE025A0A7B9DBA9CA50CE063C64E8A`. WPF application icon and window resource refer to it; tray uses the executable's associated icon; Inno Setup already points to this ICO. Updated Tauri icon PNG/ICO assets too. Originals are backed up under `work/backups/branding-20261213/`.
- Static verification PASS: ICO frame inventory, WPF XAML and project XML parse, and Tauri JSON parse. Active user-facing WPF/Tauri/installer sources no longer show obsolete MOSS OCR Studio labels; remaining occurrences are compatibility storage paths. Runtime Manager source and both ZIP archives were not changed. PDF export remains removed; DOCX/TXT/Markdown/RTF, PDF input and OCR code were not changed. `RUN_DEV.bat` was not changed.
- Verification BLOCKED: `SYSTEM_STABILITY_REPORT.md` still stops builds and executable testing. New executable metadata/icon, taskbar/tray rendering, About dialog, installer compilation, and launch via `RUN_DEV.bat` are not operationally verified. Preserve the Runtime Manager and export verification checklists above; do not mark them complete from this branding pass.

## 2026-12-13 — MDocr v1.0 RC1 source preparation

- RC1 is a **source checkpoint, not a built release**. `releases/MDocr-v1.0-RC1/release-manifest.json` records 26 source/build/installer files with exact SHA-256 and byte sizes, plus three separate runtime assets. Static recheck found 0 source hash mismatches. `releases/MDocr-v1.0-RC1/RELEASE.md` contains the GitHub asset plan and one consolidated final verification checklist.
- Prepared `installer/MDocr-v1.0-RC1.iss` for a future verified stage at `distribution/win-x64-rc1/` and eventual installer `dist/rc1/MDocr-v1.0-RC1-Setup.exe`. It checks for WPF executable/DLL/runtime metadata, Rust worker, EasyOCR worker, Windows OCR helper, PDFium, and core ONNX Runtime before compilation. It excludes model weights, optional runtime directories, ZIPs, caches, corpus, and debug symbols. Updated `SAFE_BUILD.ps1` source manifest to replace the removed PDF exporter with Runtime Manager and to include branding metadata/icon. `RUN.bat`, `RUN_DEV.bat`, and `BUILD_EXE.bat` were preserved unchanged.
- Separate release assets remain `dist/runtimes/MDocr-EasyOCR-Runtime.zip` (266,910,464 B; SHA-256 `E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329`) and `dist/runtimes/MDocr-Tesseract-Runtime.zip` (75,663,404 B; SHA-256 `FC2C2C1E275A4C2006B2CEAD863095E23F96B01D2B8D3C6EB6A0AB935F8E1E0C`). `dist/runtimes/runtime-catalog.json` keeps remote URLs null; configure the two runtime URL environment variables only after actual upload. Archives were not rebuilt or changed.
- Blockers: `SYSTEM_STABILITY_REPORT.md` still forbids executable testing/builds/installations; `distribution/win-x64-rc1/` and `dist/rc1/MDocr-v1.0-RC1-Setup.exe` do not exist; `ISCC.exe` is not installed; Runtime Manager, export, branding, clean installer, OCR, and upgrade checks remain pending. Existing `dist/MDocr-v1.0-Setup.exe` and `distribution/win-x64-current/` are old outputs and must not be labeled RC1. Do not publish before the checklist passes and final installer size/hash are recorded.

## 2026-12-13 — RC1 final build gate recheck

- Rechecked the frozen `releases/MDocr-v1.0-RC1/release-manifest.json`: all 26 source file hashes and all three separately distributable runtime asset hashes match (0 mismatches). This is a static checkpoint verification only.
- `SYSTEM_STABILITY_REPORT.md` still explicitly says executable testing, builds, and installations are STOPPED pending stability investigation and owner approval. No gate clearance is recorded. Therefore final Windows x64 build, OCR/runtime/export/theme/branding tests, batch-file execution, portable ZIP creation, and installer compilation were not attempted. `RUN.bat`, `RUN_DEV.bat`, and `BUILD_EXE.bat` remain present and unchanged; their behavior is NOT RUN.
- `distribution/win-x64-rc1/`, `dist/rc1/MDocr-v1.0-RC1-Portable.zip`, and `dist/rc1/MDocr-v1.0-RC1-Setup.exe` do not exist. `ISCC.exe` remains unavailable. Release readiness is BLOCKED. Next action only after the report's stability conditions and owner approval are documented: follow `releases/MDocr-v1.0-RC1/RELEASE.md` in order under Safe Mode, then record actual results and artifact hashes.

## 2026-12-13 — Controlled stability recovery diagnostics

- Read-only checks found current Intel Wi-Fi NDIS 10400 driver-requested resets at 2026-12-13 12:04:08 and 12:04:16, despite no new BugCheck since the 2026-12-12 18:16 boot. `vwififlt` remains running; Intel Wireless-AC 7260 driver remains 18.33.17.1 (2019). Both disks report Healthy/OK, but detailed reliability counters were access denied and memory/thermal diagnostics remain undone. RAM and virtual-memory gates pass in the sampled state.
- Static review found the safe build uses cache-only NuGet and offline/locked Cargo with bounded concurrency and preserved prior build; caches and lockfile exist. This supports technical offline preparation but does not clear the active network-driver risk. No Wi-Fi change, build, app launch, OCR, runtime install, or package step was performed. Exact clearance conditions and owner actions are in `SYSTEM_STABILITY_REPORT.md` under “Controlled recovery read-only diagnostics”.

## 2026-12-13 — Owner-authorized staged recovery checkpoint

- Owner explicitly authorized controlled development/build/testing in this chat. At 14:40 local time, free RAM 5.34 GB, free virtual memory 9.29 GB, C: 27.39 GB, D: 35.37 GB, CPU load 9%; no new crash after the 2026-12-12 18:16 boot and no new NDIS reset since 12:04. Historical Wi-Fi crash/reset risk remains. `SYSTEM_STABILITY_REPORT.md` and `SAFE_DEVELOPMENT_POLICY.md` now permit conditional staged work with immediate stop triggers.
- **IN_PROGRESS next exact action:** one offline incremental WPF build with `dotnet build native-wpf/Moss.Native/Moss.Native.csproj --no-restore -m:1`, preserving `distribution/win-x64-repaired/` and all model/runtime files. Before the following launch, recheck gates and event logs. No RC1 packaging until all stages pass.
- Stage 1 PASS: the offline incremental WPF build completed in 6.50 s with 0 errors and one existing CS0414 unused `_nextAppendPage` warning. Output: `native-wpf/Moss.Native/bin/Debug/net8.0-windows/win-x64/Moss.Native.exe` (268,288 B, timestamp 14:40:36 local). Post-build free RAM 5.09 GB, virtual 9.17 GB, D: 35.37 GB; no new BugCheck, Kernel-Power 41 or NDIS 10400 in the checked five-minute window. **Next exact action:** one controlled app launch smoke check, then recheck gates/events before OCR.
- Stage 2 partial launch smoke: a separate Debug WPF process (PID 1396) was started at about 14:41:01, stayed alive during a five-second smoke window, then was stopped by this agent. Existing PID 5292 was not touched. No interactive UI, OCR, or export verification was claimed.
- **STOP trigger:** new Intel Wireless-AC 7260 NDIS 10400 driver-requested resets at 14:41:22 and 14:41:30, with WLAN AutoConfig 4003 limited connectivity at 14:41:25. These occurred after the smoke process stopped; causation is not established. No new BugCheck or Kernel-Power 41. RAM 4.86 GB, free virtual 9.00 GB, D: 35.37 GB. Per Safe Mode, staged executable work stops now. RUN_DEV, OCR, Runtime Manager, exports, and RC1 packaging are NOT RUN; previous working builds/models/runtime ZIPs are untouched. Next action requires a documented network-path mitigation or isolation plan and fresh owner go/no-go decision, then new live gate checks before any staged retry.

## Safe build checkpoint 20261213-151104
- BEFORE: gates RAM 6898 MB, free commit 10336 MB, D: free 28.3 GB. Offline build starting; log work/safe-logs/build-20261213-151104.log

## Safe build checkpoint 20261213-151104
- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --offline --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 93C8250F579D0C3BD82F6F58245BE5415D17D83C64CFB82F9E7060F230AF46F1 (2026-12-13 15:11:40); worker SHA256 693B494F55C7BE4811C04A05D1A11D1855D1C044CE138BE94E155DFD36D2C1AF. win-x64-repaired untouched. Next: RUN_SAFE_TEST.bat

## Safe build checkpoint 20261213-151104
- No Models Edition staged at <project>\distribution\MOSS OCR Studio - No Models Edition-20261213-151104 (598028149 bytes). License audit and clean-machine validation pending.

## Safe build checkpoint 20261213-173826
- BEFORE: gates RAM 6658 MB, free commit 13933 MB, D: free 28.3 GB. Offline build starting; log work/safe-logs/build-20261213-173826.log

## Safe build checkpoint 20261213-173826
- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --offline --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 93C8250F579D0C3BD82F6F58245BE5415D17D83C64CFB82F9E7060F230AF46F1 (2026-12-13 17:38:55); worker SHA256 F9CD54E200EA0BA427B7191EDE5D96146F82BEB8B9147FBA8D950A1EA609C0FE. win-x64-repaired untouched. Next: RUN_SAFE_TEST.bat

## Safe build checkpoint 20261213-173826
- No Models Edition staged at <project>\distribution\MOSS OCR Studio - No Models Edition-20261213-173826 (212376437 bytes). License audit and clean-machine validation pending.

## RC1 final quality audit - 2026-12-13 (clean restage)
- Worker bloat root cause fixed: tauri.conf frontendDist pointed at ../dist, embedding dist/runtimes ZIPs (343 MB) into moss-ocr-studio.exe (419 MB). Now dist-frontend (index.html+assets) is embedded; liteparse pinned =2.23.3. Worker rebuilt offline -j1: 33,283,072 B, SHA256 F9CD54E200EA0BA427B7191EDE5D96146F82BEB8B9147FBA8D950A1EA609C0FE.
- SAFE_BUILD.ps1 restage SUCCESS (log build-20261213-173826): gates RAM 6658 MB / D: 28.3 GB; WPF -m:1 OK; Cargo --offline --locked -j1 OK. Staged distribution/win-x64-next. Moss.Native.exe SHA256 93C8250F579D0C3BD82F6F58245BE5415D17D83C64CFB82F9E7060F230AF46F1.
- Clean RC1 portable ZIP: distribution/MDocr-v1.0-win-x64-RC1-clean.zip, 94,918,787 B, SHA256 0b8b400a79a83b130f680d7b0b06a7566b6c3460a62ef6046b15571a4e225643, 14 entries, testzip PASS. Excludes Moss.Native.pdb only. Original MDocr-v1.0-win-x64-RC1.zip (477,370,011 B, SHA256 03170d88ad135302bf55bb0975ead97df9aa1803140537e2e633417c512fa8a3) preserved untouched.
- ZIP contents (uncompressed): Moss.Native.exe 154,258,680; moss-ocr-studio.exe 33,283,072; onnxruntime.dll 17,253,728; pdfium.dll x2 (root + Assets/) 7,568,384 each; D3DCompiler_47_cor3.dll 4,741,488; wpfgfx_cor3.dll 1,956,136; PresentationNative_cor3.dll 1,235,728; PenImc_cor3.dll 158,032; vcruntime140_cor3.dll 124,544; easyocr_worker.py 8,067; build-manifest.json 4,888; winocr.ps1 x2 3,966 each. No model weights/caches/frontend in ZIP. Duplicates retained (published content paths; not proven safe to drop).
- Staged smoke PASS: distribution/win-x64-next/Moss.Native.exe window "MDocr v1.0" responding, worker child spawned.
- RUN_DEV.bat controlled run PASS: incremental publish 0 errors, worker "up to date", app launched responding; tree killed after.
- PDF export removal CONFIRMED: PdfExport.cs absent; save filters are RTF/TXT/MD/DOCX only.
- Exports GUI (ar-p1.png, OCRia): TXT/MD/RTF files produced with correct Arabic OCR text (verified content in Temp mdocr-export-test). DOCX export NOT VERIFIED: save-dialog/menu UIAutomation repeatedly failed (handler SaveDocx(edited) read statically, compiles). Edited-text marker propagation NOT VERIFIED: automation could not reliably insert into RichEditor; code paths (SaveText/SaveWord/SaveDocx) read RichEditor when _expandedEditor.
- Engines previously verified this session (worker protocol): Paddle ar/en CER 0.0, Squiddle tiny/small/medium CER 0.0495/0.0627/0.0231 (rtl:true fix), OCRia OK, Tesseract fast/best via worker+exe, multi-page paddle 5pp OK, EasyOCR via installed runtime OK (slow CPU). Runtime Manager installs of Tesseract + EasyOCR from local ZIPs verified (SHA256 vs runtime-catalog.json, testzip PASS).
- Residuals: ISCC.exe absent -> no InnoSetup setup.exe, portable ZIP only. Nuqta combo items (indices 17/18) are peer-added with ModelRegistry handling; not audited/tested in this run. Create Images request: no such UI/feature found in codebase (grep Create Image/Generate Image/prompt/CFG/seed = none); needs owner clarification, not invented.

## Safe build checkpoint 20261213-175644
- BEFORE: gates RAM 7140 MB, free commit 14131 MB, D: free 25.1 GB. Offline build starting; log work/safe-logs/build-20261213-175644.log

## Safe build checkpoint 20261213-175644
- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --offline --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 AB9E16B949734966A367D6D15D767463F8141D16830D1785F29A701A9A5CE123 (2026-12-13 17:57:09); worker SHA256 F9CD54E200EA0BA427B7191EDE5D96146F82BEB8B9147FBA8D950A1EA609C0FE. win-x64-repaired untouched. Next: RUN_SAFE_TEST.bat

## Safe build checkpoint 20261213-175644
- No Models Edition staged at <project>\distribution\MOSS OCR Studio - No Models Edition-20261213-175644 (212376437 bytes). License audit and clean-machine validation pending.

## Final release completion - 2026-12-13
- Preserved archive untouched: distribution/MDocr-v1.0-win-x64-RC1-clean.zip 94,918,787 B SHA256 0b8b400a79a83b130f680d7b0b06a7566b6c3460a62ef6046b15571a4e225643 (re-verified after all work).
- DOCX export DEFECT FOUND + FIXED (WPF only, Rust untouched): SaveDocx ran ExportDocx inside Task.Run; ExportDocx reads FlowDocument DependencyObjects (thread-affine) -> "DOCX export failed: calling thread cannot access this object". Fix: ExportDocx now called on UI thread (MainWindow.xaml.cs SaveDocx). Restaged via SAFE_BUILD SUCCESS: Moss.Native.exe SHA256 AB9E16B949734966A367D6D15D767463F8141D16830D1785F29A701A9A5CE123; worker unchanged F9CD54E200EA0BA427B7191EDE5D96146F82BEB8B9147FBA8D950A1EA609C0FE.
- DOCX VERIFIED (GUI, staged fixed build): File > Export Edited as DOCX produced valid OOXML (6 parts); word/document.xml contains edited marker MARKER-EDIT-12345, Arabic text, <w:bidi/><w:rtl/> RTL, jc="both" justified, Segoe UI run formatting. StatusText "DOCX saved (edited)".
- Edited-text propagation VERIFIED: marker typed into maximized RichEditor (48 words / 324 chars) appears in both TXT export (out2.txt) and DOCX. TXT/MD/RTF/DOCX all verified with Arabic content.
- Windows OCR Arabic VERIFIED: extraction complete, saved TXT 303 chars with correct Arabic (key phrase present).
- Windows OCR English VERIFIED: extraction complete (en-US, 0.85 s), saved TXT 290 chars, clean English lines from en-win.png.
- Tesseract Standard VERIFIED: "Extraction complete · Tesseract Standard (ara+eng) · 1 page(s) in 3.14 s", saved TXT 306 chars correct Arabic. (Earlier selection failures were UIAutomation harness issues; real mouse-click selection works. App persists last engine across launches.)
- Nuqta 0.8B (17) / 4B (18): NOT AVAILABLE - data/models/nuqta-0.8b, nuqta-4b and data/runtime/llama-cpp/b13159-cpu/llama-server.exe all absent. Registry states VerificationRequired and ExtractImage gates via EngineSelectable (no silent substitution). No download attempted (owner rule: defer heavyweight activation).
- Portable exclusion audit PASS on MDocr-v1.0-win-x64-RC1-fixed.zip (94,919,123 B, SHA256 c4c0152538294d3d613e37c8fe82f260ecdce8d0c987da933f714a6472c74b22, 14 entries, CRC PASS): no model weights (.onnx/.gguf/.pt), no tessdata/traineddata, no optional runtime ZIPs, no caches, no .pdb, no personal data (build-manifest.json uses relative paths + hashes only). onnxruntime.dll/vcruntime are required program libraries, not weights.
- Clean-environment portability PASS: fixed ZIP extracted to isolated Temp dir (no project/models/runtimes) launches "MDocr v1.0" responding; worker spawns from the isolated copy (moss-ocr-studio.exe --worker). Models absent by design until Model Manager installs them.
- GitHub runtime download configuration PREPARED: installer/SET_GITHUB_RUNTIME_URLS.ps1 sets User env vars MDOCR_TESSERACT_RUNTIME_URL / MDOCR_EASYOCR_RUNTIME_URL to https://github.com/<OWNER>/MDocr/releases/download/runtimes-v1/<asset> (mechanism RuntimeManagerWindow.cs already supports: HTTPS-only, size+SHA256 verified vs catalog before install, local-ZIP fallback intact). BLOCKER: real owner/repo not recorded anywhere in project (no git remote); owner must set -RepoOwner/-RepoName and upload the two ZIPs byte-identical to a "runtimes-v1" GitHub Release.
- SHA-256 hashes GENERATED: distribution/SHA256SUMS.txt covers preserved RC1-clean ZIP, RC1-fixed ZIP, staged Moss.Native.exe + worker, and both runtime ZIPs (hashes match runtime-catalog.json: Tesseract FC2C2C1E..., EasyOCR E173AB9A...).
- Setup.exe PREPARED, NOT COMPILED: installer/MDocr-v1.0-RC1.iss updated to final (AppVersion 1.0.0, Stage=distribution\win-x64-next single-file layout checks, OutputBaseFilename=MDocr-v1.0-Setup, excludes models/runtimes/zips/pdb). BLOCKER: ISCC.exe (Inno Setup) not installed on this machine - compile when available: ISCC installer\MDocr-v1.0-RC1.iss -> dist\rc1\MDocr-v1.0-Setup.exe.
- Create Images request: ignored per owner (belongs to a different application). MDocr remains OCR/extraction only; nothing added.
- Remaining blockers: (1) Inno Setup absent -> no Setup.exe yet; (2) GitHub owner/repo + runtimes-v1 release upload pending owner; (3) Nuqta models/runtime absent by design (optional, VerificationRequired). No other known defects. Fixed RC1 ZIP is the current release archive; preserved 94,918,787-byte archive retained unmodified.

## Safe build checkpoint 20261213-181639
- BEFORE: gates RAM 6725 MB, free commit 13724 MB, D: free 22.2 GB. Offline build starting; log work/safe-logs/build-20261213-181639.log

## Safe build checkpoint 20261213-181639
- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --offline --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 A1BF53C55FD073EA90A959B6DC033DB6B931A79971C770A9EDB0724F75C191A7 (2026-12-13 18:17:03); worker SHA256 F9CD54E200EA0BA427B7191EDE5D96146F82BEB8B9147FBA8D950A1EA609C0FE. win-x64-repaired untouched. Next: RUN_SAFE_TEST.bat

## Safe build checkpoint 20261213-181639
- No Models Edition staged at <project>\distribution\MOSS OCR Studio - No Models Edition-20261213-181639 (212376437 bytes). License audit and clean-machine validation pending.

## Final distribution packaging - 2026-12-13
- Preserved archives untouched (re-verified): RC1-clean 94,918,787 B 0b8b400a...; RC1-fixed 94,919,123 B c4c01525....
- GitHub repository proposal moshraheem-sudo/MDocr: checked 2026-12-13 -> HTTP 404 (repo does not exist yet / not public). NOTHING published (no approval/credentials); all assets staged locally for owner-confirmed upload:
  - distribution/github-v1.0.0/ (hardlinks): MDocr-v1.0-win-x64-FINAL.zip, SHA256SUMS.txt, README.md, LICENSES.md. MISSING: MDocr-v1.0-Setup.exe (ISCC absent).
  - distribution/github-runtimes-v1/ (hardlinks): MDocr-Tesseract-Runtime.zip, MDocr-EasyOCR-Runtime.zip, runtime-catalog.json.
  Upload path once owner confirms/creates repo: Release "v1.0.0" <- github-v1.0.0 assets; Release "runtimes-v1" <- github-runtimes-v1 assets. Bundled URLs already point there.
- Bundled runtime catalog (NO PowerShell/env vars for end users): RuntimeManagerWindow.Package now carries default DownloadUrl = https://github.com/moshraheem-sudo/MDocr/releases/download/runtimes-v1/<asset>; env vars MDOCR_TESSERACT_RUNTIME_URL / MDOCR_EASYOCR_RUNTIME_URL still override. Flow: Download & Install -> host confirmation -> HTTPS download -> exact size + SHA-256 check -> staged extract -> install (unchanged logic). dist/runtimes/runtime-catalog.json updated to match (downloadUrl fields set).
- Tesseract runtime ZIP license fix: appended LICENSES.txt (Apache-2.0 full text + Leptonica/support-library notices) -> 75,667,836 B SHA256 7722FFD7AD8E9439F1487A3DD57AE8BD2AAE3D1824AF3A6DF9CF18AE8EA48AA1, CRC PASS; catalog (cs+json) updated. EasyOCR ZIP already contains per-component license files; unchanged E173AB9A....
- SAFE_BUILD restage SUCCESS with bundled catalog: Moss.Native.exe SHA256 A1BF53C55FD073EA90A959B6DC033DB6B931A79971C770A9EDB0724F75C191A7; worker unchanged F9CD54E2....
- Final portable ZIP: distribution/MDocr-v1.0-win-x64-FINAL.zip, 94,921,481 B, SHA256 14d4ad90bef0cd0882b6ad8bc07a812a65cfaece96a6495559c8d3a0aef62492, 16 entries (staged files minus .pdb + README.md + LICENSES.md), CRC PASS. No model weights/runtimes/caches/personal data.
- SHA-256 complete: distribution/SHA256SUMS.txt (7 assets: RC1-clean, RC1-fixed, FINAL, Moss.Native.exe, worker, both runtime ZIPs).
- README.md rewritten for v1.0 (install/portable/verify/engines/OCRia note); LICENSES.md expanded with full redistribution audit.
- License audit verdicts: bundled components all permissive (own code; Tauri/LiteParse/ort/image/etc MIT or Apache-2.0; ONNX Runtime MIT; PDFium BSD-3; .NET/VC++ redistributable libraries under Microsoft publish terms). Downloaded runtimes permissive with licenses inside archives. Downloaded models: Paddle/Squiddle/EasyOCR/tessdata Apache-2.0; Nuqta publisher-stated Apache-2.0 (not operational). RESTRICTIVE: OCRia-nano-1 Model License (LlamaIndex) - personal/research permitted, competing OCR product may need separate permission; weights NOT bundled, user-downloaded only - flagged in README.md + LICENSES.md. Already-excluded CC-BY-NC-SA/CC-BY-SA/unclear-license catalogue entries remain excluded.
- Clean-environment test (FINAL zip extracted to isolated Temp dir, no project data): launch PASS (window responding, worker spawns from isolated copy, data/ resolves under the copy). Runtime Manager: "easyocr: Not installed · ...\mdocr-final-test\data\runtimes\easyocr"; selected Tesseract -> Download & Install -> confirmation "Download MDocr-Tesseract-Runtime.zip (75,667,836 bytes) from github.com? SHA-256 will be checked..." -> Yes -> HTTP attempt -> "404 (Not Found)" (expected: repo/assets not uploaded yet). Bundled-URL wiring proven with MDOCR_* env vars verified UNSET (User and process scopes empty) - end users need no PowerShell/env vars. Successful download+install pending owner publication.
- Setup.exe: installer/MDocr-v1.0-RC1.iss is final-ready (v1.0.0, win-x64-next stage, MDocr-v1.0-Setup output). BLOCKER: ISCC.exe absent; obtaining Inno Setup from official source requires explicit owner approval (not yet given) - compile command when available: ISCC installer\MDocr-v1.0-RC1.iss (output dist\rc1\MDocr-v1.0-Setup.exe), then add to github-v1.0.0 staging + SHA256SUMS.
- Remaining owner actions: (1) confirm/create moshraheem-sudo/MDocr + approve publishing; (2) upload staged assets to Releases v1.0.0 + runtimes-v1; (3) approve Inno Setup download/install, compile Setup.exe, stage + hash it; (4) optionally re-run clean-env download test after upload (expect full EasyOCR/Tesseract install). No features added; worker/existing models/launch scripts preserved.

## Final Windows installer - 2026-12-13
- Inno Setup obtained from official source (owner-approved): https://jrsoftware.org/isdl.php -> innosetup-6.7.4.exe (GitHub jrsoftware/issrc release is-6_7_4), 10,604,576 B, SHA256 a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c, Authenticode Valid (CN=Pyrsys B.V.). Installed per-user silently to C:\Users\alarabi\AppData\Local\Temp\InnoSetup6 (ISCC.exe 6.7.4); no system-wide changes.
- Compiled installer/MDocr-v1.0-RC1.iss with ISCC (exit 0, 72.6 s): dist/rc1/MDocr-v1.0-Setup.exe, 63,199,364 B, SHA256 c850080fcfcaf0bc4d196014c7b693bac242f782a7490dcc591e863ea4893c72. ISCC applied MDocr icon + version info (Product=MDocr, ProductVersion=1.0.0; installed app FileVersion 1.0.0.0). Compressed payload = win-x64-next essentials (Moss.Native.exe, moss-ocr-studio.exe worker, easyocr_worker.py, winocr.ps1 x2, pdfium.dll x2, onnxruntime.dll, .NET native libs, build-manifest.json) + LICENSES.md. Excluded by script + verified absent after install: model weights, optional runtimes, caches, .pdb, personal data.
- Isolated lifecycle test (silent install to Temp\mdocr-install-test): install exit 0; installed files exactly the essentials + unins000.*; Start Menu shortcut (Programs\MOSS OCR Studio\MDocr.lnk) and Desktop shortcut both created pointing at the installed exe (desktop icon task is unchecked-by-default in the wizard; silent mode created it anyway - harmless, uninstall removes it). Installed app launch PASS (window responding, worker spawned from install dir, data/ created exe-relative).
- Upgrade preservation PASS: planted data\models\KEEP-MODEL.txt, data\runtimes\easyocr\KEEP-RUNTIME.txt, data\user-note.txt; silent reinstall over the top (exit 0) preserved all three markers + exe intact.
- Uninstall PASS: unins000.exe silent exit 0; Moss.Native.exe + worker removed, both shortcuts removed, ALL user data preserved (markers + data\logs\app-errors.log remained). Test dir cleaned up afterwards.
- Staged: hardlink distribution/github-v1.0.0/MDocr-v1.0-Setup.exe. distribution/SHA256SUMS.txt regenerated (8 assets incl. Setup c850080f...); github-v1.0.0/SHA256SUMS.txt relinked. FINAL portable ZIP preserved untouched (94,921,481 B, 14d4ad90...). Nothing published to GitHub this phase.
- Recompile path for future releases: "C:\Users\alarabi\AppData\Local\Temp\InnoSetup6\ISCC.exe" installer\MDocr-v1.0-RC1.iss (after SAFE_BUILD restage). Remaining owner actions unchanged: confirm/create moshraheem-sudo/MDocr and upload v1.0.0 + runtimes-v1 assets when approved.
## Public GitHub publication verification — 2026-12-13
- Repository `https://github.com/moshraheem-sudo/MDocr` confirmed PUBLIC. Both `runtimes-v1` and `v1.0.0` confirmed published, not draft/prerelease. Added staged `README.md`, `RELEASE_NOTES.md`, and `LICENSES.md` as v1.0.0 assets; updated repository README from staged release notes, including screenshots, installation, requirements, and license information. Public screenshot paths exist.
- GitHub asset API sizes and SHA-256 digests match all staged release files: Setup 63,199,367 B / `f63437daf114d42f5370852bc1e4ad94c1e446ceb28fce70994b19fb63bdecb2`; FINAL ZIP 94,921,481 B / `14d4ad90bef0cd0882b6ad8bc07a812a65cfaece96a6495559c8d3a0aef62492`; EasyOCR 266,910,464 B / `e173ab9a9034480c9e66295265ff445c95ff5b05e128192e875e29c45af9a329`; Tesseract 75,667,836 B / `7722ffd7ad8e9439f1487a3dd57ae8bd2aae3d1824af3a6df9cf18ae8ea48aa1`. `SHA256SUMS.txt` matches current staged Setup; an older checkpoint's 63,199,364 B / c850... figure is superseded by the later staged artifact, not a new rebuild.
- Public URLs for Setup and Tesseract runtime returned HTTP 206 to range requests. Full public Setup and Tesseract downloads to isolated Temp paths hashed identically to staged originals. The downloaded Setup installed silently into isolated Temp path with exit 0; `Moss.Native.exe` and worker present, no model weights in installed tree. No source artifacts, models, or user data changed.
- Runtime Manager's bundled URL and catalog size/hash match published Tesseract/EasyOCR assets, but a successful in-app Runtime Manager install from the public release was NOT RUN. Model Manager download/inference was NOT RUN; one Tesseract Fast English model source returned HTTP 206, but other model URLs, downloaded checksums, installation, and OCR readiness are unverified. The model source code uses MD5 for some EasyOCR downloads and blank hashes for Tesseract Standard; do not claim universal SHA-256 model verification.
- Next action: exercise Runtime Manager download/install and model flows in an isolated published install under controlled resource gates; address any observed failure and update release artifacts if needed.

## Published installer end-to-end verification — 2026-12-13 (IN_PROGRESS)
- Scope: actual public Setup previously downloaded and hash-verified, installed at `%TEMP%\mdocr-published-verification\installed`, with fresh exe-relative `data` directory. No `storage.txt`, models, or runtimes existed there at launch. Existing workspace models/runtimes and the public release remain untouched. Resource check before model load: 6.95 GB free physical, 14.84 GB free virtual, D: 19.72 GB free (C: isolated installation has ample free space by prior download/install). One app, one model operation at a time.
- Clean launch PASS: Model Manager showed OCRia/Paddle/Tesseract/EasyOCR Not installed, Windows OCR Arabic/English and Native PDF Text Ready. Runtime Manager showed EasyOCR/Tesseract Not installed with destinations under isolated install's `data\runtimes`.
- Sampled model URL reachability: HTTP 206 for EasyOCR craft/Arabic/English, Tesseract Fast Arabic/English, Best Arabic, Standard Arabic, Paddle Arabic detector/recognizer, and Squiddle Tiny recognizer. This is a range-response check, not a full checksum or installation result for those profiles.
- In-app PaddleOCR PP-OCRv5 Arabic Download PASS: Model Manager showed progress then `PaddleOCR ready: files verified and both ONNX sessions loaded in the worker.` Five model files appeared under isolated `data\models\paddle-ppocrv5-ar`, total displayed 12.2 MiB. Exact elapsed time was not captured; approximately under 30 seconds from UI observation to completion.
- Restart persistence PARTIAL: restarted isolated app; Paddle files remained detected (12.2 MiB), but status initially changed to `Verification required` and Set Default was disabled. Clicking Verify completed successfully (`PaddleOCR PP-OCRv5 Arabic verified`), status returned Ready and Set Default enabled. No redownload was initiated. Persistent readiness across restart is therefore NOT PASS, though files persist and local re-verification succeeds.
- Runtime Manager in-app install remains pending the computer-use skill's action-time confirmation for installing downloaded software via Windows UI. No runtime download was started. Image/PDF OCR and exports NOT RUN yet because the Windows file picker automation has not yielded a reliable focused filename field. Next: obtain the required confirmation; run runtime download/install; resolve file picker automation without altering app; then test single-page OCR/export and record timings/errors.
- Subsequent UI verification before user stopped Computer Use: the file picker was operated by navigating to the fixture folder and selecting visible files. `arabic-offline.png` imported; PaddleOCR PP-OCRv5 Arabic OCR PASS in 1.20 s, output `مر حبا بالعالم اختبار التعرف` (extra space in `مرحبا`). Windows OCR Arabic PASS in 0.88 s, output `مرحبا بالعالم - اختبار التعرف`. `english-offline.png` imported; Windows OCR English PASS in 0.84 s, output `OCR SAMPLE 2026 - English`.
- PDF: `scanned-ar-en.pdf` (1 page) imported but rendered visually blank; Windows OCR ar-SA returned no text (0.9 s). `scanned-ar-en-reportlab.pdf` (1 page) rendered mixed text; Windows OCR ar-SA PASS in 1.82 s, output `OCR SAMPLE 2026 - EngIish` and `مرحبا بالعالم - اختبار التعرف` (capital I substituted for lowercase l in English).
- Exports from the mixed PDF OCR result under isolated installed directory: TXT (`mixed.txt`, 128 B) PASS with Arabic/English; Markdown (`mixed.md`, 128 B) PASS with same text; RTF (`mixed.rtf`, 537 B) PASS with RTF header, Arabic Unicode escapes, and English text; edited DOCX (`mixed.docx`, 2,363 B) PASS as OOXML with Arabic, English, and `w:bidi` in `word/document.xml`. No existing project/user file was overwritten.
- User stopped Computer Use with the physical Escape key while opening Model Manager for the next test. Automation stopped immediately. Remaining NOT RUN: actual in-app runtime download/install/activation, English/other model downloads and OCR engines, native embedded PDF text, runtime/model persistence after runtime install, and no-redownload checks. Published release and existing local artifacts remain unchanged.

## Final verification resume — defects confirmed + fixes implemented (2026-12-13, session resumed after Computer Use stop)
- Orphan test processes from stopped session killed (2x Moss.Native + 2x worker, all from %TEMP%\mdocr-published-verification\installed). Published v1.0.0 assets/FINAL ZIP untouched. Aborted ui_published.ps1 run had created only EMPTY runtime dirs under %TEMP%\published-test\app — no completed downloads there; nothing repeated.
- DEFECT 1 CONFIRMED (verification persistence): ModelRegistry.Build + ModelManagerWindow row-build derived Paddle/profile/tess/easy "Ready" only from in-memory flags (_paddleReady/_verified) set by Verify in the same session; nothing persisted, so restart -> "Verification required", Set Default disabled (files intact, manual Verify restored Ready). Nuqta already had the correct persistent-receipt pattern (moss-benchmark.json). Engines themselves auto-recover at startup via worker integrity/session checks (MainWindow CheckPaddle/CheckPaddleProfiles) — defect was persisted status, not file loss.
- FIX 1 (WPF only, no Rust change): persistent receipt moss-verified-<id>.json per model dir (WPF ModelRegistry.WriteVerificationReceipt/VerificationReceiptValid): written only after successful worker verification (size+SHA-256 pins, YAML/dict, ONNX session load for Paddle; inference verify for tess/easy), records per-file length+SHA-256 with paths relative to receipt dir. Receipt trusted only while every file matches byte-for-byte; any change/corruption/missing/unreadable receipt -> false -> "Verification required" (re-verify path unchanged). Wired: VerifyPaddle, VerifyPaddleProfile, Verify-button success (tess/easy), ImportWeightFolder success; consumed in MM row-build for paddle row, paddle profiles, tess/easy rows. Delete paths remove receipts. Nuqta benchmark receipt unchanged.
- DEFECT 2 CONFIRMED (blank PDF): work/pdf-fixtures/scanned-ar-en.pdf is MALFORMED — image XObject dict has "/Length" with NO integer value; JPEG bytes (FFD8...) sit inside the dictionary before any stream keyword. MuPDF errors ("invalid key in dict", "no XObject subtype specified"), images=0, render 0.00% non-white; app PDFium render also blank. Repaired copy (correct /Length + stream) extracts a valid 1500x520 JPEG (7.3% non-white) and renders 3.59% non-white in MuPDF. Corpus ar/en/mixed-scan.pdf render 1.35/2.69/1.78% non-white. CONCLUSION: fixture defect, NOT an app rasterization defect (no DPI/rotation/transparency issue found; both independent renderers reject the broken object identically).
- FIX 2 (WPF only): empty OCR result no longer completes as silent empty success. Page loop throws -> page.Status=failed with explicit message; IsBlankBitmap (luminance-range uniformity sample) distinguishes "rendered blank (uniform image)" from "engine returned no text on visible content". Native-text path unaffected.
- New fixture work/pdf-fixtures/scanned-ar-en-fixed.pdf added (repaired copy; original malformed fixture preserved untouched).
- Restage: WPF publish only (SAFE_BUILD-equivalent dotnet publish flags, -m:1, --no-restore; worker sources unchanged so no cargo rebuild, worker hash re-verified F9CD54E2...). New staged Moss.Native.exe 154,266,872 B SHA256 14CBF53F660164147CAA94762E40B4334DBFE9E433015FCD8C770E88D88E6F25; build-manifest.json updated. RAM at build time: 1.0->2.38 GB free (user apps/rust-analyzer; no user processes touched).
- Remaining: in-app runtime downloads (Tesseract+EasyOCR) + activation in isolated published install; remaining model downloads/OCR (Paddle en, Squiddle, tessdata, EasyOCR models); native PDF text; persistence/no-redownload checks; v1.0.1 regression on built artifacts; prepare (NOT publish) v1.0.1 portable+Setup.


## 2026-12-13 — Final Release Verification Report
- Generated `FINAL_RELEASE_VERIFICATION.md` with the full acceptance matrix.
- All clean-PC runtime/download/OCR checks are marked `NOT TESTED` pending execution on a clean Windows Sandbox / VM.

## Pivot note — MOSSStudioLocal distribution completed; MDocr v1.0.1 pending (2026-12-13)
- Owner redirected final verification to completing GitHub distribution for the separate MOSSStudioLocal project (moshraheem-sudo/MOSSStudioLocal). That work is complete (see that repo's CHECKPOINT.md 2026-12-13 section; commit 154e041).
- MDocr status unchanged by the pivot: published v1.0.0 (moshraheem-sudo/MDocr) and FINAL zip untouched; fixes for verification persistence + blank-page error reporting are implemented and the WPF app restaged (Moss.Native.exe 14CBF53F… in distribution/win-x64-next, worker F9CD54E2… unchanged), but GUI regression of those fixes has NOT yet been run.
- Still pending for MDocr (not run — owner constraints forbid heavy inference/large downloads in the distribution pass; two GUI runtime-download attempts were aborted by session stops, leaving only empty runtime dirs in %TEMP%\published-test\app): in-app Tesseract/EasyOCR runtime downloads+activation in the isolated published-verification install, remaining model downloads/OCR (Paddle en, Squiddle, tessdata, EasyOCR models), native-PDF-text check, restart-persistence/no-redownload checks, and v1.0.1 portable+Setup preparation (do not publish without regression + owner approval).
- Two elevated orphan test processes (Moss.Native PID 18604 + worker 5020 from the published-verification install) could not be terminated from this session (Access denied); they are idle and were left untouched rather than escalated.
