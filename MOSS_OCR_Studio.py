"""Development launcher for the native MOSS OCR Studio WPF application.

WPF and XAML remain the UI source. Run this file with Python 3.10+ on Windows;
the final application itself is published as a self-contained .NET executable.

Development workflow (used by RUN_DEV.bat):
  * Incremental `dotnet build` of the current source - no full release
    publishing after minor updates, and the Rust worker is incrementally
    rebuilt whenever any src-tauri source is newer than the worker binary.
    A stale worker is never launched silently: if cargo cannot rebuild it
    (offline, locked, cargoJobs from Safe Mode), the launch stops here.
  * Unified Cargo environment: CARGO_HOME is the project-local cache
    (<root>/.cache/cargo on D:, the cache the last successful build used -
    see target/release/deps/liteparse-*.d), never the default %USERPROFILE%/.cargo
    which lacks liteparse 2.23.3. CARGO_TARGET_DIR is left unset so the
    existing src-tauri/target artifacts and incrementality are preserved.
    Before compiling, offline `cargo metadata --locked` validates that every
    locked package resolves from that cache; missing packages are named and
    the launch stops (see PREPARE_DEPENDENCIES.bat for the approved online fix).
  * Safe Mode limits from data/safe-mode.json are enforced before building:
    free-RAM floor (max(2 GB, 20% of installed)), minimum free disk, and the
    configured MSBuild parallelism (dotnetBuildParallelism).
  * Offline dependency resolution: a temporary cache-only nuget.config
    (sources cleared, mirroring SAFE_BUILD.ps1) is written for the build and
    removed afterwards; a missing package stops the build and is named by
    dotnet instead of being downloaded.
"""
from __future__ import annotations

import ctypes
import json
import os
import subprocess
import sys
import shutil
import time
from pathlib import Path

OFFLINE_NUGET_CONFIG = ('<?xml version="1.0" encoding="utf-8"?>'
                        '<configuration><packageSources><clear /></packageSources></configuration>')


def project_root() -> Path:
    here = Path(__file__).resolve().parent
    if (here / "native-wpf" / "Moss.Native" / "Moss.Native.csproj").is_file():
        return here
    raise FileNotFoundError(f"Could not locate native-wpf\\Moss.Native\\Moss.Native.csproj from {here}")


def read_safe_mode(root: Path) -> dict:
    """Safe Mode settings with conservative defaults if the file is unreadable."""
    defaults = {"dotnetBuildParallelism": 1, "cargoJobs": 1, "minFreeDiskGB": 10}
    path = root / "data" / "safe-mode.json"
    try:
        data = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError) as exc:
        print(f"WARNING: could not read Safe Mode settings {path} ({exc}); "
              "using conservative defaults (-m:1, 10 GB free disk).", file=sys.stderr)
        return defaults
    merged = dict(defaults)
    for key in defaults:
        if isinstance(data.get(key), (int, float)) and data[key] > 0:
            merged[key] = data[key]
    merged["_minFreeRamSpec"] = data.get("minFreeRam")
    return merged


def free_memory() -> tuple[int, int] | None:
    """(available, total) physical memory in MB on Windows, or None if unknown."""

    class MemoryStatus(ctypes.Structure):
        _fields_ = [("dwLength", ctypes.c_ulong), ("dwMemoryLoad", ctypes.c_ulong),
                    ("ullTotalPhys", ctypes.c_ulonglong), ("ullAvailPhys", ctypes.c_ulonglong),
                    ("ullTotalPageFile", ctypes.c_ulonglong), ("ullAvailPageFile", ctypes.c_ulonglong),
                    ("ullTotalVirtual", ctypes.c_ulonglong), ("ullAvailVirtual", ctypes.c_ulonglong),
                    ("ullAvailExtendedVirtual", ctypes.c_ulonglong)]

    try:
        status = MemoryStatus()
        status.dwLength = ctypes.sizeof(status)
        if not ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
            return None
        return status.ullAvailPhys // (1024 * 1024), status.ullTotalPhys // (1024 * 1024)
    except (AttributeError, OSError):
        return None


def check_gates(root: Path, safe: dict) -> bool:
    """Enforce the data/safe-mode.json floors before any build work starts."""
    memory = free_memory()
    if memory is None:
        print("WARNING: free-RAM gate could not be measured on this system; continuing.", file=sys.stderr)
    else:
        available_mb, total_mb = memory
        spec = safe.get("_minFreeRamSpec")
        if isinstance(spec, (int, float)) and spec > 0:
            floor_mb = int(spec)
        else:  # "max(2GB, 20% of installed)" as recorded in safe-mode.json
            floor_mb = max(2048, int(total_mb * 0.20))
        print(f"Safe Mode gates: free RAM {available_mb} MB (min {floor_mb} MB)")
        if available_mb < floor_mb:
            print(f"ERROR: free RAM {available_mb} MB is below the Safe Mode minimum {floor_mb} MB. "
                  "Close other applications and retry.", file=sys.stderr)
            return False
    min_disk_gb = float(safe.get("minFreeDiskGB", 10))
    try:
        free_gb = shutil.disk_usage(root.anchor or str(root)).free / (1024 ** 3)
    except OSError as exc:
        print(f"WARNING: free-disk gate could not be measured ({exc}); continuing.", file=sys.stderr)
        return True
    print(f"Safe Mode gates: free disk {free_gb:.1f} GB (min {min_disk_gb:.0f} GB)")
    if free_gb < min_disk_gb:
        print(f"ERROR: free disk {free_gb:.1f} GB is below the Safe Mode minimum {min_disk_gb:.0f} GB.",
              file=sys.stderr)
        return False
    return True


def locate_built_exe(project: Path) -> Path | None:
    """The freshly built app under bin\\ (dotnet evaluates Platform/RID layouts)."""
    candidates = list((project.parent / "bin").rglob("Moss.Native.exe"))
    if not candidates:
        return None
    return max(candidates, key=lambda p: p.stat().st_mtime)


def worker_exe(root: Path) -> Path:
    return root / "src-tauri" / "target" / "release" / "moss-ocr-studio.exe"


def worker_sources(root: Path) -> list[Path]:
    cargo_dir = root / "src-tauri"
    sources = list((cargo_dir / "src").glob("*.rs"))
    for name in ("Cargo.toml", "Cargo.lock", "build.rs"):
        candidate = cargo_dir / name
        if candidate.is_file():
            sources.append(candidate)
    return sources


def worker_freshness(root: Path) -> tuple[Path, str]:
    """(exe, state): 'up to date', 'missing', or 'stale (...)' by mtime."""
    exe = worker_exe(root)
    if not exe.is_file():
        return exe, "missing"
    stamp = exe.stat().st_mtime
    newer = [p for p in worker_sources(root) if p.stat().st_mtime > stamp]
    if newer:
        newest = max(newer, key=lambda p: p.stat().st_mtime)
        fmt = lambda t: time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(t))
        return exe, (f"stale (newest source {newest.name} {fmt(newest.stat().st_mtime)} "
                     f"> worker {fmt(stamp)})")
    return exe, "up to date"


def cargo_home(root: Path) -> Path:
    """The one unified Cargo home for every launcher: project-local on D:."""
    configured = os.environ.get("CARGO_HOME")
    return Path(configured) if configured else root / ".cache" / "cargo"


def cargo_env(root: Path) -> dict:
    env = os.environ.copy()
    env["CARGO_HOME"] = str(cargo_home(root))
    env["CARGO_NET_OFFLINE"] = "true"
    env.pop("CARGO_TARGET_DIR", None)  # default src-tauri/target: keep artifacts
    return env


def cargo_metadata_check(root: Path, env: dict) -> bool:
    """Offline resolution check (no compilation, no network) before building."""
    cargo = os.environ.get("CARGO_EXE", "cargo")
    command = [cargo, "metadata", "--offline", "--locked", "--format-version", "1"]
    print(f"Cargo offline validation (CARGO_HOME={env['CARGO_HOME']}): {' '.join(command)}", flush=True)
    try:
        result = subprocess.run(command, cwd=root / "src-tauri", env=env,
                                stdout=subprocess.DEVNULL, stderr=subprocess.PIPE,
                                text=True, timeout=300, check=False)
    except FileNotFoundError:
        print(f"ERROR: cargo was not found ({cargo}); cannot validate offline dependencies "
              "and a stale/missing worker will not be launched.", file=sys.stderr)
        return False
    except subprocess.TimeoutExpired:
        print("ERROR: offline cargo metadata timed out after 300s; dependency "
              "availability was not validated and the launch stops here.", file=sys.stderr)
        return False
    if result.returncode:
        print("ERROR: offline dependency resolution failed; missing locked packages:", file=sys.stderr)
        named = [ln.strip() for ln in (result.stderr or "").splitlines()
                 if "no matching package" in ln or "failed to" in ln.lower() or "error" in ln.lower()]
        for line in (named or [(result.stderr or "(no cargo stderr)").strip()]):
            print(f"  {line}", file=sys.stderr)
        print("Nothing was downloaded. On an approved safe connection run "
              "PREPARE_DEPENDENCIES.bat (cargo fetch --locked into the project "
              "cache), then retry RUN_DEV.bat.", file=sys.stderr)
        return False
    print("Cargo offline validation OK: every locked package resolves from the project cache.")
    return True


def ensure_worker_fresh(root: Path, safe: dict) -> bool:
    """Incrementally rebuild the Rust worker when its sources changed.

    Uses cargo's own incrementality (only changed crates recompile), the
    Safe Mode cargoJobs limit, and --offline --locked. Returns False - and
    the caller must not launch - when the worker cannot be made current;
    a stale worker is never reused silently.
    """
    exe, state = worker_freshness(root)
    print(f"Rust worker {exe}: {state}")
    if state == "up to date":
        return True
    env = cargo_env(root)
    if not cargo_metadata_check(root, env):
        return False
    jobs = max(1, int(safe.get("cargoJobs", 1)))
    cargo = os.environ.get("CARGO_EXE", "cargo")
    command = [cargo, "build", "--release", "--offline", "--locked", "-j", str(jobs)]
    print(f"Incremental Rust worker rebuild (-j {jobs}, offline, locked): {' '.join(command)}", flush=True)
    try:
        build = subprocess.run(command, cwd=root / "src-tauri", env=env, check=False)
    except FileNotFoundError:
        print(f"ERROR: cargo was not found ({cargo}); the Rust worker cannot be rebuilt "
              "and a stale/missing worker will not be launched. Install Rust "
              "or set CARGO_EXE, then retry.", file=sys.stderr)
        return False
    if build.returncode:
        print(f"ERROR: Rust worker rebuild failed (cargo exit {build.returncode}). "
              "Fix the compile error above; the stale worker was NOT launched.", file=sys.stderr)
        return False
    _, state = worker_freshness(root)
    print(f"Rust worker after rebuild: {state}")
    return state == "up to date"


def main() -> int:
    root = project_root()
    project = root / "native-wpf" / "Moss.Native" / "Moss.Native.csproj"
    dotnet = os.environ.get("DOTNET_EXE", "dotnet")
    safe = read_safe_mode(root)
    if not check_gates(root, safe):
        return 2
    if not ensure_worker_fresh(root, safe):
        return 2
    parallelism = max(1, int(safe.get("dotnetBuildParallelism", 1)))
    # Incremental build (not publish): minor source edits rebuild only what
    # changed. Restore is not skipped, so csproj changes still resolve - from
    # the local cache only, via the temporary cache-only nuget.config below.
    command = [dotnet, "build", str(project), "--configuration", "Release",
               "--property:Platform=x64", f"-m:{parallelism}", "--nologo"]
    env = os.environ.copy()
    settings_file = root / "data" / "settings.json"
    configured = env.get("MOSS_DATA_DIR")
    if not configured and settings_file.is_file():
        try:
            configured = json.loads(settings_file.read_text(encoding="utf-8")).get("model_storage_path")
        except (OSError, ValueError) as exc:
            print(f"Ignoring unreadable storage settings {settings_file}: {exc}", file=sys.stderr)
    if not configured:
        configured = str(root / "data")
    env["MOSS_DATA_DIR"] = configured
    env["LITEPARSE_MODEL_DIR"] = str(Path(configured) / "models")
    nuget_cfg = project.parent / "nuget.config"
    created_cfg = False
    try:
        print(f"Incremental development build (-m:{parallelism}, offline cache-only restore): {project}", flush=True)
        if not nuget_cfg.exists():
            nuget_cfg.write_text(OFFLINE_NUGET_CONFIG, encoding="utf-8")
            created_cfg = True
        try:
            build = subprocess.run(command, cwd=root, env=env, check=False)
        finally:
            if created_cfg:
                nuget_cfg.unlink(missing_ok=True)
        if build.returncode:
            print(f"Development build failed (dotnet exit {build.returncode}). See the error above; "
                  "a NU1101 line names any package missing from the offline cache.", file=sys.stderr)
            return build.returncode
        app_exe = locate_built_exe(project)
        if app_exe is None:
            print(f"Development build reported success but no Moss.Native.exe was found under "
                  f"{project.parent / 'bin'}.", file=sys.stderr)
            return 2
        output = app_exe.parent
        worker = root / "src-tauri" / "target" / "release" / "moss-ocr-studio.exe"
        pdfium = root / "native-wpf" / "Moss.Native" / "Assets" / "pdfium.dll"
        winocr = root / "native-wpf" / "Moss.Native" / "Assets" / "winocr.ps1"
        easy_worker = root / "work" / "easyocr_worker.py"  # staged beside the app for the lazy EasyOCR CPU worker
        components = (
            (worker, "The Rust worker rebuild reported success but produced no binary at "
                     "src-tauri\\target\\release\\moss-ocr-studio.exe."),
            (pdfium, "Restore the existing PDFium runtime under native-wpf\\Moss.Native\\Assets."),
            (winocr, "Restore the Windows OCR helper under native-wpf\\Moss.Native\\Assets."),
            (easy_worker, "Restore the EasyOCR CPU worker script at work\\easyocr_worker.py."),
        )
        for component, hint in components:
            if not component.is_file():
                print(f"Required native component is missing: {component}\n{hint}", file=sys.stderr)
                return 2
            destination = output / component.name
            try:
                if component.resolve() != destination.resolve():
                    shutil.copy2(component, destination)
            except OSError as exc:
                print(f"Could not stage {component.name} into {output}: {exc}\n"
                      "Close any running MOSS OCR Studio dev instance and retry.", file=sys.stderr)
                return 2
        print(f"Launching development build: {app_exe}", flush=True)
        return subprocess.run([str(app_exe)], cwd=output, env=env, check=False).returncode
    except FileNotFoundError as exc:
        print(f"Unable to start development build: {exc}\nInstall the .NET 8 SDK or set DOTNET_EXE.", file=sys.stderr)
        return 2
    except OSError as exc:
        print(f"Unable to start development build: {exc}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    try:
        raise SystemExit(main())
    except Exception as exc:
        print(f"MOSS OCR Studio launcher error: {exc}", file=sys.stderr)
        raise SystemExit(1)
