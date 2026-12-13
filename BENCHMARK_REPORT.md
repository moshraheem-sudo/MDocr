# Benchmark report — 2026-12-12

All numbers are measured on this machine (Windows x64, 8 logical CPUs) with the same generated documents.
Fixtures are in `work/bench` and were made by `work/make_bench.py`:

- `native-200-en.pdf` — 200 pages, 4 lines of embedded English text per page.
- `native-10-ar.pdf` — 10 pages, embedded Arabic text in Arial plus an English header line.
- `scanned-10-ar.pdf` — the same 10 Arabic pages rasterized at 200 DPI and re-wrapped as images.

## Native PDF text extraction (200 pages)

| Pipeline | Total time | Pages/s | Notes |
| --- | --- | --- | --- |
| PyMuPDF `get_text` loop (reference, no OCR) | 0.085 s | 2365 | Best case of the reference application |
| `pymupdf4llm.to_markdown` per page (reference default when installed) | 71.926 s | 2.8 | Runs RapidOCR on pages it decides to OCR |
| Ocr Md `NativePDFEngine.process_file_directly` (full engine, 200 pages) | 161.876 s | 1.2 | Log shows the OCR fallback on many pages |
| MOSS worker `text_pages` (PDFium, one pipe call) | 0.075 s | 2664 | Correct text, correct Arabic word order |

MOSS cold start: worker `status` 0.91 s, `prepare_model` 1.31 s (model already installed, verified).
MOSS text is returned in a single worker call, so a 200-page book needs one round trip instead of 200.

## Scanned-page OCR speed

| Engine | Pages | Time | Pages/s |
| --- | --- | --- | --- |
| Ocr Md `winocr` (Windows OCR, in-process Python) | 3 | 1.054 s | 2.85 |
| MOSS Windows OCR helper (PowerShell process start included) | 5 | 2.24 s | 2.23 |
| OCRia-nano 1.5, A4 page at 200 DPI (1654 × 2341) | 1 | 1.19 s | 0.84 |

The MOSS helper pays about 0.9 s of PowerShell start-up once per batch of up to 8 pages, so per-page cost falls for larger batches.

## Hybrid behaviour

`Auto (hybrid)` reads every page's embedded text with one `text_pages` call and only renders and OCRs the pages that are blank or garbled. For `native-200-en.pdf` that is 0 OCR pages, so the whole book finishes in about 0.1 s. For `scanned-10-ar.pdf` all 10 pages are OCR pages, so the result is pure OCR.

## Arabic output quality (fixtures, not ground-truth scored)

- Windows OCR returns the words of an Arabic line left to right. Raw output:
  `التعرف اختبار - بالعالم مرحبا`.
  After `TextTools.OrderWindowsOcrLines` (descending X) the text is
  `مرحبا بالعالم - اختبار التعرف`, which matches the expected string. Verified by `work/TextTest`.
- OCRia on `scanned-10-ar.pdf` page 1 returned the header and both Arabic lines with correct word order.
- Diacritics are kept. The reference `normalize_arabic_text` (which strips diacritics) is ported but **not** applied, because removing marks would change content.

## Not measured

- CER and WER against a ground-truth corpus: no scored corpus was prepared, so no quality percentage is claimed.
- Peak memory and CPU/GPU utilization: not instrumented in this pass.
- Dark/light theme screenshots and 125%/150% DPI layout: not captured in this pass.

## Update — 2026-12-12 final recovery (no runs; gates blocked)

- No benchmark was executed this turn (executable testing blocked by the
  vwififlt network-isolation prerequisite). All numbers above remain as
  previously recorded; nothing new is claimed.
- `work/test_tess.py` defects fixed statically: (1) ground-truth pages→lines
  flattening (earlier recovery); (2) flags aligned to the integrated worker
  config (`-l ara+eng --oem 3 --psm 3`, previously `ara/--psm 6/--oem 1`) so
  future CER/WER measures the shipped configuration. Script still NOT run.
- Pending ladder once gates pass: L1 one Arabic image (PaddleOCR ≤2 threads,
  then Tesseract Fast, then Best — fixed CER join), L2 one scanned page,
  L3 five pages, L4 ten pages, L5 twenty-five pages. 200-page and
  heavyweight-model runs remain deferred pending separate approval.

## Update — 2026-12-12 offline workflow (no runs)

- No benchmark executed this turn (agent still on the Wi-Fi path; gate not
  bypassed). SAFE_TEST.ps1 will run bench_engines.py + test_tess.py +
  test_paddle.py locally at the approved level and archive results under
  work/safe-logs/. Corpus currently 2 pages (ar-scan.pdf), so L3+ cannot
  pass until the verified corpus is extended; the script reports
  INCOMPLETE-CORPUS instead of fabricating pages.

## Update — 2026-12-12 continuation

- work/safe-logs/ absent: offline scripts not yet executed by the user; no new
  CER/WER/time/memory numbers to report. Do not cite this turn as verification.
- Verified corpus extended to 25 Arabic pages (ar-p1..p25.png +
  ar-ladder-scan.pdf 4,872,430 B + ar2col sample; ground_truth.json ar=25,
  backup .pre-ladder.bak). L3/L4/L5 are now corpus-complete; results still
  pending RUN_SAFE_TEST.bat L1..L5.
