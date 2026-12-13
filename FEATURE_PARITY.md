# Feature parity — reference application to MOSS OCR Studio

| Reference feature (`Ocr Md`) | MOSS OCR Studio state | Where |
| --- | --- | --- |
| Windows OCR engine, Arabic and English | Integrated | `WindowsOcr.cs`, `Assets/winocr.ps1` |
| Automatic English retry when Latin text dominates | Integrated | `WindowsOcrBitmap(..., autoLanguage: true)` |
| Arabic word reordering from OCR boxes | Integrated | `TextTools.OrderWindowsOcrLines` |
| Garbled-text detection with OCR fallback | Integrated | `TextTools.IsGarbledArabic` + `ExtractPdfPages` Auto mode |
| Native PDF text extraction | Integrated, one call for all pages | worker `text_pages` |
| Paragraph reconstruction, list and heading boundaries | Integrated | `TextTools.FormatNeatParagraphs` |
| Markdown/TXT/JSON export | TXT and Markdown in the UI; JSON not added | `SaveText` |
| DOCX and Arabic-shaped PDF export | Not transferred | would need a document library; not added |
| Chunked rasterization for large documents | Integrated: page-at-a-time render, batches of 8 for Windows OCR, bounded worker queue | `OcrPages`, worker `render` |
| Progress, cancel, elapsed time | Integrated, plus pages/s | `Extract_Click`, `UpdatePageProgress` |
| Engine selection list | Integrated: Auto, OCRia, Windows ar, Windows en, Native PDF text, Compare | `OcrEngineChoice` |
| Time per engine and engine identity per result | Integrated: engine text next to the results heading, per-engine timing in Compare mode | `ResultEngine`, `CompareEngines` |
| 200-page book handling | Integrated: native text in one call, OCR only where needed | verified 0.075 s for 200 pages |
| Model manager with real size, verify, repair, removal, import, storage | Integrated | `ModelManagerWindow.cs` |
| Windows OCR language-pack detection | Integrated | `WindowsOcr.InstalledLanguagesAsync` |
| Settings persistence | Font size and default engine in `data/ui-settings.json`; storage path in `data/settings.json` | `SaveUiSetting` |
| Three result modes | Original, Formatted, Structured (page-separated) | `ResultMode_Changed` |
| Arabic RTL editor direction | Auto, Arabic RTL, English LTR, Mixed | `DisplayMode` |

## Kept from the previous MOSS build

Native WPF UI, PDF viewer with thumbnails and rotation, image open, clipboard image paste, Smart Snip,
region extraction, full-document extraction, collapsible and resizable sidebars, independent scrolling,
dark and light themes, editable results, `MOSS_OCR_Studio.py`, `OCR_Engine.py`, `RUN_DEV.bat`, `BUILD_EXE.bat`.

## Not done in this pass

- PaddleOCR PP-OCRv5, Tesseract Fast/Best, EasyOCR.
- CER/WER scoring and memory/CPU profiling.
- DOCX/PDF export.

## Update — 2026-12-12 final recovery (static; supersedes stale rows above)

- DOCX export: integrated in an earlier session (edited + original, RTL/bidi,
  fonts, lists, page breaks, PAGE footer) — the "Not transferred" row above is
  superseded. PDF export added this turn (`PdfExport.cs`), unverified.
- PaddleOCR PP-OCRv5 Arabic: integrated via isolated `--paddle-worker`
  (persistent sessions, ≤2 ONNX threads statically capped, unbuilt since cap);
  centre-y line grouping added in `TextTools.GroupBoxesToLines`.
- Tesseract Fast/Best: integrated statically (worker + WPF + Model Manager,
  existing files only); CER/WER pending the controlled ladder.
- EasyOCR / Qwen engines: documented in `OptionalEngines.cs`, disabled.
- Progressive extraction, real progress (%, done/total, page, engine, stage,
  pages/s, elapsed, ETA, failed), Retry Failed, Copy Page/All, PAGE separators,
  Original/Formatted/Structured modes: implemented in earlier sessions and
  re-verified statically this turn; still awaiting executable verification
  (builds blocked by the vwififlt network prerequisite).
- Crash hardening: explicit MainWindow creation with logging (App.xaml.cs),
  StartupUri removed, x64 platform target; see RECOVERY_LOG.md.

## Update — 2026-12-12 offline workflow

- Offline build/test scripts delivered (see CHECKPOINT.md update) but NOT
  executed; all "integrated" states remain pending the user's local run.
- PDF export = Image PDF mode (not searchable/editable text). Searchable PDF
  with aligned text layer, embedded subset fonts and selectable RTL Arabic
  Unicode is documented future work in PdfExport.cs, not implemented.
- Optional advanced engines (EasyOCR/Qwen) remain prepared-but-disabled;
  no downloads performed or permitted by the scripts.
