<#
.SYNOPSIS
    Launch the latest successfully built MOSS OCR Studio (native WPF app).
.DESCRIPTION
    Project-relative launcher used by RUN.bat. Selection rules, in order:
      1. distribution\win-x64-next IF build-manifest.json exists AND the staged
         Moss.Native.exe / moss-ocr-studio.exe SHA-256 values match the manifest
         AND every manifest source hash still matches the current source tree.
         Any mismatch is a hard stop - a stale or incomplete staging is never
         launched silently.
      2. Otherwise, the last known working distribution recorded in
         data\safe-mode.json (lastKnownWorkingDistribution), launched only with
         a loud banner stating that it predates the current source.
      3. Otherwise, an error naming the builds to run. No other folder is scanned.
    Companion files (Rust worker, pdfium.dll, winocr.ps1) must be present.
    The launched executable's identity (path, size, timestamp, SHA-256) and its
    exit code are printed. Run locally by the user; changes no network settings.
#>
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot

function Fail([string]$Message, [int]$Code = 1) {
    Write-Host ""
    Write-Host "ERROR: $Message" -ForegroundColor Red
    exit $Code
}

if (-not $env:MOSS_DATA_DIR) { $env:MOSS_DATA_DIR = Join-Path $Root 'data' }
if (-not $env:LITEPARSE_MODEL_DIR) { $env:LITEPARSE_MODEL_DIR = Join-Path $env:MOSS_DATA_DIR 'models' }

$stage = Join-Path $Root 'distribution\win-x64-next'
$manifestPath = Join-Path $stage 'build-manifest.json'
$exe = $null
$kind = $null

if (Test-Path $manifestPath) {
    try { $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json }
    catch { Fail "build-manifest.json is unreadable ($manifestPath): $($_.Exception.Message). Rebuild with RUN_SAFE_BUILD.bat." 2 }
    foreach ($pair in @(@('mossNativeExe', 'Moss.Native.exe'), @('workerExe', 'moss-ocr-studio.exe'))) {
        $candidate = Join-Path $stage $pair[1]
        if (-not (Test-Path $candidate)) { Fail "Staged executable missing: $candidate. Rebuild with RUN_SAFE_BUILD.bat." 2 }
        $actual = (Get-FileHash $candidate -Algorithm SHA256).Hash
        if ($actual -ne $manifest.($pair[0]).sha256) {
            Fail "Staged $($pair[1]) SHA-256 does not match build-manifest.json (stale or incomplete staging). Refusing to launch; rebuild with RUN_SAFE_BUILD.bat." 2
        }
    }
    $drifted = @()
    foreach ($src in @($manifest.sources)) {
        $full = Join-Path $Root $src.path
        if (-not (Test-Path $full)) { $drifted += "$($src.path) (missing)" }
        elseif ((Get-FileHash $full -Algorithm SHA256).Hash -ne $src.sha256) { $drifted += $src.path }
    }
    if ($drifted.Count -gt 0) {
        Write-Host ""
        Write-Host "STALE BUILD: the staged build does not match current source:" -ForegroundColor Yellow
        $drifted | ForEach-Object { Write-Host "  $_" }
        Fail "Refusing to launch an outdated build silently. For the latest source run RUN_DEV.bat; for a verified release run RUN_SAFE_BUILD.bat." 2
    }
    $exe = Join-Path $stage 'Moss.Native.exe'
    $kind = "verified staged build (built $($manifest.builtAt), manifest-checked)"
}
else {
    $token = $null
    $safeModePath = Join-Path $Root 'data\safe-mode.json'
    if (Test-Path $safeModePath) {
        try {
            $raw = (Get-Content $safeModePath -Raw | ConvertFrom-Json).lastKnownWorkingDistribution
            if ($raw) { $token = ($raw -split '\s+')[0] }
        } catch { $token = $null }
    }
    $candidate = if ($token) { Join-Path $Root $token 'Moss.Native.exe' } else { $null }
    if ($candidate -and (Test-Path $candidate)) {
        Write-Host ""
        Write-Host "NOTE: no verified distribution\win-x64-next build exists yet." -ForegroundColor Yellow
        Write-Host "Launching the last known working distribution instead: $token" -ForegroundColor Yellow
        Write-Host "This build predates current source changes. For the latest source use RUN_DEV.bat." -ForegroundColor Yellow
        $exe = $candidate
        $kind = "last known working distribution ($token, per data\safe-mode.json)"
    }
    else {
        Fail "No verified build found (distribution\win-x64-next\build-manifest.json missing) and no last-known-good executable exists. Run RUN_SAFE_BUILD.bat (verified release) or RUN_DEV.bat (incremental dev build) first." 2
    }
}

$exeDir = Split-Path $exe -Parent
foreach ($companion in @('moss-ocr-studio.exe', 'pdfium.dll', 'winocr.ps1')) {
    if (-not (Test-Path (Join-Path $exeDir $companion))) {
        Fail "Required companion component missing next to the app: $(Join-Path $exeDir $companion). Rebuild before launching." 2
    }
}

$item = Get-Item $exe
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash
Write-Host ""
Write-Host "MOSS OCR Studio - $kind"
Write-Host "  Executable : $exe"
Write-Host "  Size       : $($item.Length) bytes"
Write-Host "  Built/file : $($item.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))"
Write-Host "  SHA-256    : $hash"
Write-Host "  Data dir   : $env:MOSS_DATA_DIR"
Write-Host "Launching... (close the app window to return)"

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $exe
$psi.WorkingDirectory = $exeDir
$psi.UseShellExecute = $false
$proc = New-Object System.Diagnostics.Process
$proc.StartInfo = $psi
try { [void]$proc.Start() }
catch { Fail "Could not start '$exe': $($_.Exception.Message)" 2 }
$proc.WaitForExit()
$proc.Refresh()
$code = $null
try { $code = $proc.ExitCode } catch { $code = $null }
if ($null -eq $code) {
    Write-Host "Application exited; exit code could not be read. Startup errors are logged in data\logs\app-errors.log." -ForegroundColor Yellow
    exit 1
}
if ($code -ne 0) {
    Write-Host "Application exited with code $code. Startup errors are logged in data\logs\app-errors.log." -ForegroundColor Red
    exit $code
}
exit 0
