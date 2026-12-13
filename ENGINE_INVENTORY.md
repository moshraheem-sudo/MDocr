# Engine inventory — MOSS OCR Studio

State on 2026-12-12 after the reference-application transfer.

## Working engines

| Engine | Implementation | Model files | Licence | Verified |
| --- | --- | --- | --- | --- |
| OCRia-nano 1.5 | `src-tauri/src/main.rs` → `liteparse::ocr::ocria::OcriaEngine`, ONNX Runtime | `data/models/ocria-nano` (60,279,839 model bytes + 17,253,728 runtime bytes) | see `data/models/ocria-nano/LICENSE` | Yes: integrity, warm load, Arabic/English/mixed inference, 1.19 s per A4 page at 200 DPI |
| Native PDF text | PDFium through `liteparse-pdfium`, worker commands `text` and `text_pages` | none | BSD-3-Clause (PDFium) | Yes: 200 pages in 0.075 s; Arabic text keeps correct word order |
| Microsoft Windows OCR (Arabic) | `native-wpf/Moss.Native/WindowsOcr.cs` + `Assets/winocr.ps1` → `Windows.Media.Ocr`, `ar-SA` | Windows language pack, already installed | Windows | Yes: 5 pages in 2.24 s incl. process start; text matches the reference `winocr` output |
| Microsoft Windows OCR (English) | same helper, `en-US` | Windows language pack, already installed | Windows | Yes: fixture text `OCR SAMPLE 2026 - English` |
| Engine comparison | runs OCRia, Windows ar-SA and Windows en-US on the same image and reports time and text per engine | – | – | Implemented; not exercised through the WPF window |

## Detection helpers

- `TextTools.IsGarbledArabic` selects text or OCR per page (ported from Ocr Md).
- `TextTools.OrderWindowsOcrLines` rebuilds Arabic word order from bounding boxes.
- `TextTools.FormatNeatParagraphs` joins wrapped lines without changing words.
- `TextTools.DetectPrimaryLanguage` answers `ar` or `en` for a text.

## Not integrated

| Requested engine | Status | Reason recorded |
| --- | --- | --- |
| PaddleOCR PP-OCRv5 Arabic ONNX | Not integrated | Needs the det + rec ONNX graphs, DB post-processing and CTC decoding in the Rust worker. The OCRia package already contains its own `det.onnx` and `rec_rtl.onnx`; a second copy was not added in this stage. No engine was silently substituted. |
| Tesseract Arabic Fast | Not integrated | No Tesseract runtime or `traineddata` exists on this machine; the Windows build was not installed. |
| Tesseract Arabic Best | Not integrated | Same as above. |
| EasyOCR | Not available | Needs torch, which the standalone build does not ship. |

The engine list in the UI names unavailable engines instead of mapping them to another engine.

## Model manager

- Installed / Available / Engines / Storage tabs.
- Real installed size, integrity verification through the worker, repair, removal with confirmation, Open Model Folder.
- Windows OCR language-pack detection (`ar-SA`, `en-US` on this machine) and a button that opens the Windows language settings.
- Default engine selection is saved in `data/ui-settings.json`.
- Offline model import copies a folder into the model directory and verifies it.
- Storage path is saved to `data/settings.json`; it takes effect after a restart, and no files are moved.

## Update — 2026-12-12 evening (safe-recovery static audit)

Executable testing is stopped (see SYSTEM_STABILITY_REPORT.md). This section
records file presence only; "present" does not mean "Ready".

| Engine | Files on disk | Integration | Verified |
| --- | --- | --- | --- |
| OCRia-nano 1.5 | `data/models/ocria-nano` (74 MB) | Worker (liteparse), unchanged this session | Earlier sessions only; not re-tested now |
| PaddleOCR PP-OCRv5 Arabic ONNX | `data/models/paddle-ppocrv5-ar` (13 MB: det.onnx, rec.onnx, rec_dict.txt, det/rec yml; leftover `det.yml.part`) | Isolated `--paddle-worker` child process with persistent sessions (Rust worker built 17:38); WPF engine entry + Model Manager tab pre-exist. Thread cap edited 8→≤2, **unbuilt** | Alternating Paddle/OCRia sequence succeeded earlier 2026-12-12; not re-tested after the crashes |
| Windows OCR Arabic / English | OS language packs (previously detected ar-SA, en-US) | `WindowsOcr.cs` + `winocr.ps1`, unchanged | Earlier sessions only |
| Native PDF text | PDFium in worker + distribution | `text_pages` fast path, unchanged | Earlier sessions (200 pp ≈ 0.075 s) |
| Tesseract 5.4.0 Arabic Fast/Best | `data/tools/tesseract/` (202 MB portable runtime; `tessdata_fast/ara.traineddata` 1.4 MB, `tessdata_best/ara.traineddata` 13 MB, plus eng/osd in each) | **Not integrated** into WPF/worker/Model Manager | Binary `--version`/`--list-langs` OK 18:09; **no inference/CER measured** (scoring script bug) |
| EasyOCR | Absent | Not integrated (deferred; needs torch) | — |
| RapidOCR | Not present as project component | Not integrated | — |

New WPF source built 18:06 (search next/prev + count, expanded RichTextBox
editor, structured pages with PAGE 001 separators, progressive callbacks,
detailed progress, retry-failed, DOCX export) is **not staged** into any
distribution and has **not** been UI-tested. Last known working
distribution remains `distribution/win-x64-repaired/` (2026-12-12 15:16).

## Update — 2026-12-12 final recovery (STATIC implementation, unbuilt/unverified)

Executable testing remains blocked: the vwififlt network-isolation
prerequisite is not satisfied (Wi-Fi still provides the agent path;
Ethernet not connected; adapters must not be touched). The changes below
are source-only and must pass `-m:1` / `-j 1` builds plus the test ladder
before any engine is called "verified".

| Engine | State now | Notes |
| --- | --- | --- |
| Tesseract Arabic Fast | Integrated (static) · inference NOT verified | Worker command `ocr_tesseract` (variant `fast`) + `tesseract_status`; isolated child process, one page per call, 120 s timeout, grayscale PNG, `--oem 3 --psm 3 -l ara+eng`, `tessdata_fast/`. Reuses existing files only (exe + `ara.traineddata` are byte-identical to the OCR Vision reference copies — nothing copied). WPF indices 7 (Fast) appended after Compare; stored `default_engine` 0–6 preserved. Explicit error when not installed — no substitution. |
| Tesseract Arabic Best | Integrated (static) · inference NOT verified | Same path with `tessdata_best/` (12,603,724 B ara). WPF index 8. |
| PaddleOCR PP-OCRv5 Arabic | Integrated (earlier) + line-grouping added (static) | `TextTools.GroupBoxesToLines`: centre-y grouping (configurable `LineGroupingFactor`, default 0.6), RTL ordering for Arabic-majority rows, column-gap segment split. Logical Unicode preserved; effectiveness pending ladder validation. Worker thread cap ≤2 still unbuilt. |
| OCRia-nano 1.5 | Integrated (earlier) | Unchanged this turn. |
| Windows OCR ar-SA / en-US | Integrated (earlier) | Unchanged. |
| Native PDF text + Hybrid Auto | Integrated (earlier) | Unchanged; Hybrid fallback order Paddle → OCRia → Windows ar. |
| Compare Engines | Extended (static) | Now also runs Tesseract Fast/Best when installed; unavailable engines are reported as skipped lines, never substituted. Sequential, one at a time. |
| EasyOCR | Optional advanced · disabled | See `OptionalEngines.cs` + VISION_REFERENCE_AUDIT.md (weights, hashes, PyTorch requirement, licence unverified-in-tree). |
| Qwen2.5-3B text correction | Optional advanced · disabled | Suggestion-only contract (`ISuggestionCorrector`); never auto-rewrites text; no cloud providers. |
| Qwen2-VL-2B / Qwen2.5-VL-7B | Optional advanced · disabled | Vision projectors documented with hashes/memory; reference never exercised the vision path. |

Document exports: TXT/Markdown (earlier), DOCX (earlier session), PDF export
added this turn (`PdfExport.cs`, rendered pages embedded in hand-written
PDF 1.4) — static only, unverified.

## Update — 2026-12-12 offline verification workflow (prepared, not executed)

- `SAFE_BUILD.ps1`/`RUN_SAFE_BUILD.bat` and `SAFE_TEST.ps1`/`RUN_SAFE_TEST.bat`
  are ready for local offline use (agent disconnected). They enforce
  `data/safe-mode.json` gates (lock, RAM >= 3.2 GB, commit, disk, `-m:1`,
  `-j 1 --offline`, ≤2 ONNX threads, one engine at a time, timeouts) and stop
  naming any missing offline dependency. Both parse clean (parser check);
  neither has been executed, so no engine state changes: Tesseract Fast/Best
  remain integrated-static/unverified, PaddleOCR thread-cap still unbuilt.
- Corpus limit found: `ar-scan.pdf` and `ar-p*.png` contain 2 pages, so
  L3/L4/L5 will report INCOMPLETE-CORPUS until the corpus is extended.
- Exports: TXT/Markdown/DOCX as before; PDF export is Image PDF mode only
  (rendered pages; not searchable) — see PdfExport.cs header.

## Update — 2026-12-12 continuation

- Offline scripts still unexecuted (no work/safe-logs, no win-x64-next).
  Latest built EXE remains distribution/win-x64-repaired (2026-12-12 15:16,
  Moss.Native.exe SHA-256 8e1ad9588e105acd…98), which predates the static
  Tesseract/PDF-export/grouping/crash-hardening changes.
- Test corpus extended to 25 verified Arabic pages + a two-column sample
  (work/make_corpus_ladder.py); engine verification states unchanged.
