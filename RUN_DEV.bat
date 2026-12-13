@echo off
rem Development launch: incrementally publish the WPF app from current source
rem (work\dev-launch) and open it. All paths are relative to this file.
rem Build/launch logic and Rust-worker staging: MOSS_OCR_Studio.py.
rem Errors stay on screen. For a verified release use RUN_SAFE_BUILD.bat.
setlocal
cd /d "%~dp0"
rem Unified Cargo environment (same in MOSS_OCR_Studio.py, SAFE_BUILD.ps1 and
rem BUILD_EXE.bat via SAFE_BUILD.ps1): project-local cache on D:. The default
rem %%USERPROFILE%%\.cargo lacks liteparse 2.23.3 and caused
rem "no matching package named liteparse" (cargo exit 101) offline.
set "CARGO_HOME=%~dp0.cache\cargo"
if not exist "%~dp0MOSS_OCR_Studio.py" (
  echo ERROR: MOSS_OCR_Studio.py not found next to RUN_DEV.bat ^(%~dp0^).
  pause
  exit /b 2
)
echo MOSS OCR Studio - incremental development build and launch...
py -3 --version >nul 2>nul
if not errorlevel 1 goto :havepy
python --version >nul 2>nul
if errorlevel 1 (
  echo ERROR: Python 3.10 or newer was not found ^(tried the py launcher and python^).
  echo Install Python 3.10+ or add it to PATH, then re-run RUN_DEV.bat.
  pause
  exit /b 2
)
python "%~dp0MOSS_OCR_Studio.py" %*
goto :done
:havepy
py -3 "%~dp0MOSS_OCR_Studio.py" %*
:done
set "RC=%ERRORLEVEL%"
echo.
if not "%RC%"=="0" (
  echo Development build/launch failed with exit code %RC%. See the error above.
  pause
)
exit /b %RC%
