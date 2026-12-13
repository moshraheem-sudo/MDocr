"""Benchmark every working engine on the same scanned corpus pages: time, CER, WER, peak RAM."""
import json, os, subprocess, sys, time, base64
import pymupdf

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.path.insert(0, ROOT + r"\work")
from score import cer, wer

# Harnesses must target the newly staged release worker, never a stale build output.
WORKER = ROOT + r"\distribution\win-x64-next\moss-ocr-studio.exe"
WINOCR = ROOT + r"\native-wpf\Moss.Native\Assets\winocr.ps1"
CORPUS = ROOT + r"\work\corpus"
ENV = {**os.environ, "MOSS_DATA_DIR": ROOT + r"\data", "ORT_DISABLE_TELEMETRY": "1"}
TRUTH = json.load(open(CORPUS + r"\ground_truth.json", encoding="utf-8"))


class Worker:
    def __init__(self):
        self.p = subprocess.Popen([WORKER, "--worker"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                  text=True, encoding="utf-8", bufsize=1, env=ENV)

    def call(self, req):
        self.p.stdin.write(json.dumps(req) + "\n")
        self.p.stdin.flush()
        return json.loads(self.p.stdout.readline())

    def rss(self):
        out = subprocess.run(["powershell", "-NoProfile", "-Command",
                              f"(Get-Process -Id {self.p.pid}).PeakWorkingSet64"],
                             capture_output=True, text=True)
        return int(out.stdout.strip() or 0)

    def close(self):
        self.p.kill()


def cpu_of(pid):
    out = subprocess.run(["powershell", "-NoProfile", "-Command",
                          f"$p=Get-Process -Id {pid}; [math]::Round($p.TotalProcessorTime.TotalSeconds,2)"],
                         capture_output=True, text=True)
    try:
        return float(out.stdout.strip())
    except ValueError:
        return 0.0


def page_image(pdf, page, dpi=200):
    pix = pymupdf.open(pdf)[page].get_pixmap(dpi=dpi, alpha=True)
    return pix.width, pix.height, base64.b64encode(pix.samples).decode()


def run_worker_engine(w, cmd, pdf, pages):
    rows = []
    for page in pages:
        width, height, data = page_image(pdf, page)
        t = time.time()
        res = w.call({"cmd": cmd, "data": data, "width": width, "height": height})
        rows.append((time.time() - t, res))
    return rows


def main():
    if not os.path.exists(WORKER):
        print(f"ERROR: staged worker not found at {WORKER}. Run RUN_SAFE_BUILD.bat first;",
              "refusing to benchmark any other worker.")
        return 2
    results = {}
    for name in ("ar", "en", "mixed"):
        pdf = f"{CORPUS}\\{name}-scan.pdf"
        ref = "\n".join(TRUTH[name][0])
        entry = {}
        w = Worker()
        w.call({"cmd": "prepare_model"})
        w.call({"cmd": "paddle_status"})
        for label, cmd in (("OCRia-nano 1.5", "ocr_image"), ("PaddleOCR PP-OCRv5 Arabic", "ocr_paddle")):
            cpu0 = cpu_of(w.p.pid)
            runs = run_worker_engine(w, cmd, pdf, [0])
            cpu1 = cpu_of(w.p.pid)
            ok = runs[0][1].get("ok")
            text = runs[0][1]["result"]["text"] if ok else ""
            entry[label] = {"seconds": round(runs[0][0], 2), "cer": round(cer(ref, text), 4),
                            "wer": round(wer(ref, text), 4), "chars": len(text),
                            "cpu_seconds": round(cpu1 - cpu0, 2),
                            "peak_mb": round(w.rss() / 1048576, 0), "ok": ok,
                            "error": None if ok else runs[0][1].get("error")}
        w.close()
        # Windows OCR through the helper, both languages
        for label, lang in (("Windows OCR ar-SA", "ar-SA"), ("Windows OCR en-US", "en-US")):
            png = f"{ROOT}\\work\\corpus\\{name}-win.png"
            pymupdf.open(pdf)[0].get_pixmap(dpi=200).save(png)
            job = [{"id": "0", "path": png, "lang": lang}]
            jobfile = f"{ROOT}\\work\\corpus\\{name}-job.json"
            json.dump(job, open(jobfile, "w", encoding="utf-8"))
            outp = f"{ROOT}\\work\\corpus\\{name}-out.json"
            t = time.time()
            subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", WINOCR,
                            "-Job", jobfile, "-Out", outp], capture_output=True, text=True)
            seconds = time.time() - t
            try:
                data = json.load(open(outp, encoding="utf-8"))[0]
                text = data.get("text", "")
                entry[label] = {"seconds": round(seconds, 2), "cer": round(cer(ref, text), 4),
                            "wer": round(wer(ref, text), 4), "chars": len(text), "ok": data.get("ok"),
                            "error": data.get("error"),
                            "note": "raw helper text; the WPF app reorders Arabic lines before display"}
            except Exception as exc:
                entry[label] = {"error": str(exc)}
        # native text
        t = time.time()
        doc = pymupdf.open(pdf)
        native = doc[0].get_text()
        entry["Native PDF text (PDFium, via PyMuPDF here)"] = {"seconds": round(time.time() - t, 2),
                                                              "chars": len(native), "note": "no OCR"}
        results[name] = entry
        print(name, json.dumps(entry, indent=1))
    json.dump(results, open(ROOT + r"\work\bench_engines.json", "w", encoding="utf-8"), indent=1)


if __name__ == "__main__":
    sys.exit(main() or 0)
