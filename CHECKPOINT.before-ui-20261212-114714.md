# MOSS OCR Studio — Recovery Checkpoint

Updated: 2026-12-12
Status: IN_PROGRESS — native WPF release exists; feature and offline verification continues.

## Project and preservation

- Target: `D:\App Window\MOSS OCR Studio`.
- Native architecture remains C# WPF/XAML + Rust LiteParse worker; do not recreate or migrate it.
- Existing project files, cached dependencies, installed OCRia-nano model, prior checkpoint, and release outputs are retained. No Git operations were performed.
- A pre-resume copy of this checkpoint was made as `CHECKPOINT.pre-resume-<timestamp>.md` immediately before updating this file.
- Preserve `data\models\ocria-nano`; worker status reported OCRia-nano 1.5.0 complete, 77,552,015 bytes. No model download was initiated.

## Verified results from prior run (evidence recorded in conversation)

- Standalone self-contained Windows x64 WPF EXE built and launched: `distribution\win-x64\Moss.Native.exe`, 169,332,234 bytes at last measurement. Worker and PDFium are distributed beside it: `moss-ocr-studio.exe` 27,926,016 bytes; `pdfium.dll` 7,568,384 bytes. Release EXE starts without Vite, localhost, browser, or WebView.
- Direct PDFium fixture check: 8 pages reported; native page text extraction returned `Hello page 5 - native PDFium text selection`; RGBA render at 800×1035 contained 5,021 non-white pixels; 90° render at width 600 returned 600×464. These validated worker outputs, not large-book stress testing.
- WPF UI inspection: 15-page PDF rendered visibly with thumbnails; next-page navigation changed 1/15 to 2/15; Fit Page and 90° rotation visibly changed page layout; PDF page text button populated the editable result field with native extracted text. UI was responsive during these checks.
- A local reportlab scanned PDF fixture (`work\pdf-fixtures\scanned-ar-en-reportlab.pdf`) was rendered by the worker at 800×277 with 7,788 non-white pixels. (Earlier `scanned-ar-en.pdf` fixture rendered all white; do not use it as OCR evidence.)
- Dark-theme window was visually inspected at the available 1280×680 screenshot size. The prior compact toolbar was visibly clipped; it was changed to a wrapping action panel and visually rechecked with legible labels. This was one observed display size only. Theme popup contrast, light theme, and 100/125/150% Windows DPI remain unverified.
- The first C# image-decoding defect was addressed by converting worker RGBA bytes to a frozen WPF WriteableBitmap, with dimensions/length validation. Rust render fills white before PDFium drawing. Worker pipe I/O is serialized and obsolete render generations are ignored.

## Not yet verified / known risks

- OCRia-nano inference on Arabic, English, and mixed-language scans has not yet been executed in this resumed run. Model file presence/status does not prove inference correctness.
- Offline/network-disabled inference has not been verified.
- Region-only OCR, Smart Snip, clipboard image paste, clipboard text copy, model downloader progress/cancel/resume, and light/dark theme interaction have not been verified end-to-end.
- No large-book stress run or tests at 100%, 125%, and 150% DPI have been completed.
- User stopped Computer Use by Escape during the prior run; no further Computer Use should be attempted unless the user requests it again. Prefer worker/API automated checks and report gaps honestly.
- The failed fixture `work\pdf-fixtures\scanned-ar-en.pdf` contains a white render and is not valid test evidence. The replacement reportlab fixture renders non-white, but OCR has not been tested against it.

## Immediate next actions

1. Run the Rust worker `ocr_image` against local Arabic, English, and mixed-language sample images or rendered PDF crops. Capture exact returned text and errors; do not use network for inference.
2. Verify local-only operation from source/worker path and, if safely achievable without changing machine-wide network settings, use a process-scoped offline test. Do not alter firewall policy or disable the user's network adapter.
3. Automate coverage of region crop math/worker image OCR, clipboard pathways where a non-UI harness is available, and downloader state/cancellation without downloading already-valid assets.
4. Fix only verified defects, then build Release if needed, launch/build-verify, measure outputs, and update this checkpoint again.

## Current release artifacts

- UI: `distribution\win-x64\Moss.Native.exe` — 169,332,234 bytes (last recorded; remeasure after any rebuild).
- Worker: `distribution\win-x64\moss-ocr-studio.exe` — 27,926,016 bytes (last recorded).
- PDFium: `distribution\win-x64\pdfium.dll` — 7,568,384 bytes (last recorded).
- Installed model: `data\models\ocria-nano` — worker-reported 77,552,015 bytes.
