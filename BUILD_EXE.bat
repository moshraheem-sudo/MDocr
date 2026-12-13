@echo off
rem Release build entry point (legacy name retained).
rem Delegates to SAFE_BUILD.ps1, the canonical offline safe build: it enforces
rem data\safe-mode.json (one operation at a time, RAM/disk gates, dotnet -m:1,
rem cargo -j 1 --offline --locked, cache-only NuGet), stages into
rem distribution\win-x64-next with build-manifest.json, and never overwrites
rem distribution\win-x64-repaired. The previous direct publish wrote straight
rem into win-x64-repaired with unbounded build parallelism, bypassing Safe
rem Mode and the manifest gate, so it was retired in favour of delegation.
rem Run locally with no Internet connection required. Errors stay on screen.
setlocal
cd /d "%~dp0"
if not exist "%~dp0SAFE_BUILD.ps1" (
  echo ERROR: SAFE_BUILD.ps1 not found next to BUILD_EXE.bat ^(%~dp0^).
  pause
  exit /b 2
)
echo MOSS OCR Studio - safe release build ^(SAFE_BUILD.ps1^)...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0SAFE_BUILD.ps1"
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" (
  echo Release build failed with exit code %RC%. See the error above and work\safe-logs.
  pause
  exit /b %RC%
)
echo Release staged in distribution\win-x64-next. Launch it with RUN.bat.
exit /b %RC%
