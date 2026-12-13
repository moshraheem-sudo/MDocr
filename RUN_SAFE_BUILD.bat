@echo off
rem Offline safe build - run locally by the user (no agent, no Internet needed).
rem Enforces data/safe-mode.json gates; see SAFE_BUILD.ps1 header.
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0SAFE_BUILD.ps1" %*
set EXITCODE=%ERRORLEVEL%
echo.
echo SAFE_BUILD exit code: %EXITCODE%
pause
exit /b %EXITCODE%
