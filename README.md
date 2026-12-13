# MDocr v1.0.0

Windows desktop OCR and editable-document extraction for Arabic and English documents.
Open or paste a PDF or image, extract text page by page, edit it in a document editor
with Arabic RTL and justified paragraphs preserved, and export to TXT, Markdown,
Word (RTF) or DOCX — including your edits. PDF *export* is intentionally not offered;
embedded PDF text can be extracted natively.

![MDocr main window](https://raw.githubusercontent.com/moshraheem-sudo/MDocr/main/docs/screenshots/app-main.png)

![MDocr editor with Arabic OCR result](https://raw.githubusercontent.com/moshraheem-sudo/MDocr/main/docs/screenshots/app-editor.png)

## Highlights

- **Multiple verified OCR engines**, selectable per extraction with the used engine
  always shown in the status bar (no silent substitution):
  OCRia-nano 1.5, PaddleOCR PP-OCRv5 (Arabic, English), Squiddle PP-OCRv6
  (Tiny/Small/Medium), Tesseract (Fast/Best/Standard), EasyOCR (Arabic/English/Mixed),
  Windows OCR (Arabic/English), Native PDF text, and an engine-compare mode.
- **Editable-document workflow:** Original / Formatted / Structured result views, a
  rich editor with fonts, lists and find/replace, and exports that carry your edits.
- **Arabic-first formatting:** RTL paragraphs, justification and complex-script runs
  are preserved in DOCX (`<w:bidi/>` / justified) and RTF output.
- **On-demand components:** optional engines, models and runtimes download through
  the built-in Model Manager / Runtime Manager with size and SHA-256 verification
  before installation. Nothing heavyweight is bundled or auto-activated.

## Installation

**Setup (recommended):** run `MDocr-v1.0-Setup.exe`. Per-user install (no admin
rights required), Start Menu shortcut, optional desktop icon. Upgrades and
uninstalls preserve everything under the app's `data` folder (downloaded models,
runtimes, settings and logs).

**Portable:** unzip `MDocr-v1.0-win-x64-FINAL.zip` anywhere and run
`Moss.Native.exe`. Self-contained (.NET runtime included). Model/runtime data is
kept in a `data` folder next to the executable.

### System requirements

- 64-bit Windows 10 or Windows 11
- 4 GB RAM minimum (8 GB recommended for EasyOCR)
- No GPU required; all bundled engines run on CPU
- Internet access only for optional model/runtime downloads

### Verify your download

Compare the SHA-256 of your file with `SHA256SUMS.txt`:

```powershell
Get-FileHash .\MDocr-v1.0-Setup.exe -Algorithm SHA256
```

## Optional runtimes (`runtimes-v1` release)

Tesseract and EasyOCR runtimes are published as the separate **`runtimes-v1`**
release. The app's Runtime Manager downloads, hash-verifies and installs them
automatically — no environment variables or manual steps needed.

## Licensing

See `LICENSES.md` in this repository for the full redistribution audit.
Note: the **OCRia-nano** model weights are covered by the OCRia-nano-1 Model
License (personal/research use permitted; a competing OCR product may need
separate permission). Weights are not bundled with MDocr and are downloaded
only when you choose them in Model Manager.

## Notes

- Nuqta GGUF engines are listed as *verification required* until their models
  and local benchmark pass; they are not operational in this release.
- Downloaded models/runtimes and your documents are never deleted by setup
  upgrades or uninstalls.
