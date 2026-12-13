"""CER and WER against the corpus ground truth."""
import re
import unicodedata


def norm(s):
    s = unicodedata.normalize("NFC", s)
    s = re.sub(r"[ \t\u00a0]+", " ", s).strip()
    return s


def lev(a, b):
    if a == b:
        return 0
    if not a:
        return len(b)
    if not b:
        return len(a)
    prev = list(range(len(b) + 1))
    for i, ca in enumerate(a, 1):
        cur = [i]
        for j, cb in enumerate(b, 1):
            cur.append(min(prev[j] + 1, cur[j - 1] + 1, prev[j - 1] + (ca != cb)))
        prev = cur
    return prev[-1]


def cer(ref, hyp):
    r, h = norm(ref), norm(hyp)
    return lev(r, h) / max(1, len(r))


def wer(ref, hyp):
    r, h = norm(ref).split(), norm(hyp).split()
    return lev(r, h) / max(1, len(r))
