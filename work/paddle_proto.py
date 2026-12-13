"""Prototype for PP-OCRv5 Arabic det+rec, mirroring the Rust port that follows."""
import sys, time, math
import numpy as np
import cv2
import onnxruntime as ort

import os
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
D = os.path.join(ROOT, "data", "models", "paddle-ppocrv5-ar")
DICT = [l for l in open(D + r"\rec_dict.txt", encoding="utf-8").read().split("\n")]

def det_prep(img):
    h, w = img.shape[:2]
    ratio = 1.0
    if min(h, w) < 960:
        ratio = 960.0 / min(h, w)
    if max(h, w) * ratio > 2000:
        ratio = 2000.0 / max(h, w)
    nh, nw = max(32, int(round(h * ratio / 32) * 32)), max(32, int(round(w * ratio / 32) * 32))
    r = cv2.resize(img, (nw, nh))
    x = r.astype(np.float32) / 255.0
    x = (x - np.array([0.485, 0.456, 0.406], np.float32)) / np.array([0.229, 0.224, 0.225], np.float32)
    return np.ascontiguousarray(x.transpose(2, 0, 1)[None]), (h / nh, w / nw)

def db_post(prob, thresh=0.3, box_thresh=0.6, unclip=1.5, scale=(1, 1)):
    m = (prob[0, 0] > thresh).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m, 4)
    boxes = []
    sy, sx = scale
    for i in range(1, n):
        x, y, w, h, area = stats[i]
        if area < 3 or h < 3:
            continue
        score = float(prob[0, 0, y:y + h, x:x + w][lab[y:y + h, x:x + w] == i].mean())
        if score < box_thresh:
            continue
        d = w * h * unclip / (2.0 * (w + h))
        x0, y0 = max(0, x - d), max(0, y - d)
        x1, y1 = x + w + d, y + h + d
        boxes.append((x0 * sx, y0 * sy, x1 * sx, y1 * sy, score))
    boxes.sort(key=lambda b: (round(b[1] / 12), b[0]))
    return boxes

def rec_prep(crop, h=48):
    ch, cw = crop.shape[:2]
    nw = max(16, int(round(cw * h / max(ch, 1))))
    r = cv2.resize(crop, (nw, h))
    x = r.astype(np.float32) / 255.0
    x = (x - 0.5) / 0.5
    return np.ascontiguousarray(x.transpose(2, 0, 1)[None])

AR = lambda c: "\u0600" <= c <= "\u06ff" or "\ufe70" <= c <= "\ufeff"

def visual_to_logical(text):
    """PaddleOCR reads an Arabic line in image order (right to left in the text)."""
    if not any(AR(c) for c in text):
        return text
    words = text.split(" ")
    words = ["".join(reversed(w)) if sum(1 for c in w if AR(c)) * 2 >= sum(1 for c in w if c.isalnum()) else w for w in words]
    return " ".join(reversed(words))


def decode(out):
    idx = out[0].argmax(1)
    keep = [(i, int(k)) for i, k in enumerate(idx) if k != 0 and (i == 0 or int(idx[i - 1]) != k)]
    txt = "".join(DICT[k - 1] if 1 <= k <= len(DICT) else " " if k == len(DICT) + 1 else "" for _, k in keep)
    probs = out[0].max(1)
    sc = float(np.mean([probs[i] for i, _ in keep])) if keep else 0.0
    return txt, sc

def main(path):
    det = ort.InferenceSession(D + r"\det.onnx", providers=["CPUExecutionProvider"])
    rec = ort.InferenceSession(D + r"\rec.onnx", providers=["CPUExecutionProvider"])
    img = cv2.imdecode(np.fromfile(path, np.uint8), cv2.IMREAD_COLOR)
    t0 = time.time()
    x, sc = det_prep(img)
    prob = det.run(None, {"x": x})[0]
    boxes = db_post(prob, scale=sc)
    t1 = time.time()
    lines = []
    for b in boxes:
        x0, y0, x1, y1 = [int(round(v)) for v in b[:4]]
        crop = img[max(0, y0):y1, max(0, x0):x1]
        if crop.size == 0:
            continue
        out = rec.run(None, {"x": rec_prep(crop)})[0]
        txt, s = decode(out)
        if txt.strip():
            lines.append((b, txt, s))
    t2 = time.time()
    print(f"det {t1-t0:.3f}s rec {t2-t1:.3f}s boxes {len(boxes)}")
    for b, txt, s in lines:
        print(f"[{s:.2f}] raw    {txt}")
        print(f"[{s:.2f}] sorted {visual_to_logical(txt)}")
    print("--- plain ---")
    print("\n".join(visual_to_logical(t) for _, t, _ in lines))

if __name__ == "__main__":
    main(sys.argv[1])
