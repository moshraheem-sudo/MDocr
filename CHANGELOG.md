# Changelog

## v1.0.0 (2026-12-13)
- Rebranded application and Inno Setup installer to **MDocr v1.0** (`MDocr-v1.0-Setup.exe`) with `MDocr.ico`.
- Upgraded `liteparse` to `2.23.4` and added `parse_pdf_page` worker command for OCRia-nano 1.5.
- Fixed Nuqta `moss-benchmark.json` missing directory exception, updated HuggingFace SHA-256 hashes, and added auto-corpus discovery.
- Fixed EasyOCR UTF-8 encoding (`PYTHONUTF8=1`, `PYTHONIOENCODING=utf-8`, `sys.std*.reconfigure`) and added greedy decoding / `canvas_size` optimizations.
- Fixed `WindowsOcr.cs` `Assets\winocr.ps1` path resolution.
- Added `RuntimeManagerWindow` GitHub redirect/30-min timeout support and `data/runtimes/` auto-discovery.
- Added PDF (Print) and Word (`.rtf`) export options in `Export ▾` card.
