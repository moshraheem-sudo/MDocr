"""Safe L1 comparison. Run only through the locked SAFE_TEST harness."""
import ctypes
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
import pymupdf
from score import cer, wer

root = Path(__file__).resolve().parents[1]
corpus = root / "work" / "corpus"
tools = root / "data" / "tools" / "tesseract"
portable = root / "data" / "models" / "Tesseract-OCR"
truth = json.loads((corpus / "ground_truth.json").read_text(encoding="utf-8"))
profiles = [(tools, "tessdata_fast"), (portable, "tessdata"), (tools, "tessdata_best")]
if (tools / "tessdata_standard" / "ara.traineddata").is_file():
    profiles.append((tools, "tessdata_standard"))


class Memory(ctypes.Structure):
    _fields_ = [("cb", ctypes.c_uint32), ("faults", ctypes.c_uint32)] + [
        (key, ctypes.c_size_t) for key in ("peak", "working", "pp", "p", "np", "n", "file", "maxfile")]


def run(folder, profile, image, ref):
    exe = folder / "tesseract.exe"
    version = subprocess.check_output([str(exe), "--version"], timeout=15, stderr=subprocess.STDOUT).decode().splitlines()[0]
    start = time.perf_counter()
    with subprocess.Popen([str(exe), "--tessdata-dir", str(folder / profile), str(image),
                           "stdout", "-l", "ara+eng", "--oem", "3", "--psm", "3"],
                          env=dict(os.environ, OMP_THREAD_LIMIT="2"), stdout=subprocess.PIPE,
                          stderr=subprocess.PIPE, encoding="utf-8") as proc:
        try:
            out, err = proc.communicate(timeout=120)
        except subprocess.TimeoutExpired:
            proc.kill()
            raise
        seconds = time.perf_counter()-start
        if proc.returncode:
            raise RuntimeError(err)
        mem = Memory()
        mem.cb = ctypes.sizeof(mem)
        if not ctypes.windll.psapi.GetProcessMemoryInfo(ctypes.c_void_p(int(proc._handle)), ctypes.byref(mem), mem.cb):
            raise ctypes.WinError()
        print(json.dumps(dict(source=folder.name, profile=profile, sample=image.name, version=version,
                              CER=cer(ref,out), WER=wer(ref,out), seconds=seconds, peak_bytes=mem.peak)))


if __name__ == "__main__":
    with tempfile.TemporaryDirectory(dir=root / "work") as tmp:
        for lang in ("ar","en"):
            image = Path(tmp) / (lang+".png")
            with pymupdf.open(corpus / (lang+"-scan.pdf")) as pdf:
                pdf[0].get_pixmap(dpi=300, colorspace=pymupdf.csGRAY).save(image)
            for source, variant in profiles:
                run(source, variant, image, "\n".join(truth[lang][0]))
