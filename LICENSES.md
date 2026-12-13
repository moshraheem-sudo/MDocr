# Licenses and attribution

LiteParse engine: Apache-2.0 (https://github.com/run-llama/liteparse/blob/main/LICENSE).

OCRia-nano weights: OCRia-nano-1 Model License (https://huggingface.co/llamaindex/OCRia-nano/blob/main/LICENSE). Personal/research use is permitted subject to the full license. A competing OCR/parsing product may need separate permission. Model weights are not bundled.

ONNX Runtime: MIT.

## Redistribution audit (MDocr v1.0, 2026-12-13)

Bundled in the portable ZIP / Setup:
- MDocr WPF application and scripts (easyocr_worker.py, winocr.ps1): own code.
- Rust worker (moss-ocr-studio.exe): Tauri 2.13 (MIT/Apache-2.0), LiteParse 2.23.3 + liteparse-pdfium (Apache-2.0), ort/ONNX Runtime bindings (MIT), serde/serde_json, base64, tokio, reqwest (rustls), sha2, image (all MIT or Apache-2.0). All permissive.
- onnxruntime.dll: MIT.
- pdfium.dll: PDFium, BSD-3-Clause.
- D3DCompiler_47_cor3.dll, wpfgfx_cor3.dll, PresentationNative_cor3.dll, PenImc_cor3.dll, vcruntime140_cor3.dll: Microsoft .NET/WPF runtime and VC++ redistributable libraries, redistributable under Microsoft's distribution terms as part of a self-contained .NET publish.

Optional runtimes downloaded by the Runtime Manager (not bundled in the portable ZIP):
- Tesseract runtime ZIP: Tesseract OCR (Apache-2.0; full text in the archive's LICENSES.txt), Leptonica (BSD-2-Clause), plus permissive support libraries (zlib/png-style, BSD-style, libjpeg-turbo, giflib, libwebp).
- EasyOCR runtime ZIP: Python (PSF), PyTorch/torchvision (BSD-3-Clause), EasyOCR (Apache-2.0), OpenCV (Apache-2.0), NumPy/SciPy/scikit-image (BSD-3-Clause). Per-component license files are included inside the archive.

Models downloaded on demand by the Model Manager (never bundled; user downloads at own responsibility):
- PaddleOCR PP-OCRv5 / Squiddle PP-OCRv6 recognizers and detector: Apache-2.0.
- EasyOCR weights, Tesseract tessdata (fast/best/standard): Apache-2.0.
- Nuqta GGUF models (optional, not yet operational): publisher states Apache-2.0.
- OCRia-nano weights: covered by the OCRia-nano-1 Model License (LlamaIndex). Personal/research use is permitted subject to the full license; a competing OCR/parsing product may need separate permission. Weights are NOT bundled with MDocr and are downloaded only when the user chooses them in Model Manager.

Catalogue entries excluded from distribution over license terms: Kraken historical handwriting (CC-BY-NC-SA-4.0) and ocrs/RTen weights (CC-BY-SA-4.0); TrOCR entries excluded (no explicit weight license).
