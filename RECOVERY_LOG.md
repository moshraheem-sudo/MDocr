# Recovery log

## 2026-12-12 — Interrupted sessions and safe recovery

Timeline reconstructed from file timestamps + Windows event logs
(see `SYSTEM_STABILITY_REPORT.md`):

- **15:16** — Last known working standalone distribution staged:
  `distribution/win-x64-repaired/` (Moss.Native.exe, moss-ocr-studio.exe
  worker, pdfium.dll, winocr.ps1). Preserved untouched since.
- **17:26–17:38** — PaddleOCR helper-process isolation implemented in
  `src-tauri/src/paddle.rs` / `main.rs` (`--paddle-worker` child of the
  worker, persistent sessions, UTF-8 JSON-lines IPC); Rust worker built
  successfully (17:38). An alternating Paddle→OCRia→Paddle sequence
  through one worker process succeeded earlier that session (console
  mojibake only; JSON payloads intact). No ONNX conflict after isolation
  in that test.
- **17:57:31 / 17:58:34** — Windows bugcheck `0x139` param1=0x3 (1st crash).
- **18:05–18:06** — WPF source changes for search fix, expanded
  RichTextBox editor, structured `PageExtraction` pages with PAGE 001
  separators, progressive per-page callbacks, detailed progress, retry
  failed pages, DOCX export. `dotnet build -c Release` succeeded
  (0 errors, 1 warning), output DLL 18:06. **Not** staged to any
  distribution and **not** UI-verified.
- **18:07–18:09** — Tesseract portable runtime extracted (UB Mannheim
  5.4.0.20240606 NSIS payload via 7-Zip) into `data/tools/tesseract/`
  (202 MB) with `tessdata_fast` (ara 1.4 MB) and `tessdata_best`
  (ara 13 MB) from the official tesseract-ocr tessdata repos.
  `tesseract.exe --version` / `--list-langs` ran successfully.
  A scoring script then failed on a ground-truth indexing bug
  (`gt["ar"]` is a list of per-page line lists) **before** any CER was
  produced — Tesseract inference quality is therefore unmeasured.
- **18:16:07 / 18:16:50** — Second bugcheck `0x139` param1=0x3.
- **18:16+** — Machine rebooted; user issued Safe Recovery instruction.
  This session: read-only investigation only (event logs, processes,
  resources, file inventory). No builds/inference/downloads. No project
  processes were running; nothing was terminated. No models were
  deleted, moved, or re-downloaded.

## Static (non-executable) changes made during recovery

- `src-tauri/src/paddle.rs`: ONNX thread cap 8 → ≤2 (env
  `MOSS_ORT_THREADS` clamped 1–2). **Unbuilt — unverified.**
- Added `SYSTEM_STABILITY_REPORT.md`, `SAFE_DEVELOPMENT_POLICY.md`,
  `RECOVERY_LOG.md`, `data/safe-mode.json`; updated
  `ENGINE_INVENTORY.md` and `CHECKPOINT.md`.

## Status carried forward (unverified items, do not claim as done)

1. WPF 18:06 build: compiles, but expanded-editor/progressive/DOCX UI
   behaviour has never been exercised in the running app.
2. Tesseract: runtime + data present on disk; **not integrated** into
   WPF or Model Manager; no inference test completed.
3. PaddleOCR thread-cap edit: not compiled.
4. EasyOCR / RapidOCR: absent / not integrated (deferred per policy).

## Next executable task (only after stability blocker cleared)

1. Analyse `C:\WINDOWS\MEMORY.DMP` elevated (`!analyze -v`) for the
   `0x139` param1=0x3 crashes; run vendor memory/disk diagnostics.
2. `dotnet build -c Release -m:1` (WPF) and `cargo build --release -j 1`
   (worker thread-cap) — one at a time, resources checked first.
3. Level-1 test: one small Arabic image, one engine (PaddleOCR first),
   then record CER/time/RAM before any further engine or level.

## 2026-12-12 — Elevated crash-dump diagnosis (approved, read-only)

- WinDbg 1.2612.1001.0 was already installed (no download needed); its
  amd64 cdb/kd were copied to <windbg-install> because WindowsApps blocks
  direct execution. Symbols cached in <symbol-cache>. Logs in work/diag/.
- MEMORY.DMP does not exist (Automatic dump type); both 2026-12-12 crashes
  were analysed from minidumps with cdb !analyze -v. Identical bucket:
  0x139_3_CORRUPT_LIST_ENTRY_vwififlt (FilterSendNetBufferListsCompleteLegacy
  freeing a cloned NBL; NDIS pool free detected list corruption).
- Historical WER signatures: 8 BlueScreens (0x139x6, 0xAx1, 0x1000009fx1)
  vs 7 LiveKernelEvents (0x15E BUGCODE_NDIS_DRIVER_LIVE_DUMP x5 - corrected
  from earlier mislabel - and 0x144 x2). Live dumps are not crashes.
- Moss.Native.exe APPCRASH: unhandled .NET exception e0434352 in
  KERNELBASE offset 0x25369 - product bug, unrelated to kernel crashes.
- Storage counters: 0 read errors on both disks. No OCR/build/install
  performed; Stage 3 still requires explicit approval.

## 2026-12-12 — Controlled recovery Stages 1-3 (static only)

### Stage 1 corrected network plan (no changes made)
- Intel Wireless-AC 7260 is discontinued; installed 18.33.17.1 is the final
  Intel driver (package 21.10.1). Previous report's "update the driver"
  recommendation is superseded: no unofficial/random drivers. OEM
  alternatives only, if any exist (none identified; Dell-era 7260 support
  ended years ago).
- Observed state (2026-12-12): physical Wi-Fi Up (agent connectivity rides
  it - not touched); two "Microsoft Wi-Fi Direct Virtual Adapter" instances
  present, both Disconnected; legacy hosted network Mode=Allowed but Status
  "Not available" (not operating); Mobile Hotspot service (icssvc) Stopped;
  Ethernet Intel I217-LM Disconnected. vwififlt.sys is an inbox filter bound
  in the physical adapter's stack, so its send-complete path is exercised by
  ordinary Wi-Fi traffic, not only by hotspot use.
- Reversible isolation options (ALL need explicit approval, none taken):
  (a) set legacy hosted network to Disallow (netsh wlan set hostednetwork
  mode=disallow) - hotspot already off, low value;
  (b) disable the two Wi-Fi Direct virtual adapters (re-enablable) - partial
  isolation only, filter remains on physical adapter;
  (c) wired Ethernet for dev/testing + disable Wi-Fi during OCR runs -
  strongest isolation, but must not cut the agent's own connection;
  (d) accept Wi-Fi risk under Safe Mode (one engine/one page, minidumps
  retained automatically if a crash recurs - new dump would confirm bucket).

### Stage 2 Moss.Native.exe faults - actual .NET exceptions retrieved
From Application log (.NET Runtime Id 1026), distribution builds
win-x64-current / win-x64-final-20261212, 2026-12-12 12:44-12:45:
1. 12:45:29 XamlParseException: Margin 'Auto,0,0,0' invalid (a Thickness
   cannot be Auto). Current XAML/CS contain no Margin="Auto..." (grep
   clean, incl. .bak files) - defect was in that intermediate build and is
   already absent from source; must be re-verified at next build/launch.
2. 12:44:18 / 12:45:00 / 12:45:15 DllNotFoundException at
   WindowsBase HwndSubclass.SetWindowLongPtrWndProc (KERNELBASE bucket
   e0434352/c000041d in WER). No DLL name in the event; same build reached
   XAML parsing in the next launch, consistent with an automated-launch
   environment artifact rather than a persistent product defect. Not
   conclusively root-caused; future occurrences will now be captured (next).
Fix applied (static, unbuilt): App.xaml.cs global handlers - Dispatcher
UnhandledException (log + friendly dialog + Handled), AppDomain
UnhandledException (log), TaskScheduler.UnobservedTaskException (log +
SetObserved). Full stack traces to data/logs/app-errors.log via
App.LogError. Nothing silently swallowed. MainWindow has many async-void
handlers, which is exactly what these handlers now cover.

### Stage 3 static verification (grep-level, no build/run)
Paddle helper isolation (main.rs --paddle-worker, 6 refs) + thread cap
(paddle.rs:143-144, <=2) present; RichTextBox editor XAML present;
search prev/next/count present; progressive onPage callbacks present
(ExtractPdfPages/OcrPages/EmitPages/PageArrived); PAGE D3 separators;
RetryFailed button+handler; DOCX ExportDocx/SaveDocx; Tesseract
tesseract.exe + tessdata_fast/best ara.traineddata all present on disk.
Stage 4 (builds/OCR) NOT started - awaiting approval of prerequisites.

## Update — 2026-12-12 final recovery §5: Moss.Native.exe 0xe0434352 investigation (static)

Actual exception details retrieved from .NET Runtime event 1026
(Application log, 2026-12-12 12:44–12:45, three terminations):

1. `System.Windows.Markup.XamlParseException` — setting
   `FrameworkElement.Margin` threw (inner: ArgumentException). This defect
   existed only in the old distribution XAML; `grep` confirms no
   `Margin="Auto,…"` remains in current source. Fixed before this turn.
2. `System.DllNotFoundException: Dll was not found.` at
   `MS.Internal.WindowsBase.NativeMethodsSetLastError.SetWindowLongPtrWndProc`
   — a WPF-internal P/Invoke (user32 window-subclass path), NOT code in this
   project: grep finds no `DllImport`/`HwndSource` usage in Moss.Native.
   Three events at 12:44–12:45 coincide with automated launches, so an
   automation-host artifact remains the leading hypothesis, but it is NOT
   conclusively proven. KERNELBASE.dll is the WER fault bucket, not a proven
   root cause.

Static mitigations applied (unbuilt, unverifiable until the network
prerequisite is resolved and a build is approved):
- `App.xaml.cs`: startup context logged first (process bits + version);
  existing Dispatcher/AppDomain/UnobservedTask handlers retained; the main
  window is now created explicitly inside try/catch (StartupUri removed from
  App.xaml) — construction failures are logged with full stack traces to
  `data/logs/app-errors.log` and shown as a recoverable error dialog instead
  of an unhandled 0xe0434352 termination.
- `Moss.Native.csproj`: explicit `<PlatformTarget>x64</PlatformTarget>`
  (matches the win-x64 RID; removes any 32-bit P/Invoke-variant ambiguity).

No process was launched to test this. First approved build must include a
launch smoke test and a check that `data/logs/app-errors.log` records the
startup line.
# 2026-12-13 14:41 — Staged recovery stop

Owner authorized controlled staged testing. Offline incremental WPF build passed (0 errors, 6.50 s). A separate Debug WPF process was launched briefly and stopped; no OCR ran. New Intel Wireless-AC 7260 NDIS 10400 resets occurred at 14:41:22 and 14:41:30, with WLAN AutoConfig 4003 at 14:41:25. No BugCheck or Kernel-Power 41. Numeric RAM/virtual/D: gates passed. The network resets meet the explicit Safe Mode stop rule, so no further executable or packaging steps were scheduled. Build/app causation is unproven because resets followed the smoke process. Existing PID 5292 and previous working distributions were not touched.
