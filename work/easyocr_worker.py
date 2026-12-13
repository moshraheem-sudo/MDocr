"""Local CPU OCR. One cached Reader, no network access."""
import os
import time
import json
os.environ["OMP_NUM_THREADS"] = "2"
os.environ["MKL_NUM_THREADS"] = "2"
import sys
import traceback

if hasattr(sys.stdin, "reconfigure"):
    sys.stdin.reconfigure(encoding="utf-8", errors="replace")
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="strict")
if hasattr(sys.stderr, "reconfigure"):
    sys.stderr.reconfigure(encoding="utf-8", errors="replace")

_reader = None


_key = None

def ensure_reader(model_dir, profile):
    global _reader, _key
    if _key != (model_dir, profile):
        _reader = _key = None
        import gc
        gc.collect()
        import torch
        torch.set_num_threads(2)
        from easyocr import Reader

        _reader = Reader(
            {"ar": ["ar"], "mixed": ["ar", "en"], "en": ["en"]}[profile],
            gpu=False,
            model_storage_directory=model_dir,
            download_enabled=False,
            quantize=True,
            verbose=False,
        )
        _key = (model_dir, profile)
    return _reader


def handle(request):
    start = time.perf_counter()
    reader = ensure_reader(request["model_dir"], request.get("profile", "ar"))
    ready = time.perf_counter()
    if request.get("verify"):
        return {"ok": True}
    timings = {"init": ready-start}
    for stage in ("detect", "recognize"):
        original = getattr(type(reader), stage)
        def timed(*args, _fn=original, _stage=stage, **kwargs):
            stamp = time.perf_counter()
            result = _fn(reader, *args, **kwargs)
            timings[_stage] = time.perf_counter()-stamp
            return result
        setattr(reader, stage, timed)
    try:
        canvas_size = int(request.get("canvas_size", 1920))
        results = reader.readtext(
            request["image"],
            decoder="greedy",
            batch_size=1,
            workers=0,
            rotation_info=None,
            canvas_size=canvas_size,
            adjust_contrast=0.0,
        )
    finally:
        for stage in ("detect", "recognize"):
            delattr(reader, stage)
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
    return {"ok": True, "timings": timings, "lines": lines, "text": "\n".join(line["text"] for line in lines)}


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


def setup(root):
    """Resolve official wheel metadata before requesting installation consent."""
    import hashlib
    import re
    import subprocess
    import tempfile
    import urllib.parse as url
    import urllib.request as http
    from pathlib import Path
    from html import unescape

    if sys.version_info[:2] not in [(3, 11), (3, 12), (3, 13)] or sys.maxsize < 2**32:
        raise RuntimeError("Setup requires Windows x64 CPython 3.11–3.13")
    from pip._vendor.packaging.tags import sys_tags
    from pip._vendor.packaging.utils import parse_wheel_filename
    supported = set(sys_tags())
    wheels = []
    for package, version in [("torch","2.8.0"),("torchvision","0.23.0")]:
        index = "https://download.pytorch.org/whl/cpu/" + package + "/"
        with http.urlopen(index, timeout=45) as response:
            links = re.findall('href="([^"]+)"', response.read().decode())
        for link in links:
            full = url.urljoin(index, unescape(link))
            filename = url.unquote(url.urlsplit(full).path.split("/")[-1])
            if not filename.startswith(package+"-"+version+"+cpu-") or not filename.endswith("win_amd64.whl"):
                continue
            if not parse_wheel_filename(filename)[3] & supported:
                continue
            digest = url.parse_qs(url.urlsplit(full).fragment)["sha256"][0]
            with http.urlopen(http.Request(full, method="HEAD"), timeout=45) as response:
                size = int(response.headers["Content-Length"])
            wheels.append((filename, full, digest, size))
            break
        else:
            raise RuntimeError("Compatible CPU wheel unavailable for "+package)

    packages = """easyocr==1.7.2 opencv-python-headless==4.11.0.86 numpy==2.2.6
    scipy==1.15.3 Pillow==11.3.0 scikit-image==0.25.2 python-bidi==0.6.6
    PyYAML==6.0.2 Shapely==2.1.1 pyclipper==1.3.0.post6 ninja==1.11.1.4
    filelock==3.18.0 typing-extensions==4.14.1 sympy==1.14.0 networkx==3.4.2
    jinja2==3.1.6 fsspec==2025.7.0 setuptools==80.9.0 mpmath==1.3.0
    MarkupSafe==3.0.2 imageio==2.37.0 tifffile==2025.5.10 packaging==25.0
    lazy-loader==0.4""".split()
    for spec in packages:
        name, version = spec.split("==")
        with http.urlopen(f"https://pypi.org/pypi/{name}/{version}/json", timeout=45) as response:
            files = json.load(response)["urls"]
        item = next((f for f in files if not f["yanked"] and f["filename"].endswith(".whl")
                     and parse_wheel_filename(f["filename"])[3] & supported), None)
        if not item:
            raise RuntimeError("Missing compatible wheel for "+spec)
        wheels.append((item["filename"], item["url"], item["digests"]["sha256"], item["size"]))
    total = sum(w[3] for w in wheels)
    print("TOTAL", total, flush=True)
    if input() != "yes":
        print("Cancelled")
        return
    dest = Path(root) / "runtime" / "easy"
    dest.parent.mkdir(parents=True, exist_ok=True)
    if dest.exists():
        raise RuntimeError("Existing private environment preserved. Select another storage folder.")
    with tempfile.TemporaryDirectory(dir=dest.parent) as folder:
        done = 0
        started = time.monotonic()
        paths = []
        for filename, link, digest, size in wheels:
            path = Path(folder) / filename
            if path.name != filename or url.urlsplit(link).scheme != "https":
                raise ValueError("Invalid wheel location")
            sha = hashlib.sha256()
            with http.urlopen(link, timeout=90) as response, path.open("xb") as out:
                while block := response.read(1024*1024):
                    done += len(block)
                    if done > total:
                        raise ValueError("Size mismatch")
                    sha.update(block)
                    out.write(block)
                    print(f"{done/total:.1%}  {done/1048576:.1f}/{total/1048576:.1f} MiB  {done/1048576/(time.monotonic()-started):.1f} MiB/s")
            if path.stat().st_size != size or sha.hexdigest() != digest:
                raise ValueError("Integrity failure for "+filename)
            paths.append(str(path))
        env = Path(folder) / "env"
        subprocess.run([sys.executable,"-I","-m","venv",str(env)],check=True)
        py = str(env / "Scripts" / "python.exe")
        subprocess.run([py,"-I","-m","pip","--isolated","install","--no-index","--no-deps",*paths],check=True)
        subprocess.run([py,"-I","-m","pip","check"],check=True)
        subprocess.run([py,"-I","-c","import torch,easyocr; assert torch.version.cuda is None"],check=True)
        env.rename(dest)
        print("CPU runtime installed")


if __name__ == "__main__":
    if sys.argv[1:2] == ["--setup"]:
        setup(sys.argv[2])
    else:
        try:
            main()
        except Exception as exc:
            print(json.dumps({"ok": False, "error": str(exc)}, ensure_ascii=False), flush=True)
