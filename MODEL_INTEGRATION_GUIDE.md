# MDocr v1.0 — Model & Runtime Integration Guide

- **OCRia-nano 1.5**: ONNX models under `data/models/ocria-nano/` (OpenRAIL-M license; commercial use <$2M revenue & <$2M funding; no competing OCR service).
- **PaddleOCR / Squiddle**: ONNX models under `data/models/paddle-ppocrv5-*` and `squiddle-ppocrv6-*`.
- **Nuqta 0.8B / 4B**: GGUF + mmproj under `data/models/nuqta-*`, requires `llama-server.exe` and `moss-benchmark.json` verification.
- **EasyOCR**: Requires `data/runtimes/easyocr` (or compatible Python with `torch` + `easyocr`) and `data/models/easyocr_models`.
- **Tesseract 5**: Requires `data/runtimes/tesseract` (or `data/models/Tesseract` / `data/tools/tesseract`) and `.traineddata` files.
- **Runtime Downloads**: Hosted on GitHub Releases (`runtimes-v1`), SHA-256 verified before extraction.
