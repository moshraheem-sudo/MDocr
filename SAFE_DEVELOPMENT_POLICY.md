# Safe Development Policy — MOSS OCR Studio (2026-12-12)

Applies to all future build/test work. The owner authorized conditional staged resumption on 2026-12-13; see the latest section of `SYSTEM_STABILITY_REPORT.md`. Historical crashes and recent Wi-Fi resets still require a fresh go/no-go check before each step.

## Hard rules

- **One thing at a time:** one build, one model load/inference engine, one
  download/installation at any moment. No parallel agents building.
- **Builds:** Cargo with `-j 1`; .NET with limited parallelism
  (`dotnet build -m:1` or equivalent). No clean rebuilds; keep caches.
- **Inference:** CPU only; ONNX intra-op threads ≤ 2 (PaddleOCR helper now
  statically capped at 2 via `MOSS_ORT_THREADS` clamp 1–2 in
  `src-tauri/src/paddle.rs` — **edit made 2026-12-12, not yet built/verified**).
  OCRia thread usage is inside the liteparse library and is not capped by
  project code — treat as unverified under Safe Mode until checked.
- **Models load on demand only**, never at startup, never preloaded.
  One neural engine resident at a time; release before switching engines.
  Compare Engines already runs engines sequentially (`CompareEngines`
  foreach/await in `MainWindow.xaml.cs`) — keep it that way.
- **Page-by-page** processing with bounded queues; no rendering hundreds of
  pages into memory. Native PDF `text_pages` path may return a page map
  (it is lightweight text, measured 200 pages ≈ 0.075 s previously) but
  display/progress updates must be incremental.
- **No** PyTorch/CUDA/GPU runtime installs. EasyOCR stays optional/deferred.

## Resource gates (check before every build, model load, benchmark)

Pause new work when any holds:

- Available physical RAM < max(2 GB, 20% of installed) → on this machine
  (15.9 GB): **< 3.2 GB free**.
- Committed memory approaching its limit (free virtual < 4 GB).
- Free space on the working drive < 10 GB (C: currently 10.9 GB — treat C:
  as no-build zone; build artefacts stay on D:).
- A worker has crashed twice, or any system error/hang appears.

On a gate breach: stop scheduling, cancel the affected project operation
only, preserve completed pages/results, update `CHECKPOINT.md`, record in
`RECOVERY_LOG.md`, and stop — do not retry in a loop.

## Owner-authorized local verification rule — 2026-12-13

The owner authorized continued controlled local development after the successful incremental WPF build and launch smoke test. An isolated Wi-Fi NDIS 10400 reset is a warning to record, not an automatic permanent blocker for offline local work. Keep builds offline, one operation at a time, with .NET `-m:1`, Cargo `-j 1 --offline --locked`, lazy single-engine inference and the resource gates above.

Stop the affected operation for a new BugCheck 1001, Kernel-Power 41, unexpected shutdown 6008, system hang, unsafe temperature or thermal throttling, a disk failure/error, a worker crashing twice, or a RAM/virtual/disk gate breach. For a network-dependent operation, stop when repeated connectivity failures or adapter resets interrupt transfers or integrity verification. Pause and reassess if resets cluster with other system errors. Log isolated resets with timestamps and continue offline local verification when other gates pass. No driver or network setting change is implied.

## Test ladder (never skip a level, one engine at a time)

L1 one small image → L2 one scanned PDF page → L3 five pages → L4 ten pages
→ L5 twenty-five pages → larger only with explicit user approval.
200-page and multi-engine benchmarks are deferred until stability is proven.

## Checkpoints

Before any resource-intensive step: save source state, update
`CHECKPOINT.md` (write temp file, then rename over), note the operation
about to start and the last working distribution path. After success,
update again with measured evidence only — never fabricated results.

## Never do

No driver/BIOS/pagefile/antivirus/security-setting changes, no Windows
restart, no terminating unrelated or other agents' processes, no silently
substituting engines, no claiming "Ready" without a real inference check.
