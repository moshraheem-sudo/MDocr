"""Benchmark Nuqta GGUF profiles against the project's Arabic/English corpus.

Run only after the Safe Mode recovery gate is cleared and llama.cpp plus the
selected weights have been installed explicitly. The two model profiles are
started and measured sequentially; they are never loaded together.
"""
from __future__ import annotations

import argparse
import base64
import json
import os
import subprocess
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

import pymupdf

ROOT = Path(__file__).resolve().parents[1]
CORPUS = ROOT / "work" / "corpus"
sys.path.insert(0, str(ROOT / "work"))
from score import cer, wer  # noqa: E402

PROFILES = {
    "nuqta-0.8b": (
        "nuqta-ocr-0.8b-Q4_K_M.gguf",
        "nuqta-ocr-0.8b-mmproj-f16.gguf",
    ),
    "nuqta-4b": (
        "nuqta-ocr-4b-Q4_K_M.gguf",
        "nuqta-ocr-4b-mmproj-f16.gguf",
    ),
}
PROMPT = (
    "Transcribe the document exactly as written. Preserve Arabic spelling and "
    "visible tashkeel. Keep paragraphs and reading order; represent tables as "
    "Markdown tables. Preserve English text and mixed Arabic/English lines. "
    "Do not explain or summarize."
)


def call(url: str, payload: dict | None = None, timeout: float = 900) -> dict:
    data = None if payload is None else json.dumps(payload).encode("utf-8")
    request = urllib.request.Request(
        url, data=data, headers={"Content-Type": "application/json"},
    )
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.loads(response.read().decode("utf-8"))


def wait_ready(process: subprocess.Popen, base_url: str) -> float:
    started = time.perf_counter()
    deadline = started + 900
    while time.perf_counter() < deadline:
        if process.poll() is not None:
            raise RuntimeError(f"llama-server exited early with code {process.returncode}")
        try:
            call(base_url + "/health", timeout=2)
            return time.perf_counter() - started
        except (OSError, urllib.error.URLError, TimeoutError, json.JSONDecodeError):
            time.sleep(0.5)
    raise TimeoutError("llama-server did not finish loading within 15 minutes")


def peak_working_set(pid: int) -> int:
    command = (
        f"$p=Get-Process -Id {pid} -ErrorAction SilentlyContinue; "
        "if ($p) { [Console]::Write($p.PeakWorkingSet64) }"
    )
    result = subprocess.run(
        ["powershell", "-NoProfile", "-Command", command],
        capture_output=True, text=True, check=False,
    )
    try:
        return int(result.stdout.strip() or "0")
    except ValueError:
        return 0


def recognize(base_url: str, image: bytes) -> str:
    encoded = base64.b64encode(image).decode("ascii")
    response = call(base_url + "/v1/chat/completions", {
        "model": "nuqta",
        "temperature": 0,
        "max_tokens": 4096,
        "stream": False,
        "messages": [{"role": "user", "content": [
            {"type": "text", "text": PROMPT},
            {"type": "image_url", "image_url": {"url": f"data:image/png;base64,{encoded}"}},
        ]}],
    })
    return response["choices"][0]["message"]["content"]


def run_profile(name: str, runtime: Path, model_dir: Path, port: int) -> dict:
    model_name, mmproj_name = PROFILES[name]
    model, mmproj = model_dir / model_name, model_dir / mmproj_name
    if not runtime.is_file() or not model.is_file() or not mmproj.is_file():
        raise FileNotFoundError(f"Missing llama-server or paired model files for {name}")

    base_url = f"http://127.0.0.1:{port}"
    log_path = ROOT / "work" / f"{name}-llama-server.log"
    args = [
        str(runtime), "-m", str(model), "--mmproj", str(mmproj),
        "--ctx-size", "8192", "--image-max-tokens", "4096", "--temp", "0",
        "--threads", "2", "--host", "127.0.0.1", "--port", str(port),
    ]
    results: dict = {"profile": name, "pages": {}, "runtime": "llama.cpp CPU"}
    with log_path.open("wb") as log:
        process = subprocess.Popen(args, cwd=runtime.parent, stdout=log, stderr=subprocess.STDOUT)
        try:
            results["cold_load_seconds"] = round(wait_ready(process, base_url), 2)
            peak = 0
            for language in ("ar", "en", "mixed"):
                pdf = CORPUS / f"{language}-scan.pdf"
                if not pdf.is_file():
                    raise FileNotFoundError(pdf)
                document = pymupdf.open(pdf)
                pixmap = document[0].get_pixmap(dpi=200, alpha=False)
                image = pixmap.tobytes("png")
                truth = json.loads((CORPUS / "ground_truth.json").read_text(encoding="utf-8"))[language][0]
                reference = "\n".join(truth)
                started = time.perf_counter()
                text = recognize(base_url, image)
                elapsed = time.perf_counter() - started
                peak = max(peak, peak_working_set(process.pid))
                results["pages"][language] = {
                    "seconds": round(elapsed, 2),
                    "cer": round(cer(reference, text), 4),
                    "wer": round(wer(reference, text), 4),
                    "reference_chars": len(reference),
                    "output_chars": len(text),
                    "ok": bool(text.strip()),
                }
                document.close()
            results["peak_working_set_mb"] = round(peak / 1048576, 1)
            results["stable"] = process.poll() is None and all(
                row["ok"] for row in results["pages"].values()
            )
        finally:
            process.terminate()
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()
    return results


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--profile", choices=[*PROFILES, "both"], default="both")
    parser.add_argument("--runtime", type=Path, default=Path("data/runtime/llama-cpp/llama-server.exe"))
    parser.add_argument("--model-dir", type=Path, default=Path("data/models"))
    parser.add_argument("--port", type=int, default=18080)
    options = parser.parse_args()
    runtime = options.runtime if options.runtime.is_absolute() else ROOT / options.runtime
    model_dir = options.model_dir if options.model_dir.is_absolute() else ROOT / options.model_dir
    profiles = list(PROFILES) if options.profile == "both" else [options.profile]
    results = []
    for index, profile in enumerate(profiles):
        directory = model_dir / profile
        try:
            result = run_profile(profile, runtime, directory, options.port + index)
        except Exception as exc:
            result = {"profile": profile, "stable": False, "error": str(exc)}
        results.append(result)
        print(json.dumps(result, ensure_ascii=False, indent=2), flush=True)
    output = ROOT / "work" / "bench_nuqta_results.json"
    output.write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding="utf-8")
    return 0 if all(row.get("stable") for row in results) else 1


if __name__ == "__main__":
    raise SystemExit(main())
