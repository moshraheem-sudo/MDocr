"""Call the Rust worker's PaddleOCR engine on one page image and score it.

Reports: paddle_status, paddle_verify (real session load in the isolated
--paddle-worker child), first-inference time, extracted text, CER/WER vs
ground truth, and sampled peak working set of the worker process tree
(worker + child, where the ONNX sessions actually live)."""
import base64, ctypes, json, subprocess, sys, threading, time
from ctypes import wintypes
import pymupdf


class _PMC(ctypes.Structure):
    _fields_ = [("cb", wintypes.DWORD), ("pageFaults", wintypes.DWORD),
                ("peakWS", ctypes.c_size_t), ("ws", ctypes.c_size_t),
                ("peakPagefile", ctypes.c_size_t), ("pagefile", ctypes.c_size_t),
                ("peakPaged", ctypes.c_size_t), ("paged", ctypes.c_size_t)]


class _PE32(ctypes.Structure):
    _fields_ = [("dwSize", wintypes.DWORD), ("cntUsage", wintypes.DWORD),
                ("th32ProcessID", wintypes.DWORD), ("th32DefaultHeapID", ctypes.c_size_t),
                ("th32ModuleID", wintypes.DWORD), ("cntThreads", wintypes.DWORD),
                ("th32ParentProcessID", wintypes.DWORD), ("pcPriClassBase", wintypes.LONG),
                ("dwFlags", wintypes.DWORD), ("szExeFile", wintypes.WCHAR * 260)]


def _ws_bytes(pid):
    k32 = ctypes.windll.kernel32
    h = k32.OpenProcess(0x1000 | 0x10, False, pid)  # QUERY_INFORMATION | VM_READ
    if not h:
        return 0
    try:
        m = _PMC(); m.cb = ctypes.sizeof(m)
        if ctypes.windll.psapi.GetProcessMemoryInfo(h, ctypes.byref(m), m.cb):
            return m.ws
        return 0
    finally:
        k32.CloseHandle(h)


def _tree_pids(root_pid):
    k32 = ctypes.windll.kernel32
    snap = k32.CreateToolhelp32Snapshot(0x2, 0)  # TH32CS_SNAPPROCESS
    if snap == -1:
        return [root_pid]
    pids, parents, pe = [root_pid], {}, _PE32()
    pe.dwSize = ctypes.sizeof(pe)
    try:
        if k32.Process32FirstW(snap, ctypes.byref(pe)):
            while True:
                parents[pe.th32ProcessID] = pe.th32ParentProcessID
                if not k32.Process32NextW(snap, ctypes.byref(pe)):
                    break
    finally:
        k32.CloseHandle(snap)
    frontier = [root_pid]
    while frontier:
        nxt = []
        for pid, ppid in parents.items():
            if ppid in frontier and pid not in pids:
                pids.append(pid); nxt.append(pid)
        frontier = nxt
    return pids


def _sample_peak(root_pid, stop, peaks):
    while not stop.is_set():
        for pid in _tree_pids(root_pid):
            ws = _ws_bytes(pid)
            if ws > peaks.get(pid, 0):
                peaks[pid] = ws
        stop.wait(0.05)

import os
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "work"))
from score import cer, wer

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Benchmark the newly staged release worker only (build-manifest gated by SAFE_TEST).
WORKER = ROOT + r"\distribution\win-x64-next\moss-ocr-studio.exe"


def call(proc, req):
    proc.stdin.write(json.dumps(req) + "\n")
    proc.stdin.flush()
    return json.loads(proc.stdout.readline())


def main(pdf, page=0, engine="ocr_paddle"):
    import os
    if not os.path.exists(WORKER):
        print(f"ERROR: staged worker not found at {WORKER}. Run RUN_SAFE_BUILD.bat first.")
        return 2
    doc = pymupdf.open(pdf)
    pix = doc[page].get_pixmap(dpi=200, alpha=True)
    data = base64.b64encode(pix.samples).decode()
    proc = subprocess.Popen([WORKER, "--worker"], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                            text=True, encoding="utf-8", bufsize=1,
                            env={**__import__("os").environ, "MOSS_DATA_DIR": ROOT + r"\data",
                                 "LITEPARSE_MODEL_DIR": ROOT + r"\data\models"})
    t0 = time.time()
    status = call(proc, {"cmd": "paddle_status"})
    t1 = time.time()
    print("status", status)
    verify = call(proc, {"cmd": "paddle_verify"})
    t2 = time.time()
    print("verify", verify)
    if not verify.get("ok"):
        proc.kill()
        print("ERROR paddle_verify:", verify.get("error"))
        return 1
    peaks, stop = {}, threading.Event()
    sampler = threading.Thread(target=_sample_peak, args=(proc.pid, stop, peaks), daemon=True)
    sampler.start()
    res = call(proc, {"cmd": engine, "data": data, "width": pix.width, "height": pix.height})
    t3 = time.time()
    stop.set(); sampler.join(timeout=2)
    proc.kill()
    if not res.get("ok"):
        print("ERROR", res.get("error"))
        return 1
    text = res["result"]["text"]
    peak_mb = sum(peaks.values()) / (1024 * 1024)
    print(f"status {t1-t0:.2f}s verify(load) {t2-t1:.2f}s ocr {t3-t2:.2f}s "
          f"chars {len(text)} peakWS {peak_mb:.1f} MB (worker+child sampled)")
    print(text)
    truth = json.load(open(ROOT + r"\work\corpus\ground_truth.json", encoding="utf-8"))
    if "2col" in pdf:
        key = "ar2col"
    elif "ar-" in pdf:
        key = "ar"
    elif "en-" in pdf:
        key = "en"
    else:
        key = "mixed"
    if page >= len(truth.get(key, [])):
        print(f"ERROR: ground truth '{key}' has {len(truth.get(key, []))} page(s); page {page} out of range.")
        return 2
    ref = "\n".join(truth[key][page])
    print(f"CER {cer(ref, text):.4f}  WER {wer(ref, text):.4f}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1], int(sys.argv[2]) if len(sys.argv) > 2 else 0))
