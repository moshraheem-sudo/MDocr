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
C:\Users\alarabi\.cargo, which has NO liteparse (verified: absent from its
registry src and cache). `cargo build --offline --locked` therefore failed
"no matching package named liteparse", exit 101.
Exact previous environment (from src-tauri/target/release/deps/liteparse-*.d
of the last successful build): CARGO_HOME =
D:\App Window\MOSS OCR Studio\.cache\cargo, CARGO_TARGET_DIR unset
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
IN_PROGRESS 2026-12-12. Prior WPF hashes match. Backup D:\App Window\MOSS OCR Studio\work\backups\viewer-20261212214246. Implement viewport rendering and model table in the three backed-up WPF files. Static review only.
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
IN_PROGRESS lightweight catalog, session-safe OCR and no-model staging. Static changes only. Recovery snapshot D:\App Window\MOSS OCR Studio\work\backups\light-20261212215836.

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
