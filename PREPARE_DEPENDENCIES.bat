@echo off
rem OPTIONAL ONLINE STEP - explicit approval required, never called by any
rem offline/safe build. Fetches the Cargo.lock-pinned dependencies into the
rem project-local cache (<root>\.cache\cargo on D:) so that offline builds
rem (RUN_DEV.bat, SAFE_BUILD.ps1) can resolve them without network.
rem Run this ONLY on an approved safe connection. It does not modify
rem Cargo.lock, src-tauri\target, models, or any existing cache contents
rem beyond adding the locked crates that are missing.
setlocal
set "CARGO_HOME=%~dp0.cache\cargo"
where cargo >nul 2>nul
if errorlevel 1 (
  echo ERROR: cargo is not on PATH. Install Rust or fix PATH, then retry.
  pause
  exit /b 2
)
echo.
echo This will DOWNLOAD Cargo dependencies (the exact versions pinned in
echo src-tauri\Cargo.lock, including liteparse 2.23.3) from crates.io into:
echo   %CARGO_HOME%
echo Nothing else is changed. Continue only on an approved safe connection.
set /p APPROVE=Type YES to approve the download:
if /i not "%APPROVE%"=="YES" (
  echo Aborted. Nothing was downloaded.
  pause
  exit /b 2
)
cd /d "%~dp0src-tauri"
echo Fetching locked dependencies (cargo fetch --locked)...
cargo fetch --locked
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" (
  echo.
  echo cargo fetch failed with exit code %RC%. See the error above.
  pause
  exit /b %RC%
)
echo Validating offline resolution...
cargo metadata --offline --locked --format-version 1 >nul
set "RC=%ERRORLEVEL%"
if not "%RC%"=="0" (
  echo.
  echo Offline validation still fails (exit %RC%). See cargo output above.
  pause
  exit /b %RC%
)
echo.
echo OK: all locked Cargo dependencies resolve offline from %CARGO_HOME%.
echo You can now run RUN_DEV.bat or RUN_SAFE_BUILD.bat offline.
pause
exit /b 0
