@echo off
rem Launch the latest successfully built MOSS OCR Studio (native WPF app).
rem All paths are relative to this file. The verified staged build
rem (distribution\win-x64-next + build-manifest.json) is preferred; outdated or
rem incomplete stagings are refused loudly, never launched silently.
rem Selection/verification logic: LAUNCH_LATEST.ps1. Errors stay on screen.
setlocal
cd /d "%~dp0"
echo MOSS OCR Studio - launch latest verified build...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0LAUNCH_LATEST.ps1" %*
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" (
  echo Launch failed with exit code %RC%. See the error above.
  pause
)
exit /b %RC%
