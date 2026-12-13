# System stability report — 2026-12-12 (recovery investigation)

Scope: read-only investigation after two unexpected restarts during the
interrupted development sessions. No builds, inference, downloads, or driver
changes were performed for this report. No project process was terminated.

## Evidence (Windows System log, last 4 days queried 2026-12-12 evening)

| Time | Event | Detail |
| --- | --- | --- |
| 2026-12-11 15:01:40 | Kernel-Power 41 + EventLog 6008 | Unexpected shutdown; **no** BugCheck 1001 after it. KP41 fields: BugcheckCode=0, SleepInProgress=4. |
| 2026-12-12 17:57:31 | Kernel-Power 41 + 6008 | Unexpected shutdown (previous shutdown 17:42:46 unexpected). |
| 2026-12-12 17:58:34 | BugCheck 1001 (WER-SystemErrorReporting) | **0x00000139** (`KERNEL_SECURITY_CHECK_FAILURE`), params `(0x3, 0xfffff58bbe847b20, 0xfffff58bbe847a78, 0x0)`. Report Id `f6ad85ba-30ed-4e77-ab8b-dc6757dfe641`. Dump: `C:\WINDOWS\MEMORY.DMP`. |
| 2026-12-12 18:16:07 | Kernel-Power 41 + 6008 | Unexpected shutdown (previous shutdown 17:57:39 unexpected). |
| 2026-12-12 18:16:50 | BugCheck 1001 | **0x00000139**, params `(0x3, 0xffffae88f962fb20, 0xffffae88f962fa78, 0x0)`. Report Id `187e889d-3b58-4b1e-b84d-58371b1976f4`. Dump: `C:\WINDOWS\MEMORY.DMP`. |

- WHEA-Logger (provider-filtered query): **no events** in the last 4 days.
- Resource-Exhaustion-Detector 2004: **no events** in the last 4 days.
- `C:\WINDOWS\Minidump` listing: access denied from this session.
  `C:\WINDOWS\MEMORY.DMP`: reported saved by BugCheck events, but not readable
  from this (non-elevated) session. **No dump analysis was performed**; the
  failing driver/component is therefore **unknown**.
- Application log (recent): only unrelated SPP/CAPI2 noise; nothing pointing
  at MOSS OCR Studio, ONNX, or Rust workers.

## Machine / resources at investigation time

- CPU: Intel Core i7-4910MQ @ 2.90 GHz, 8 logical processors (2014 laptop CPU).
- RAM: 15.9 GB total, 8.19 GB free; virtual 25.4 GB total, 16.9 GB free.
- Disks free: C: 10.9 GB (low), D: 37 GB, G: 40.2 GB.
- Processes: **no** cargo/rustc/dotnet/python/moss/tesseract/ONNX processes
  running; no orphaned project workers found. Top RAM users were browsers/chat
  apps (≤ ~440 MB each).
- Temperatures: not available through the read-only queries used; not measured.

## Interpretation (evidence-bound)

- The two 2026-12-12 restarts were real kernel bugchecks `0x139` with
  parameter 1 = `0x3` both times, ~19 minutes apart, during a heavy
  development session (parallel-ish build/download/inference activity).
  `0x139` means the kernel detected corruption of a security-critical
  structure (e.g. a stack cookie / list entry) and failed closed; it does
  **not** by itself identify which driver or component was corrupted.
- The 2026-12-11 15:01 Kernel-Power 41 has no matching BugCheck 1001 and may
  be a different failure class (e.g. power loss / hang). Not conflated here.
- There is **no evidence** that ONNX Runtime, a specific driver, RAM failure,
  or overheating caused the bugchecks. Equally, the recurrence of the
  identical stop code twice in one session is an unresolved critical
  instability signal.
- Contributing risk factors observed (not proven causes): full-parallelism
  builds and multi-engine inference in the interrupted sessions, ONNX thread
  cap of 8 in the PaddleOCR helper (now statically capped to 2, unbuilt),
  low free space on C: (10.9 GB).

## Stage 1 diagnosis update — 2026-12-12 (later session, read-only)

Non-destructive queries only. No debugger was run, nothing installed, no
system modification, no OCR/build executed.

### Debugger availability: NONE installed

- `C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\{windbg,cdb,kd,dumpchk}.exe` — all absent.
- No WinDbg/Debugging Appx package; no `windbg.exe` in WindowsApps;
  depth-limited search of Windows Kits / WindowsApps found no debugger.
- Session is **not elevated** (`IsAdmin=False`), so `!analyze -v` could not
  have run even if a debugger existed.
- **Approval needed** (not requested implicitly): install Microsoft WinDbg
  (Microsoft Store) or the Windows SDK Debugging Tools, run elevated,
  symbols redirected to D: (`cdb -y srv*<symbol-cache>*https://msdl.microsoft.com/download/symbols -z <dump> -c "!analyze -v; q"`).

### Dump availability (non-elevated view)

- `C:\WINDOWS\MEMORY.DMP`: `Test-Path` = False from this session. CrashControl
  is `CrashDumpEnabled=7` (Automatic), DumpFile=`C:\WINDOWS\MEMORY.DMP`,
  Overwrite=1 — so either the automatic/kernel dump was demoted or removed,
  or the file exists but is not stat-able without elevation. **Unresolved
  without elevation; contents not accessed.**
- `C:\WINDOWS\Minidump` and `C:\WINDOWS\LiveKernelReports`: exist, access denied.
- WER archive folders for both 2026-12-12 crashes exist
  (`Kernel_139_b315b2d4…` 17:58:44, `Kernel_139_ee304a70…` 18:17:13) but
  their contents are permission-denied without elevation.
- Therefore **BUGCHECK_CODE / FAILURE_BUCKET_ID / MODULE_NAME / IMAGE_NAME /
  PROCESS_NAME / STACK_TEXT are all still unknown** for both dumps.

### Chronic instability history (new, material evidence)

WER `Kernel_*` report folders (folder timestamps, contents not read):

| Date | Stop codes in WER archive |
| --- | --- |
| 2026-09-11 … 09-19 | `0x15e` BUGCODE_NDIS_DRIVER_LIVE_DUMP (live dump, **not** VIDEO_MEMORY_MANAGEMENT_INTERNAL — that is `0x10E`; corrected 2026-12-12 elevated analysis), `0x139` KERNEL_SECURITY_CHECK_FAILURE, `0xa` IRQL_NOT_LESS_OR_EQUAL, `0x144` KERNEL_DATA_INPAGE_ERROR (LiveKernelEvent here) |
| 2026-09-27 … 10-13 | `0x15e` ×2, `0x139`, `0x144`, `0x1000009f` (DRIVER_POWER_STATE_FAILURE variant) |
| 2026-11-09 … 11-22 | `0x139` ×2, `0x15e` |
| 2026-12-12 | `0x139` ×2 (this project session) |

That is **six `0x139` bugchecks since 2026-09-13**, plus five `0x15e`
(video memory), two `0x144` (inpage error), one `0xa`, one `0x1000009f` —
a months-long, multi-code pattern **predating MOSS OCR Studio work**.
This is consistent with a chronic machine-level problem (driver and/or
hardware class, e.g. GPU/display/storage path), but **no specific driver
or component is identified by this evidence**; `ntoskrnl.exe`, ONNX
Runtime, PaddleOCR, or the foreground process must not be assumed guilty.

### Other read-only findings

- Reliability history confirms the two 2026-12-12 bugchecks and also shows
  repeated user-mode `Moss.Native.exe` crashes (KERNELBASE fault) at
  12:44–12:45 on 2026-12-12 — application crashes, not kernel evidence.
- Physical disks (Get-PhysicalDisk): Samsung MZ7TE256 SSD and HGST
  HTS725050 HDD both report HealthStatus=Healthy, OperationalStatus=OK.
  (SMART counters themselves need elevation and were not read.)
- No new bugcheck since the 2026-12-12 18:16 boot; this diagnosis session
  ran without incident. That proves nothing about the root cause.
- Free RAM at diagnosis: 6.76 GB (gate 3.2 GB passes); C: space unchanged.

### Stage 2 static review (no execution)

- PaddleOCR thread-cap edit (`paddle.rs` `Paddle::load`): statically
  reviewed — `MOSS_ORT_THREADS` parsed and clamped to 1–2, default
  `available_parallelism().min(2)`. Plausible Rust, **still unbuilt**.
- Tesseract benchmark defect found and statically fixed in
  `work/test_tess.py` (new file): `ground_truth["ar"]` is 2 pages × 5
  lines; the old script joined a list of lists. Fixed script takes one
  variant (`fast`|`best`) per invocation. **Not run.**
- All previously implemented features (worker isolation, editor, search,
  progressive extraction, PAGE separators, DOCX, Tesseract files) were
  left untouched; last working distribution preserved.

## Elevated dump analysis — 2026-12-12 (approved, read-only)

Method: Microsoft WinDbg 1.2612.1001.0 (already installed; no download/install
was needed). Its `cdb.exe` cannot execute from WindowsApps, so the amd64
debugger folder was copied to `<windbg-install>\`. Symbols: `srv*<symbol-cache>*https://msdl.microsoft.com/download/symbols`.
Logs: `work/diag/minidump-*.log`, `work/diag/inventory.txt`. No dump was
modified or uploaded; no OCR/build/driver/system change was made.

### Dump inventory (elevated)

- `C:\WINDOWS\MEMORY.DMP`: **does not exist** (Automatic dump type demoted it).
  The two 2026-12-12 crashes survive only as minidumps
  (`121226-57687-01.dmp` 17:58, `121226-43156-01.dmp` 18:16).
- `LiveKernelReports\`: present but contains **no .dmp files** (live dumps
  were already harvested/cleaned; only WER reports remain).
- Retained-log BugCheck 1001 count: **8 actual blue screens** — `0x139` ×6,
  `0x9F` ×1 (2026-10-13, param1=4), `0xA` ×1 (2026-09-16). Kernel-Power 41
  count 13 retained, several with BugcheckCode=0 (unexpected shutdown
  without a captured bugcheck, a separate class incl. 2026-12-11).

### Both 2026-12-12 dumps — identical root cause (cdb `!analyze -v`)

| Field | 17:58 crash (`…57687-01`) | 18:16 crash (`…43156-01`) |
| --- | --- | --- |
| BUGCHECK_CODE | `0x139` | `0x139` |
| Parameters | `(0x3, …be847b20, …be847a78, 0)` | `(0x3, …f962fb20, …f962fa78, 0)` |
| FAILURE_BUCKET_ID | `0x139_3_CORRUPT_LIST_ENTRY_vwififlt!FilterSendNetBufferListsCompleteLegacy` | `0x139_3_CORRUPT_LIST_ENTRY_vwififlt!unknown_function` |
| MODULE_NAME / IMAGE_NAME | `vwififlt` / `vwififlt.sys` | same |
| SYMBOL_NAME | `vwififlt!FilterSendNetBufferListsCompleteLegacy+147` | `vwififlt+6577` (same offset) |
| PROCESS_NAME | `System` | `System` |
| FAILURE_ID_HASH | `{bd04991e-…}` | `{b6a1edab-…}` |

STACK_TEXT (both, abridged):
`vwififlt!FilterSendNetBufferListsCompleteLegacy+147` →
`ndis!NdisFreeCloneNetBufferList+0x42ef1` → `ndis!NdisFreeNetBuffer+0xe4` →
`ndis!ndisFreeToNPagedPool+0x6a` → `nt!KiRaiseSecurityCheckFailure` →
`nt!KiFastFailDispatch` → `nt!KeBugCheckEx(0x139, 0x3, …)`.

Interpretation: in the NDIS send-complete path, **vwififlt.sys frees a cloned
net buffer list; the NDIS non-paged-pool free then detects a corrupted list
entry** (pool-list corruption / double-free class) and the kernel fails
closed with `0x139` param1=3 CORRUPT_LIST_ENTRY. `ntoskrnl`/`ndis` appear as
the detector, not the origin. No evidence implicates ONNX Runtime, the OCR
worker, or any user process: PROCESS_NAME is `System` and the faulting path
is a kernel network filter completing a send.

Driver versions (file versions): `vwififlt.sys` 10.0.19041.3636 (Microsoft
Virtual WiFi Filter Driver, inbox), `vwifimp.sys` 10.0.19041.1, `ndis.sys`
10.0.19041.1. Physical adapter bound under this stack: Intel Dual Band
Wireless-AC 7260, driver 18.33.17.1 dated 2019-04-29, Status Up.

### Historical comparison (WER Report.wer signatures, elevated read)

| EventType | Count | Codes |
| --- | --- | --- |
| BlueScreen (real crashes) | 8 | `0x139` p1=3 ×6 (2026-09-13, 10-01, 11-09, 11-22, 12-12 ×2), `0xA` ×1 (09-16), `0x1000009f` p1=4 ×1 (10-13) |
| LiveKernelEvent (no crash) | 7 | `0x15E` p1=`0x30` ×5, `0x144` p1=`0x3003` ×2 |

Older 0x139 minidumps were overwritten (only 2 retained), so their buckets
cannot be confirmed; their event signatures (code + param1=3) are identical
to the two analysed dumps. The repeated `0x15E` **BUGCODE_NDIS_DRIVER_LIVE_DUMP**
(param1=0x30) live dumps are NDIS-miniport triage dumps — the system did not
crash — and are consistent with ongoing NDIS/Wi-Fi driver distress, but do
not by themselves name vwififlt.

### Moss.Native.exe application faults (separate, user-mode)

WER APPCRASH reports (2026-12-12 ~12:44–13:47): faulting module
`KERNELBASE.dll` 10.0.19041.6280, exception `0xe0434352` (unhandled .NET
CLR exception) and `0xc000041d`, same offset `0x25369`. This is an
application-level unhandled managed exception — a product bug to fix under
Safe Mode later — and is **not** evidence about the kernel bugchecks.

### Storage counters (elevated, read-only)

HGST HTS725050A7E630: ReadErrorsTotal=0, PowerOnHours=25588.
Samsung MZ7TE256HMHP: ReadErrorsTotal=0, PowerOnHours=10663.
Temperature not reported (0/blank) by these devices via this counter.
No storage error evidence.

### Suspected cause (evidence-supported, narrowly stated)

`vwififlt.sys` (Microsoft Virtual WiFi Filter Driver) corrupts an NDIS
non-paged-pool list while freeing a cloned net buffer list on send
completion, tripping `0x139_3_CORRUPT_LIST_ENTRY`. Both retained dumps
bucket identically; the same stop signature recurs since 2026-09.
Contributing suspicion (not proven): interaction with the 2019 Intel
Wireless-AC 7260 driver under the Wi-Fi Direct/virtual-WiFi stack.

### Recommended corrective actions (for the user/owner; none taken by agent)

1. Update the Intel Wireless-AC 7260 driver from 18.33.17.1 (2019) to a
   current release, and apply pending Windows 10 cumulative updates.
2. If crashes recur on the new driver, test with Wi-Fi Direct / hosted
   network (virtual Wi-Fi) disabled to isolate vwififlt involvement.
3. Run vendor memory diagnostics (MemTest86 / Windows Memory Diagnostic
   requires reboot — only with explicit approval) to exclude RAM.
4. Only then resume MOSS work under `SAFE_DEVELOPMENT_POLICY.md` (Stage 3
   still needs explicit approval; this approval covered diagnostics only).

## Decision

**Executable testing is STOPPED** (builds, model loads, benchmarks,
installations) until the instability is addressed, per the recovery
instruction §1/§15. Work continues only as static source edits and
documentation. The last known working distribution
(`distribution/win-x64-repaired/`, 2026-12-12 15:16) is preserved untouched.

## Required before resuming executable testing

1. Analyse `C:\WINDOWS\MEMORY.DMP` (elevated, WinDbg `!analyze -v`) to name
   the corrupted structure / suspect driver, or capture the next dump.
2. Run hardware diagnostics appropriate for this machine (memory test,
   disk health, thermals under load) — outside this agent's safe scope here.
3. Free space on C: (target ≥ 25 GB free) or move pagefile-sensitive work
   fully to D:.
4. Then resume strictly under `SAFE_DEVELOPMENT_POLICY.md`, starting at
   test Level 1 (one small image, one engine).

## Fresh read-only reassessment — 2026-12-13 14:35 Asia/Baghdad

No system setting, driver, MDocr source, or Safe Mode policy was changed. This section supersedes the older point-in-time resource figures above; it does not erase the crash history or the earlier dump analysis.

### Current measurements and event evidence

| Check | Fresh observation |
| --- | --- |
| Last boot | 2026-12-12 18:16:02; about 20 hours 19 minutes of uptime at assessment |
| BugCheck 1001, retained System log, last 30 days | 3 events: 2026-11-22 12:14:01 and 2026-12-12 17:58:34 / 18:16:50; all report `0x139`. No BugCheck after the last boot. Older retained-history counts in the dump investigation cover a longer window and are not contradicted by this 30-day query. |
| Kernel-Power 41 / unexpected shutdown 6008, last 30 days | 6 of each; newest at 2026-12-12 18:16:07 / 18:16:15. No later event of either type. |
| WHEA-Logger 17/18; Resource-Exhaustion-Detector 2004, last 30 days | 0 events in these specific provider queries. This does not rule out hardware or memory faults. |
| Physical RAM / virtual memory | 15.88 GB total RAM; 4.73 GB free RAM; 9.07 GB free virtual memory. Both pass the 3.2 GB RAM and 4 GB virtual-memory gates at measurement time. |
| CPU | Intel Core i7-4910MQ @ 2.90 GHz; 15% reported load in the single sample. No sustained-load or thermal test was performed. |
| Disk free | C: 27.39 GB, D: 35.37 GB, G: 40.15 GB, I: 4.30 GB. C: now exceeds the report's 25 GB corrective target; D: exceeds the 10 GB work-drive gate. The two physical disks report Healthy/OK, but detailed diagnostics were not run. Pagefile is on D: (9,728 MB allocated, 176 MB current use, 1,563 MB peak). |
| Network | Intel Dual Band Wireless-AC 7260 Wi-Fi is Up at 216 Mbps. Driver remains `Netwbw02.sys` version 18.33.17.1 dated 2019-04-29. Ethernet is disconnected; WSL virtual Ethernet is Up. Both Microsoft Wi-Fi Direct virtual adapters report OK. No driver update or isolation test is evidenced. |
| Other recent System errors | Hyper-V VmSwitch event 32 (failed virtual NIC connection) at 2026-12-13 12:04; DCOM 10010 (Windows Calendar timeout) at 13:11; Service Control Manager 7034 (ChatGPT service terminated) at 01:22. These are not BugChecks and do not identify the `0x139` cause. They do show that the System log is not completely error-free. |

### Assessment and remaining clearance actions

The 2026-12-12 crashes are historical relative to the present boot; the absence of a new crash during about 20 hours of ordinary uptime is useful current evidence but does **not** demonstrate stability under an MDocr build or inference load. The prior elevated dump analysis associated both crashes with `vwififlt.sys` in the Wi-Fi filtering path. The underlying Intel Wi-Fi driver is unchanged, and the chronic multi-month crash pattern remains unresolved. The numeric RAM, virtual-memory and C:/D: disk gates currently pass, so low free C: space is no longer a present blocker.

**Executable testing remains stopped.** The unresolved blocker is the previously reproduced kernel crash path with no documented corrective validation, plus the existing policy requirement for owner approval to resume. The current resource snapshot alone cannot clear that gate. No MDocr build, runtime install, OCR inference or staged verification was started.

Actions before clearance:

1. Have the owner or qualified technician review the existing `work/diag/minidump-*.log` evidence and obtain a supported Wi-Fi driver remedy from the PC/OEM or adapter vendor; record the installed driver version and date afterward. The `vwififlt` bucket implicates the Wi-Fi filter path but does not prove the Intel driver alone is faulty.
2. Perform memory diagnostics and a storage/thermal review appropriate to the machine, with owner approval for any reboot or system change; record actual results. Do not infer healthy RAM from the absence of WHEA events or disk HealthStatus alone.
3. Observe for further BugCheck 1001, Kernel-Power 41 and EventLog 6008 events after remediation. Document a crash-free observation period that includes representative light workload; normal uptime by itself is insufficient.
4. After the corrective evidence is reviewed and the owner explicitly authorizes resumption, recheck the live Safe Mode RAM/virtual/disk gates immediately before each operation, then use the staged L1 one-engine test ladder. Stop and record any new crash or resource gate breach.

## Controlled recovery read-only diagnostics — 2026-12-13 14:35 Asia/Baghdad

This follow-up did not disconnect Wi-Fi, change a driver, launch MDocr, build, install, or run inference.

- **Wi-Fi filter path:** `vwififlt` is Running/System start at `C:\WINDOWS\system32\drivers\vwififlt.sys`, file version `10.0.19041.3636` (2023-11-11 timestamp). The Intel Wireless-AC 7260 adapter is Up with `Netwbw02.sys` / `oem47.inf`, version `18.33.17.1` dated 2019-04-29. Two Microsoft Wi-Fi Direct virtual adapters are present and report OK. The prior `0x139` dump buckets identify `vwififlt` code in the Wi-Fi filtering path, but do not establish which driver or hardware component first corrupted the list.
- **Current network distress:** NDIS 10400 records driver-requested resets of the Intel adapter at 2026-12-13 12:04:08 and 12:04:16 (reset counts 1 and 2 since initialization), with WLAN AutoConfig 4003 limited connectivity at 12:04:09. Similar NDIS resets occurred 2026-12-12 21:10 and earlier. These happened after the last BugCheck and are current instability evidence even without a new blue screen.
- **Other read-only hardware checks:** Both physical disks still report Healthy/OK. Detailed `Get-StorageReliabilityCounter` data were access denied for both disks; no SMART counters or thermal measurements were obtained. CPU i7-4910MQ reported 38% load in one sample; free RAM 4.95 GB and free virtual memory 9.24 GB, above Safe Mode limits. These snapshots do not substitute for memory, storage, or thermal diagnostics.
- **Offline build feasibility:** `SAFE_BUILD.ps1` uses cache-only NuGet restore, Cargo `--offline --locked`, .NET `-m:1`, Cargo `-j 1`, a PID lock, resource gates, and a new staged output while preserving the previous working build. `Cargo.lock`, project Cargo registry cache, NuGet cache, and WPF `project.assets.json` are present. This is static evidence that an offline incremental build is prepared; it does not prove every locked crate/package is cached until the permitted offline metadata/restore step runs. Disconnecting Wi-Fi would avoid network traffic but would not itself stop `vwififlt` or prove the driver path stable. No build was attempted.

**Clearance decision: NOT CLEARED.** Exact remaining conditions are: (1) a documented owner/technician review and corrective or isolating action for the recurring Intel Wi-Fi/`vwififlt` reset path, with post-action driver/version and event-log evidence; (2) actual memory and storage/thermal diagnostic results, with any elevated or rebooting action approved by the owner; (3) a post-remediation observation period without new BugCheck 1001, Kernel-Power 41, EventLog 6008, or recurring NDIS 10400 resets under representative light use; (4) explicit owner authorization to resume executable MDocr testing; and (5) fresh RAM/virtual/D: disk checks immediately before each staged operation. The owner may choose the supported driver remedy or an approved offline isolation plan; neither is authorized or performed by this read-only assessment.

Only after these conditions are documented: first an offline incremental WPF build, then application launch, one small page with one OCR engine, gradual runtime/export verification, and finally RC1 packaging. Any new reset/crash or resource-gate breach stops the sequence and is recorded before retrying.

## Owner-authorized staged resumption — 2026-12-13 14:40 Asia/Baghdad

The owner explicitly authorized controlled development, building and testing in this chat and reports that the computer and network are currently operating normally. This supersedes the historical indefinite stop for **incremental staged work only**; it does not erase the December crashes or the unresolved Intel Wi-Fi/`vwififlt` risk. No driver or network configuration was changed.

At the go/no-go check: free RAM 5.34 GB, free virtual memory 9.29 GB, C: 27.39 GB, D: 35.37 GB, CPU load 9%; Wi-Fi Up at 240 Mbps with driver 18.33.17.1. There were two NDIS 10400 resets at 12:04:08/12:04:16, none in the following roughly 2 hours 36 minutes; no BugCheck or Kernel-Power restart since the 2026-12-12 18:16 boot. Windows did not expose a current thermal sensor through the read-only WMI check, so temperature cannot be certified from software here.

Staged permission is conditional: one offline incremental WPF build first, then a single application launch, then one small OCR page with one engine, then gradual runtime/export checks and RC1 packaging. Recheck the RAM (>=3.2 GB), free virtual memory (>=4 GB), D: space (>=10 GB), current CPU load, and recent critical System events before each step. Use only one build or inference engine at a time, CPU-only, bounded threads; preserve previous working output. Stop immediately for a new BugCheck 1001, Kernel-Power 41, unexpected shutdown 6008, NDIS 10400 reset, worker crash, thermal warning/throttling, system hang, or numeric gate breach. Owner should monitor chassis/fan/heat because no reliable temperature reading is available. Detailed memory/storage diagnostics remain advisable for full machine clearance, but this owner-authorized low-impact staged test does not represent a hardware health certification.

### Stop trigger during staged resumption — 2026-12-13 14:41

Stage 1 offline incremental WPF build passed with 0 errors in 6.50 seconds. A separate Debug WPF process was started at about 14:41:01 for a five-second launch smoke check and stopped afterward; an existing process (PID 5292, started 14:08) was not touched. No OCR inference or runtime installation ran.

At 14:41:22 and 14:41:30, **after the smoke process had stopped**, System logged two new `Microsoft-Windows-NDIS` event 10400 driver-requested resets of Intel Wireless-AC 7260; WLAN AutoConfig 4003 limited connectivity occurred at 14:41:25. There was no new BugCheck 1001 or Kernel-Power 41 in the check window. The timing does not establish that the build or app caused the network resets, but it is current recurrence of the exact stop-trigger class. RAM 4.86 GB free, virtual memory 9.00 GB free, D: 35.37 GB free still passed their numeric gates.

**Staged executable work is paused again by the explicit NDIS 10400 stop rule.** No single-page OCR, Runtime Manager, export, RUN_DEV, or RC1 packaging step may follow this attempt without a documented revised network-path mitigation or isolation plan and a fresh owner go/no-go decision. The prior working distribution and model/runtime files remain untouched.

### Owner decision — 2026-12-13, subsequent instruction

The owner authorized continued controlled **local** development and directed that isolated Wi-Fi resets be warnings rather than indefinite blockers when local work is safe. The earlier stop was appropriate under the rule then in force; it is superseded prospectively by `SAFE_DEVELOPMENT_POLICY.md`'s owner-authorized local verification rule. The two 14:41 NDIS events remain recorded evidence. Builds remain offline and sequential, with hard stops for BugCheck/unexpected restart, system hang, unsafe temperature, insufficient RAM/virtual/disk space, disk faults, repeated worker failure, and connectivity failures affecting network-dependent operations. No causal link between the brief MDocr launch and later Wi-Fi resets has been established.
