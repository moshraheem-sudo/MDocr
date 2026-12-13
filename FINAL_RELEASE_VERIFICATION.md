# MDocr v1.0 — Final Release Verification

> [!WARNING]
> Clean-PC / VM / Windows Sandbox acceptance testing has **not** been executed on a separate clean Windows machine from this development session. Per release policy, engines are marked `NOT TESTED` until verified on a clean Windows environment without Python, Tesseract, llama.cpp, or preinstalled weights.

## Build & Packaging Status (Verified Locally)
- **Installer**: `dist/MDocr-v1.0-Setup.exe` (compiled via Inno Setup 6.7.3, model-free and optional-runtime-free).
- **Portable Distribution**: `distribution/win-x64-current/` (`Moss.Native.exe`, `moss-ocr-studio.exe`, `pdfium.dll`, `Assets/winocr.ps1`, `easyocr_worker.py`, `corpus/`).
- **Licensing**: OCRia-nano 1.5 weights are governed by LlamaIndex's modified OpenRAIL-M license (excluded from `MDocr-v1.0-Setup.exe`; downloaded on-demand).

## Clean-PC Acceptance Matrix

| Engine | Download Status | Runtime Install | Model Install | Actual OCR Result | Offline Operation | Restart Persistence | Status |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| OCRia-nano 1.5 | NOT TESTED | N/A (bundled ORT) | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| PaddleOCR Arabic | NOT TESTED | N/A | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| PaddleOCR English | NOT TESTED | N/A | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Squiddle PP-OCRv6 Tiny | NOT TESTED | N/A | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Squiddle PP-OCRv6 Small | NOT TESTED | N/A | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Squiddle PP-OCRv6 Medium | NOT TESTED | N/A | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Tesseract Standard | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Tesseract Fast | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Tesseract Best | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| EasyOCR Arabic | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| EasyOCR English | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| EasyOCR Arabic + English | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Nuqta 0.8B | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Nuqta 4B | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Windows OCR Arabic | System | System | System | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Windows OCR English | System | System | System | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |
| Native PDF Text | Built-in | Built-in | N/A | NOT TESTED | NOT TESTED | NOT TESTED | **NOT TESTED** |

## Next Steps Before Public Release
1. Run `dist/MDocr-v1.0-Setup.exe` inside a clean Windows Sandbox / VM without Python, Tesseract, or llama.cpp.
2. Execute the 10-point download, SHA-256, extraction, real OCR, offline, and restart persistence checks for every engine above.
3. Update this matrix with observed `PASS` / `FAIL` results.
