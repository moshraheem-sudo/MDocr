"""Isolated CPU-only EasyOCR worker for MOSS OCR Studio (Arabic).

Protocol: one JSON request per line on stdin, one JSON response per line on
stdout. The EasyOCR Reader is created lazily on the first request, with
gpu=False and download_enabled=False, and model files are read only from the
existing local folder (data/models/easyocr_models: craft_mlt_25k.pth detector
+ arabic.pth recognizer). Nothing is downloaded here, ever. The WPF host
starts this process on first EasyOCR use and kills it when done, so no
PyTorch memory is held while other engines run.
"""
import json
import sys
import traceback

_reader = None


def ensure_reader(model_dir):
    global _reader
    if _reader is None:
        from easyocr import Reader

        _reader = Reader(
            ["ar"],
            gpu=False,
            model_storage_directory=model_dir,
            download_enabled=False,
            verbose=False,
        )
    return _reader


def handle(request):
    reader = ensure_reader(request["model_dir"])
    results = reader.readtext(request["image"])
    lines = []
    for box, text, prob in results:
        xs = [float(p[0]) for p in box]
        ys = [float(p[1]) for p in box]
        lines.append(
            {
                "text": text,
                "x0": min(xs),
                "y0": min(ys),
                "x1": max(xs),
                "y1": max(ys),
                "conf": float(prob),
            }
        )
    return {"ok": True, "lines": lines, "text": "\n".join(line["text"] for line in lines)}


def main():
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            response = handle(json.loads(line))
        except Exception as exc:  # keep the worker alive; report honestly
            response = {"ok": False, "error": f"{type(exc).__name__}: {exc}", "trace": traceback.format_exc(limit=3)}
        sys.stdout.write(json.dumps(response, ensure_ascii=False) + "\n")
        sys.stdout.flush()


if __name__ == "__main__":
    main()
