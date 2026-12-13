"""Sweep detector input size and crop padding, report CER and time."""
import json, os, sys, time
import numpy as np, cv2, onnxruntime as ort

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
D = ROOT + r"\data\models\paddle-ppocrv5-ar"
sys.path.insert(0, ROOT + r"\work")
from score import cer, wer

DICT = open(D + r"\rec_dict.txt", encoding="utf-8").read().split("\n")
det = ort.InferenceSession(D + r"\det.onnx", providers=["CPUExecutionProvider"])
rec = ort.InferenceSession(D + r"\rec.onnx", providers=["CPUExecutionProvider"])
truth = json.load(open(ROOT + r"\work\corpus\ground_truth.json", encoding="utf-8"))


def boxes(img, long_side, unclip=1.5):
    h, w = img.shape[:2]
    r = long_side / max(h, w)
    nh, nw = int(round(h * r / 32) * 32), int(round(w * r / 32) * 32)
    x = cv2.resize(img, (nw, nh)).astype(np.float32) / 255.
    x = (x - np.array([.485, .456, .406], np.float32)) / np.array([.229, .224, .225], np.float32)
    prob = det.run(None, {"x": np.ascontiguousarray(x.transpose(2, 0, 1)[None])})[0]
    m = (prob[0, 0] > 0.3).astype(np.uint8)
    n, lab, st, _ = cv2.connectedComponentsWithStats(m, 4)
    sx, sy = w / nw, h / nh
    out = []
    for i in range(1, n):
        a, b, c, d, e = st[i]
        if e < 50 or d < 3:
            continue
        sc = prob[0, 0, b:b + d, a:a + c][lab[b:b + d, a:a + c] == i].mean()
        if sc < 0.6:
            continue
        dd = c * d * unclip / (2.0 * (c + d))
        out.append(((a - dd) * sx, (b - dd) * sy, (a + c + dd) * sx, (b + d + dd) * sy))
    out.sort(key=lambda q: (round(q[1] / 12), q[0]))
    return out


def read(crop):
    ch, cw = crop.shape[:2]
    rw = max(16, int(round(cw * 48 / ch)))
    rz = cv2.resize(crop, (rw, 48), interpolation=cv2.INTER_CUBIC)
    z = (rz.astype(np.float32) / 255. - .5) / .5
    o = rec.run(None, {"x": np.ascontiguousarray(z.transpose(2, 0, 1)[None])})[0][0]
    idx = o.argmax(1)
    keep = [(i, int(k)) for i, k in enumerate(idx) if k != 0 and (i == 0 or int(idx[i - 1]) != k)]
    txt = "".join(DICT[k - 1] if 1 <= k <= len(DICT) else (" " if k == len(DICT) + 1 else "") for _, k in keep)
    return txt


def rtl(t):
    AR = lambda c: "\u0600" <= c <= "\u06ff"
    if not any(AR(c) for c in t):
        return t
    ws = ["".join(reversed(w)) if sum(1 for c in w if AR(c)) * 2 >= max(1, sum(1 for c in w if c.isalnum())) else w for w in t.split(" ")]
    return " ".join(reversed(ws))


for long_side in (1280, 1600, 2000):
    for padf in (0.12, 0.25, 0.4):
        total_c = total_w = 0.0
        t0 = time.time()
        for page in range(2):
            img = cv2.imdecode(np.fromfile(ROOT + rf"\work\corpus\ar-p{page+1}.png", np.uint8), cv2.IMREAD_COLOR)
            h, w = img.shape[:2]
            txts = []
            for (x0, y0, x1, y1) in boxes(img, long_side):
                pad = (y1 - y0) * padf
                c = img[max(0, int(y0 - pad)):min(h, int(y1 + pad)), max(0, int(x0 - pad)):min(w, int(x1 + pad))]
                if c.size:
                    txts.append(rtl(read(c)))
            ref = "\n".join(truth["ar"][page])
            total_c += cer(ref, "\n".join(txts)); total_w += wer(ref, "\n".join(txts))
        print(f"det {long_side} pad {padf}: CER {total_c/2:.4f} WER {total_w/2:.4f} in {time.time()-t0:.2f}s for 2 pages")
