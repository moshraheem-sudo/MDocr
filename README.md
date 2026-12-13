# MDocr v1.0

Windows desktop OCR and editable-document extraction.

Open or paste a PDF or image, extract text page by page with the engine of your
choice, review and edit the result in the built-in editor (Arabic RTL and
justified paragraphs preserved), then export to TXT, Markdown, Word (RTF) or
DOCX — with your edits included. PDF export is not offered.

## Install

- **Setup (recommended):** `MDocr-v1.0-Setup.exe` — installs to Program Files,
  Start-menu and optional desktop shortcuts.
- **Portable:** unzip `MDocr-v1.0-win-x64-FINAL.zip` anywhere and run
  `Moss.Native.exe`. No installation needed; model/runtime data is kept in a
  `data` folder next to the executable.

Requires 64-bit Windows 10/11. The portable build is self-contained
(.NET runtime included).

## Engines and models

Engines are selected per extraction; the engine used is reported in the status
bar and no substitute is ever used silently. Optional models and runtimes are
downloaded on demand via **Model Manager** / **Runtime Manager** (SHA-256
verified before install); they are not bundled in the portable ZIP.

Included/provisioned paths: OCRia-nano 1.5, PaddleOCR PP-OCRv5 (Arabic,
English), Squiddle PP-OCRv6 (Tiny/Small/Medium), Tesseract (Fast/Best/
Standard), EasyOCR (Arabic/English/Mixed), Windows OCR (Arabic/English),
Native PDF text, and an engine-compare mode. Nuqta GGUF engines are listed as
verification-required until their models and benchmark pass locally.

> **OCRia-nano license note:** the OCRia-nano weights are covered by the
> OCRia-nano-1 Model License (personal/research use permitted; a competing
> OCR product may need separate permission). They are not bundled; see
> `LICENSES.md`.

## Verify your download

Compare the SHA-256 of your download against `SHA256SUMS.txt` from the release:

```powershell
Get-FileHash .\\MDocr-v1.0-win-x64-FINAL.zip -Algorithm SHA256
```

## Development launch

`RUN_DEV.bat` builds incrementally and launches the app from source.
`RUN_SAFE_BUILD.bat` produces the verified release stage under
`distribution\\win-x64-next`. See `CHECKPOINT.md` for the release audit trail.

## Licenses

See `LICENSES.md` (also bundled in the portable ZIP) for the full
redistribution audit of bundled components, downloadable runtimes and models.
