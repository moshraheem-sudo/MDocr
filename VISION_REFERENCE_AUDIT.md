# OCR Vision AI v13.0 — static reference audit (2026-12-12)

Read-only static audit of `D:\App Window\OCR Vision AI v13.0` (11 GB).
Reference kept unchanged. No model was executed; hashes are SHA-256 of file
bytes computed read-only. Safe Development Mode remains in force: nothing
below was integrated or executed in this session.

## Project shape

| Item | Detail |
| --- | --- |
| Source | Single file `OCR_Pro_Tool.py` (43,839 bytes, ~780 lines) + `setup.py` (build manager) + `requirements.txt` |
| App | CustomTkinter GUI, AR/EN i18n dictionaries, dark/light, image open/clipboard paste (jpg/png/bmp only — **no PDF support**) |
| Packaged exe | `OCR Vision AI Pro.exe` (295,616,092 bytes, PyInstaller onefile; models/Tesseract are external sidecar folders) |
| Installer | `.iss` (Inno Setup script present) |
| Runtime deps | easyocr, llama-cpp-python, customtkinter, Pillow, huggingface_hub, opencv, numpy, pandas, requests, arabic-reshaper, python-bidi, python-docx, pytesseract (torch arrives transitively via EasyOCR) |
| Sidecar folders | `models/` 8.8 GB, `easyocr_models/` 285 MB, `Tesseract-OCR/` 892 MB (bundled UB-Mannheim-style tree, ~120 languages) |

## Actual implementations (from source, not dependencies)

1. **EasyOCR** (`ocr_with_easyocr_pil`): lazy singleton
   `easyocr.Reader(['ar','en'], gpu=False, model_storage_directory=easyocr_models, download_enabled=False)`;
   `readtext(detail=1, paragraph=False)` → **custom line grouping**: sort boxes
   by centre-y, group within `0.6 × avg_box_height`, sort each line by
   centre-x **descending** (RTL-first), join with spaces. Reusable generic
   technique; MOSS's own ordering (PaddleOCR/Windows-OCR specific) is separate.
2. **Tesseract** (`ocr_with_tesseract_pil`): bundled `tesseract.exe` via
   pytesseract, `TESSDATA_PREFIX` set, grayscale conversion only,
   `--oem 3 --psm 3`, `ara+eng`.
3. **LLM text correction/translation** (`_ai_task`): local **text-only**
   llama.cpp (`Llama(model_path=…, n_ctx=2048, n_threads=cpu-1)`, temp 0.1
   fix / 0.3 translate, max 1024 tokens, Arabic prompts) **or** cloud APIs
   (Groq llama-3.3-70b, OpenRouter Gemma-4/Nemotron) with user API keys.
   Local model auto-detection picks the **largest .gguf** in `models/`
   (would select the 3.5 GB 7B file). The two `mmproj-*.gguf` vision
   projectors are present but **never used by this source** (no multimodal
   call exists). Correction prompts instruct spelling repair — by design it
   can alter/invent text, which conflicts with MOSS's "never invent text" rule.
4. **Arabic shaping**: `fix_for_display` (arabic_reshaper + python-bidi
   `get_display`) for Tk rendering; `fix_for_save` **also reshapes saved
   text into presentation forms** — an anti-pattern for MOSS, which must
   preserve logical-order UTF-8 (as Ocr Md/MOSS already do). Do not transfer.
5. **Exports**: TXT (utf-8-sig), DOCX (python-docx, every line a
   right-aligned paragraph), XLSX (pandas, single cell). No page structure,
   no progressive/PDF processing, no model-manager integrity UI.
6. **Threading**: worker threads + Tk `after(0, …)` UI marshalling (same
   pattern family as Ocr Md Qt signals; MOSS already exceeds it).

## Model inventory (sizes + SHA-256)

| File | Bytes | SHA-256 | Identity / notes |
| --- | --- | --- | --- |
| `models/model.gguf` | 2,104,932,768 | `626b4a6678b86442240e33df819e00132d3ba7dddfe1cdc4fbb18e0a9615c62d` | Qwen2.5-3B-Instruct Q4_K_M (HF cache metadata etag matches this hash) — text LLM |
| `models/Qwen2-VL-2B-Instruct-Q4_K_M.gguf` | 986,047,232 | `4ef095263343fc1237e8ca879790bb262bcf209f082e0a9bfce219b7ece55e8b` | Qwen2-VL-2B vision-language (quantized) |
| `models/mmproj-Qwen2-VL-2B-Instruct-f16.gguf` | 1,331,656,192 | `05cc3ae461a7b6aa4023312ccab549ecab77cf8677efee04f049fcbab55b8bc3` | vision projector for above (unused by source) |
| `models/Qwen_Qwen2.5-VL-7B-Instruct-IQ3_M.gguf` | 3,574,010,688 | `b49fb8ab4ff54dbda6f46282233c294fd0b5791b0f1b6697974f4d1c2c14e88c` | Qwen2.5-VL-7B vision-language (IQ3_M quant) |
| `models/mmproj-Qwen_Qwen2.5-VL-7B-Instruct-f16.gguf` | 1,354,162,912 | `c24a7f5fcfc68286f0a217023b6738e73bea4f11787a43e8238d4bb1b8604cde` | vision projector for 7B (unused by source) |
| `easyocr_models/arabic.pth` | 215,400,714 | `2a9afd42c374deb98aed0b53c9b77d75e1d00d4e0501f3b0276c54190c89b1a8` | EasyOCR Arabic recognition weights (PyTorch) |
| `easyocr_models/craft_mlt_25k.pth` | 83,152,330 | `4a5efbfb48b4081100544e75e1e2b57f8de3d84f213004b14b85fd4b3748db17` | EasyOCR CRAFT text detector |
| `Tesseract-OCR/tessdata/ara.traineddata` | 1,432,056 | `e3206d3dc87fd50c24a0fb9f01838615911d25168f4e64415244b67d2bb3e729` | **byte-identical to MOSS `tessdata_fast/ara.traineddata`** |
| `Tesseract-OCR/tessdata/eng.traineddata` | 4,113,088 | `7d4322bd2a7749724879683fc3912cb542f19906c83bcc1a52132556427170b2` | standard tessdata eng (ours: UB-Mannheim bundled eng) |
| `Tesseract-OCR/tesseract.exe` | 1,585,024 | `babb405f4366b480d02cd8ff2bac8d497170f6c1711ce6f3d5d8bf0fb7fa6ed9` | **byte-identical to MOSS `data/tools/tesseract/tesseract.exe`** |

No ONNX/Safetensors files, no layout/table/formula-specific models, no
tokenizer files beyond GGUF-embedded vocabularies. The only LICENSE file in
the tree is Tesseract's (`Tesseract-OCR/doc/LICENSE`, Apache-2.0); no license
files ship for the GGUF or EasyOCR weights — upstream terms must be verified
before any reuse (EasyOCR code/weights are Apache-2.0 upstream; Qwen2-VL /
Qwen2.5-VL terms vary by size/release and were **not** verified here).

## Classification for MOSS integration

| Component | Class | Rationale |
| --- | --- | --- |
| Tesseract runtime + `ara.traineddata` | **Duplicate capability** | Byte-identical to MOSS copies (hashes above); MOSS additionally has `tessdata_best` which the reference lacks. Reuse existing files; nothing to copy. |
| Tesseract integration path (grayscale, `--oem 3 --psm 3`, `ara+eng`) | Already integrated (equivalent) | MOSS plan already covers Fast/Best individually via existing runtime; reference uses bundled `tessdata` (standard), not fast/best split. |
| EasyOCR line-grouping algorithm (cy-sort, 0.6×height, RTL cx-desc) | **Useful lightweight integration** (technique only) | Generic, legally clean to re-implement; candidate cross-check for PaddleOCR line ordering. No code copied. |
| EasyOCR engine (CRAFT + arabic.pth, PyTorch CPU) | **Optional advanced / deferred** | 285 MB weights + ~0.5 GB torch runtime; EasyOCR Arabic accuracy on MOSS corpus unmeasured. Deferred under Safe Mode (no torch installs). |
| Qwen2-VL-2B + projector (llama.cpp vision) | **Optional advanced / deferred** | End-to-end VLM document OCR: layout/table-aware potential, but ≥4 GB RAM, slow on CPU, multimodal path not even exercised by reference source. License unverified. |
| Qwen2.5-VL-7B IQ3 + projector | **Optional advanced / deferred** | Heavier (4.9 GB combined); same caveats, higher. |
| Qwen2.5-3B text GGUF (`model.gguf`) for correction | **Incompatible with policy as-is** | LLM "fix" rewrites spelling/text — conflicts with MOSS never-invent rule; would only ever be an explicit, labelled, user-invoked option. Deferred. |
| Cloud LLM providers (Groq/OpenRouter + API keys) | **Incompatible** | Web/API dependency violates MOSS offline native architecture. |
| `fix_for_save` arabic_reshaper output | **Incompatible** | Presentation-form saved text breaks logical UTF-8/copy/export fidelity. |
| Reference DOCX export | Duplicate (inferior) | MOSS DOCX export (RTL/bidi, fonts, lists, page breaks, footer) already exceeds it. |
| Python GUI/threading patterns | Duplicate capability | MOSS native WPF + Ocr Md progressive patterns already cover this. |

## Expected benefits if later approved (not now)

- EasyOCR Arabic as an independent sequential comparator on the MOSS corpus
  (CER/WER vs PaddleOCR/OCRia/Tesseract) — only after Safe-Mode gates pass.
- Qwen2-VL-2B as a layout/table-aware comparator for multi-column/tables —
  only with verified license, ≥4 GB free RAM headroom, and explicit approval;
  llama.cpp runtime would live outside the WPF worker as an isolated helper.
- Zero benefit from copying Tesseract files (identical hashes).

## Appendix — transfer actions taken (2026-12-12 final recovery, static only)

- Tesseract runtime/`ara.traineddata`: NOT copied (byte-identical hashes to
  MOSS copies). MOSS Tesseract Fast/Best integration uses the pre-existing
  `data/tools/tesseract/` files only.
- Centre-y line grouping: reimplemented as `TextTools.GroupBoxesToLines`
  (configurable factor, default 0.6× average height; RTL-first ordering for
  Arabic-majority rows; column-gap segment split; logical Unicode only —
  presentation-form output is never produced or saved). Applied to PaddleOCR
  box results in the WPF layer. Effectiveness validation pending the
  controlled test ladder (executable testing currently blocked).
- EasyOCR weights, Qwen GGUFs/projectors: NOT copied, NOT activated,
  reference locations untouched. Documented as disabled optional engines in
  `native-wpf/Moss.Native/OptionalEngines.cs` with sizes, SHA-256 prefixes,
  runtime/memory requirements and licence caveats from the inventory above.
- Cloud correction providers and `fix_for_save` reshaping: not transferred
  (incompatible classifications above stand).
