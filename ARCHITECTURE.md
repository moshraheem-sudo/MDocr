# MDocr v1.0 — Architecture

- **UI Layer (`Moss.Native`)**: .NET 8 WPF application handling PDF/image viewing, progressive page-by-page extraction, RTL/LTR formatting, and TXT/Markdown/RTF/PDF export.
- **Rust Worker (`moss-ocr-studio.exe --worker`)**: Stdio JSON-RPC worker for PDFium rendering, native PDF text extraction, OCRia-nano 1.5 (`LiteParse 2.23.4`), and PaddleOCR/Squiddle ONNX inference.
- **Python Worker (`easyocr_worker.py`)**: Persistent UTF-8 subprocess (`PYTHONUTF8=1`, `PYTHONIOENCODING=utf-8`) for CPU EasyOCR inference.
- **llama.cpp Worker (`NuqtaWorker.cs`)**: Persistent `llama-server.exe` process for Nuqta 0.8B / 4B GGUF models.
- **Storage**: Models under `data/models/`, portable runtimes under `data/runtimes/` (excluded from base installer).
