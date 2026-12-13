"""Tesseract Arabic Fast/Best scoring against the corpus (Level-1, one variant per run).

Usage: python work/test_tess.py <fast|best> [pages...]   e.g. python work/test_tess.py fast 1
Static fix (2026-12-12 recovery): ground_truth["ar"] is a list of pages, each a
list of lines, so the reference must flatten pages->lines before joining.
Do NOT run until Windows stability is cleared and the user approves resuming.
"""
import subprocess
import sys
import time

import os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "work"))
from score import cer, wer  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
EXE = ROOT + r"\data\tools\tesseract\tesseract.exe"


def main() -> int:
    if len(sys.argv) < 2 or sys.argv[1] not in ("fast", "best"):
        print(__doc__)
        return 2
    variant = sys.argv[1]
    pages = [int(a) for a in sys.argv[2:]] or [1]
    import json

    gt = json.load(open(ROOT + r"\work\corpus\ground_truth.json", encoding="utf-8"))
    tessdata = ROOT + rf"\data\tools\tesseract\tessdata_{variant}"
    ref = "\n".join(line for page in gt["ar"] for line in page) if len(pages) == len(gt["ar"]) \
        else "\n".join(line for p in pages for line in gt["ar"][p - 1])
    t0 = time.time()
    outs = []
    for pg in pages:
        r = subprocess.run(
            # Flags mirror the integrated worker config (ara+eng, --oem 3 --psm 3)
            # so CER/WER measures the shipped engine, not a different setup.
            [EXE, "--tessdata-dir", tessdata, ROOT + rf"\work\corpus\ar-p{pg}.png",
             "stdout", "-l", "ara+eng", "--psm", "3", "--oem", "3"],
            capture_output=True, text=True, encoding="utf-8", timeout=120)
        if r.returncode != 0:
            print(f"page {pg}: tesseract failed rc={r.returncode}: {r.stderr[:300]}")
            return 1
        outs.append("\n".join(line.strip() for line in r.stdout.splitlines() if line.strip()))
    hyp = "\n".join(outs)
    print(f"{variant}: {time.time() - t0:.2f}s for {len(pages)} page(s) "
          f"CER={cer(ref, hyp):.4f} WER={wer(ref, hyp):.4f} chars={len(hyp)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
