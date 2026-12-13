# MDocr v1.0 — Build Guide

## Prerequisites (Windows x64)
- .NET 8 SDK (`net8.0-windows`)
- Rust toolchain (`cargo` + `rustc`)
- Inno Setup 6 (`ISCC.exe`) for building `MDocr-v1.0-Setup.exe`

## Incremental Development Build & Launch
```bat
RUN_DEV.bat
```
Runs Safe Mode RAM/disk checks (`SAFE_BUILD.ps1`), builds `Moss.Native` and `moss-ocr-studio.exe` if stale, and launches the app.

## Release Publish & Installer
```powershell
dotnet publish "native-wpf\Moss.Native\Moss.Native.csproj" -c Release -r win-x64 --self-contained false -o "distribution\win-x64-current"
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" "installer\MOSS_OCR_Studio.iss"
```
Output: `dist/MDocr-v1.0-Setup.exe` (model-free and optional-runtime-free).
