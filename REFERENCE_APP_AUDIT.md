# Reference application audit — `D:\App Window\Ocr Md`

Audit date: 2026-12-12. The reference folder was read only and was not changed.

## What the application is

- Python desktop application (`pyproject.toml` name `ocr-desktop`, version 0.1.0), Qt 6 through PySide6.
- Product name in `app/core/config_manager.py`: `MDOcr v1.0`.
- Package build: PyInstaller with `app.spec` into `dist/MDOcr`.
- Ship size: `dist` 484 MB, `build` 80 MB, `Model` 6.4 GB.

## Engines found

| File | Engine | Runtime | Used by default |
| --- | --- | --- | --- |
| `app/engines/windows_ocr_engine.py` | `Windows.Media.Ocr` through the `winocr` package | Windows language packs, CPU | Yes (`mode = "windows_ocr"` is the default) |
| `app/engines/native_pdf_engine.py` | PyMuPDF / `pymupdf4llm`, with Windows OCR fallback | MuPDF, optional `pymupdf4llm` | Yes when `mode = "local_native"` |
| `app/engines/local_engine.py` | `transformers` vision-language model (default `Qwen/Qwen2-VL-2B-Instruct`) | torch, CUDA optional | No. `torch`/`transformers` are excluded from the EXE |
| `app/engines/remote_engine.py` | OpenAI-compatible endpoint (vLLM, SGLang) | network | No |
| `app/engines/fake_engine.py` | Test double | none | Tests only |

The `Model` folder holds `baidu/Unlimited-OCR` (config `unlimited-ocr`, `UnlimitedOCRForCausalLM`, DeepSeek-OCR derivative, license MIT, safetensors 6.4 GB). The default pipelines never load it. It is only reachable through `local_ml` or `remote` mode.

## Installed Python packages that matter

`pymupdf 1.28.2`, `pymupdf4llm`, `rapidocr_onnxruntime`, `winocr`, `reportlab`, `arabic_reshaper`, `python-bidi` are all importable in this environment. `app.spec` bundles `pymupdf4llm` and `rapidocr_onnxruntime` into the EXE, so the extra OCR path exists in the shipped build too.

## Actual processing pipeline

1. `app/ui/worker.py` runs extraction on a Qt worker thread and reports progress per page.
2. `app/io/pdf_processor.py` opens the file with PyMuPDF and rasterizes pages with `get_pixmap` at `dpi = 200` (default), in chunks of 10 pages (`max_chunk_pages`).
3. `NativePDFEngine.process_file_directly` loops pages one by one:
   - if `pymupdf4llm` imports, it calls `pymupdf4llm.to_markdown(doc, pages=[i])`, otherwise `page.get_text("text")`;
   - `is_garbled_arabic()` tests for replacement characters, disconnected single Arabic letters and very short Arabic words;
   - a garbled or empty page is rasterized at 180 DPI and sent to Windows OCR;
   - otherwise the text is cleaned by `strip_markers`, `normalize_arabic_text` and `format_neat_paragraphs`.
4. `WindowsNativeOCREngine.process_images` calls `winocr.recognize_pil_sync(img, "ar-SA")`, re-runs with `"en"` when Latin letters dominate, then `order_windows_ocr_lines()` sorts the words of every line by X coordinate (descending for Arabic) and joins them.
5. Text post-processing: `strip_markers` (think/OCR/box tags, code fences), `normalize_arabic_text` (removes tatweel and diacritics, unifies alef/yaa), `format_neat_paragraphs` (joins wrapped lines, keeps blank-line and bullet boundaries).
6. Export: `app/io/exporters.py` writes DOCX, PDF (with `arabic_reshaper` + `python-bidi`), Markdown, TXT and JSON.
7. Settings: `platformdirs` JSON plus the OS keyring for the remote API key.

Everything runs sequentially. There is no thread pool, no batch inference, no cross-page cache and no GPU path in the default modes.

## Where the speed comes from (measured, see BENCHMARK_REPORT.md)

- Native text extraction is the whole speed story: plain PyMuPDF `get_text` reads **200 pages in 0.085 s (2365 pages/s)**.
- The `pymupdf4llm` path that the engine prefers is much slower on the same file: **71.9 s for 200 pages (2.8 pages/s)**, because it runs RapidOCR on pages it decides to OCR. Its own log shows the OCR fallback running page after page.
- Windows OCR costs about **0.3–0.45 s per A4 page at 200 DPI** (2.2–3.4 pages/s). That is the real scanned-page speed.
- No caching, parallelism or GPU usage is involved.

So the reference is fast only when embedded text is used. For scanned pages it is a plain sequential Windows OCR loop.

## Reusable and reusable-with-adaptation parts

- Arabic word ordering by bounding box (transferred).
- Garbled-text detection to choose text or OCR per page (transferred).
- Paragraph reconstruction heuristics (transferred).
- Windows OCR as a real engine (transferred through a small PowerShell helper, because .NET 8 without the Windows SDK projection cannot call `Windows.Media.Ocr`).
- Chunked rasterization bounds (already equivalent in the Rust worker).
- Export formats (TXT and Markdown exist; DOCX and PDF export are not transferred).

## Licences

- `Ocr Md` source: MIT (`pyproject.toml`).
- `baidu/Unlimited-OCR`: MIT, but it needs torch and custom model code; not transferred.
- `pymupdf`/`pymupdf4llm`: AGPL or commercial. The MOSS worker uses PDFium (BSD-3-Clause) instead, so no AGPL code was copied.
- Windows OCR: part of Windows, no extra licence.
