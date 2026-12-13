@echo off
rem Offline safe verification - run locally by the user (no agent, no Internet needed).
rem Usage: RUN_SAFE_TEST.bat [L1|L2|L3|L4|L5]   (default L1)
rem Enforces data/safe-mode.json gates; see SAFE_TEST.ps1 header.
cd /d "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0SAFE_TEST.ps1" %*
set EXITCODE=%ERRORLEVEL%
echo.
echo SAFE_TEST exit code: %EXITCODE%
pause
exit /b %EXITCODE%
