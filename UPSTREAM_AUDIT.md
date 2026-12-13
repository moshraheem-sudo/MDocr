# Upstream audit

- LiteParse: https://github.com/run-llama/liteparse — Apache-2.0; OCRia-nano opt-in, `lit models pull ocria-nano`; model directory controlled by `LITEPARSE_MODEL_DIR`.
- LiteParse Desktop: https://github.com/run-llama/liteparse-desktop — Tauri + React reference; OCR disabled in its example. License for its source was not verified, so no code copied.
- OCRia-nano model: https://huggingface.co/llamaindex/OCRia-nano — versioned 1.5 package; license separately restricts competing products and some commercial use.
- OCRia guide: https://developers.llamaindex.ai/liteparse/guides/ocria-nano/ — official pull verifies SHA-256 and downloads ONNX Runtime.

Further source/API/version audit is required before backend integration.
