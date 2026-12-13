<#
.SYNOPSIS
    Offline safe build for MOSS OCR Studio (WPF + Rust worker), enforcing data/safe-mode.json.
.DESCRIPTION
    Run locally by the user; works with no Internet and no coding agent.
    Safeguards: one operation at a time (PID lock), free RAM >= 3.2 GB, commit headroom,
    D: free >= 10 GB, bounded step timeouts with process-tree cleanup, .NET -m:1,
    Cargo -j 1 --offline --locked, cache-only NuGet restore (sources cleared during the
    step; a missing package stops the build and is named). Never changes network settings.
    Stages distribution/win-x64-next; distribution/win-x64-repaired is never touched.
    Logs: work/safe-logs/build-<timestamp>.log. Checkpoints appended to CHECKPOINT.md.
#>
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$LogDir = Join-Path $Root 'work\safe-logs'
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$LogFile = Join-Path $LogDir "build-$Stamp.log"
$LockFile = Join-Path $Root 'work\.safe-op.lock'
$script:LogReady = $false
$script:LockOwned = $false

function Write-Log([string]$Text) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $Text
    Write-Host $line
    if ($script:LogReady) { [System.IO.File]::AppendAllText($LogFile, "$line`r`n", (New-Object System.Text.UTF8Encoding($false))) }
}
function Add-Checkpoint([string]$Text) {
    $entry = "`r`n## Safe build checkpoint $Stamp`r`n" + $Text + "`r`n"
    [System.IO.File]::AppendAllText((Join-Path $Root 'CHECKPOINT.md'), $entry, (New-Object System.Text.UTF8Encoding($false)))
}
function Stop-Safe([string]$Reason, [int]$Code = 1) {
    Write-Log "STOPPED: $Reason"
    Add-Checkpoint "- STOPPED before completion: $Reason"
    throw $Reason
}
function Enter-Lock {
    if (Test-Path $LockFile) {
        $oldPid = 0
        [int]::TryParse((Get-Content $LockFile -Raw).Trim(), [ref]$oldPid) | Out-Null
        if ($oldPid -gt 0 -and (Get-Process -Id $oldPid -ErrorAction SilentlyContinue)) {
            Stop-Safe "Another safe build/test is already running (PID $oldPid). One operation at a time."
        }
        Write-Log "Removing stale lock from PID $oldPid."
        Remove-Item $LockFile -Force
    }
    [System.IO.File]::WriteAllText($LockFile, [string]$PID, (New-Object System.Text.UTF8Encoding($false)))
    $script:LockOwned = $true
}
function Exit-Lock { if ($script:LockOwned -and (Test-Path $LockFile)) { Remove-Item $LockFile -Force -ErrorAction SilentlyContinue } }

function Test-Gates {
    $os = Get-CimInstance Win32_OperatingSystem
    $freeRamMB = [math]::Round($os.FreePhysicalMemory / 1024)
    $freeVirtMB = [math]::Round($os.FreeVirtualMemory / 1024)
    $totVirtMB = [math]::Round($os.TotalVirtualMemorySize / 1024)
    $diskFreeGB = [math]::Round((Get-PSDrive D).Free / 1GB, 1)
    Write-Log "Gates: free RAM ${freeRamMB} MB (min 3200) | free commit ${freeVirtMB}/${totVirtMB} MB | D: free ${diskFreeGB} GB (min 10)"
    if ($freeRamMB -lt 3200) { Stop-Safe "Free RAM ${freeRamMB} MB is below the 3.2 GB Safe Mode minimum." }
    if ($totVirtMB -gt 0 -and $freeVirtMB -lt 0.2 * $totVirtMB) { Stop-Safe "Committed-memory headroom too low (${freeVirtMB}/${totVirtMB} MB free)." }
    if ($diskFreeGB -lt 10) { Stop-Safe "D: free space ${diskFreeGB} GB is below the 10 GB minimum." }
    return @{ FreeRamMB = $freeRamMB; FreeVirtMB = $freeVirtMB; DiskFreeGB = $diskFreeGB }
}

function Test-Dependencies {
    foreach ($cmd in @('dotnet', 'cargo')) {
        if (-not (Get-Command $cmd -ErrorAction SilentlyContinue)) {
            Stop-Safe "Missing dependency: '$cmd' is not on PATH. Nothing was downloaded."
        }
    }
    # Unified Cargo environment: project-local cache on D: (the cache the last
    # successful build used - see src-tauri\target\release\deps\liteparse-*.d).
    # The default $env:USERPROFILE\.cargo lacks liteparse 2.23.3 and fails
    # offline with "no matching package named liteparse" (exit 101).
    # CARGO_TARGET_DIR is deliberately left unset: existing src-tauri\target
    # artifacts and incrementality are preserved.
    $cargoHome = Join-Path $Root '.cache\cargo'
    $env:CARGO_HOME = $cargoHome
    $cargoCache = Join-Path $cargoHome 'registry'
    if (-not (Test-Path $cargoCache)) { Stop-Safe "Missing dependency: project Cargo cache '$cargoCache'. On an approved safe connection run PREPARE_DEPENDENCIES.bat (cargo fetch --locked), then rebuild offline. Nothing was downloaded." }
    Write-Log "CARGO_HOME unified (all launchers): $cargoHome"
    $nugetCache = Join-Path $env:USERPROFILE '.nuget\packages'
    if (-not (Test-Path $nugetCache)) { Stop-Safe "Missing dependency: NuGet global packages cache '$nugetCache'." }
    $tessExe = Join-Path $Root 'data\tools\tesseract\tesseract.exe'
    Write-Log ("Dependencies present (cargo, dotnet, caches). Tesseract runtime present: {0}; OCRia model present: {1}; PaddleOCR model present: {2}" -f
        (Test-Path $tessExe),
        (Test-Path (Join-Path $Root 'data\models\ocria-nano\manifest.json')),
        (Test-Path (Join-Path $Root 'data\models\paddle-ppocrv5-ar\det.onnx')))
}

function Run-Step([string]$Name, [string]$Exe, [string[]]$StepArgs, [int]$TimeoutSec, [string]$WorkDir) {
    # Manual ProcessStartInfo + async stream reads: Start-Process returned a null
    # ExitCode in this host, which blanked every logged exit code. Here the code is
    # always an integer: real exit code, -99 timeout, -100 unknown.
    $outFile = Join-Path $LogDir "step-$Name-$Stamp.out.log"
    $errFile = Join-Path $LogDir "step-$Name-$Stamp.err.log"
    $quotedArgs = $StepArgs | ForEach-Object { if ($_ -match '\s' -and $_ -notmatch '^"') { '"' + $_ + '"' } else { $_ } }
    $argLine = $quotedArgs -join ' '
    Write-Log "STEP ${Name}: $Exe $argLine (timeout ${TimeoutSec}s, dir $WorkDir)"
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Exe
    $psi.Arguments = $argLine
    $psi.WorkingDirectory = $WorkDir
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    [void]$proc.Start()
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $finished = $proc.WaitForExit($TimeoutSec * 1000)
    if (-not $finished) {
        & "$env:SystemRoot\System32\taskkill.exe" /T /F /PID $proc.Id 2>$null | Out-Null
        Write-Log "STEP $Name TIMEOUT after ${TimeoutSec}s (command: $Exe $argLine); process tree killed."
        return @{ Code = -99; Name = $Name; TimedOut = $true }
    }
    $proc.Refresh()
    $code = $null
    try { $code = $proc.ExitCode } catch { $code = $null }
    if ($null -eq $code) { $code = -100 }
    $enc = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($outFile, $outTask.Result, $enc)
    [System.IO.File]::WriteAllText($errFile, $errTask.Result, $enc)
    foreach ($pair in @(@($outFile, 'out'), @($errFile, 'err'))) {
        if (Test-Path $pair[0]) { Get-Content $pair[0] | ForEach-Object { Write-Log "  [$Name/$($pair[1])] $_" } }
    }
    Write-Log "STEP $Name exit code $code (command: $Exe $argLine)"
    return @{ Code = [int]$code; Name = $Name; TimedOut = $false }
}

function Enable-OfflineNuGet([string]$ProjDir) {
    $cfg = Join-Path $ProjDir 'nuget.config'
    if (Test-Path $cfg) { Write-Log "Existing nuget.config found in $ProjDir; leaving it unchanged."; return $false }
    [System.IO.File]::WriteAllText($cfg, '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear /></packageSources></configuration>', (New-Object System.Text.UTF8Encoding($false)))
    Write-Log "Temporary cache-only nuget.config written (sources cleared; restore uses the local NuGet cache only)."
    return $true
}
function Disable-OfflineNuGet([string]$ProjDir, [bool]$Created) {
    if ($Created) { Remove-Item (Join-Path $ProjDir 'nuget.config') -Force -ErrorAction SilentlyContinue }
}

$exitCode = 1
try {
    New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
    $script:LogReady = $true
    New-Item -ItemType File -Force -Path $LogFile | Out-Null
    Write-Log "SAFE_BUILD start (root $Root). Offline only; network settings are never changed."
    Enter-Lock
    $gates = Test-Gates
    Test-Dependencies
    Add-Checkpoint ("- BEFORE: gates RAM {0} MB, free commit {1} MB, D: free {2} GB. Offline build starting; log work/safe-logs/build-{3}.log" -f $gates.FreeRamMB, $gates.FreeVirtMB, $gates.DiskFreeGB, $Stamp)

    $proj = Join-Path $Root 'native-wpf\Moss.Native\Moss.Native.csproj'
    $projDir = Split-Path $proj
    $createdCfg = Enable-OfflineNuGet $projDir
    try {
        $r = Run-Step 'dotnet-build' 'dotnet' @('build', $proj, '-c', 'Release', '-m:1', '--nologo') 1800 $Root
        if ($r.Code -ne 0) { Stop-Safe "WPF build failed with exit code $($r.Code). See log above/step files; a NU1101 line names any missing offline package." }

        $stage = Join-Path $Root 'distribution\win-x64-next'
        if (Test-Path $stage) {
            $old = Join-Path $Root "distribution\win-x64-next.prev-$Stamp"
            Move-Item $stage $old
            Write-Log "Previous win-x64-next preserved as $old"
        }
        $r = Run-Step 'dotnet-publish' 'dotnet' @('publish', $proj, '-c', 'Release', '-m:1', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-o', $stage, '--nologo') 1800 $Root
        if ($r.Code -ne 0) { Stop-Safe "WPF publish failed with exit code $($r.Code). See log above/step files." }
    }
    finally { Disable-OfflineNuGet $projDir $createdCfg }

    $cargoDir = Join-Path $Root 'src-tauri'
    $env:CARGO_HOME = Join-Path $Root '.cache\cargo'
    $workerSrc = Join-Path $cargoDir 'target\release\moss-ocr-studio.exe'
    $rustInputs = @(Get-ChildItem -LiteralPath (Join-Path $cargoDir 'src') -Recurse -File)
    $rustInputs += @(Get-ChildItem -LiteralPath $cargoDir -File | Where-Object Name -In 'Cargo.toml','Cargo.lock','build.rs','tauri.conf.json')
    $rustStamp = Join-Path $LogDir 'last-worker-inputs.txt'
    $rustKey = ($rustInputs | Sort-Object FullName | Get-FileHash | ForEach-Object Hash) -join ','
    if (!(Test-Path $workerSrc) -or !(Test-Path $rustStamp) -or
        (Get-Content -LiteralPath $rustStamp -Raw).Trim() -ne ($rustKey + ':' + (Get-FileHash $workerSrc).Hash)) {
    $r = Run-Step 'cargo-metadata' 'cargo' @('metadata', '--offline', '--locked', '--format-version', '1') 300 $cargoDir
    if ($r.Code -ne 0) { Stop-Safe "Offline cargo metadata failed with exit code $($r.Code); a locked package is missing from '$env:CARGO_HOME'. See the cargo-metadata step log for the exact package. On an approved safe connection run PREPARE_DEPENDENCIES.bat, then rebuild. Nothing was downloaded." }
    $r = Run-Step 'cargo-build' 'cargo' @('build', '--release', '-j', '1', '--offline', '--locked') 3600 $cargoDir
    if ($r.Code -ne 0) { Stop-Safe "Cargo build failed with exit code $($r.Code). Offline resolution failed or a source error occurred; see step log for the exact missing crate/file. If a package is named missing, run PREPARE_DEPENDENCIES.bat on an approved safe connection first." }

    Set-Content -LiteralPath $rustStamp -Value ($rustKey + ':' + (Get-FileHash $workerSrc).Hash)
    } else { Write-Log 'Verified unchanged Rust inputs and worker. Reusing worker.' }
    if (-not (Test-Path $workerSrc)) { Stop-Safe "Missing build output: worker executable '$workerSrc' was not produced." }
    Copy-Item $workerSrc $stage -Force
    Copy-Item (Join-Path $Root 'native-wpf\Moss.Native\Assets\pdfium.dll') $stage -Force
    Copy-Item (Join-Path $Root 'native-wpf\Moss.Native\Assets\winocr.ps1') $stage -Force
    Copy-Item (Join-Path $Root 'work\easyocr_worker.py') $stage -Force

    $ort = Join-Path $Root 'data\models\ocria-nano\runtime\onnxruntime.dll'
    if (!(Test-Path $ort)) { $ort = Join-Path $Root 'data\runtime\onnxruntime.dll' }
    if ((Get-FileHash $ort).Hash -ne 'CB2FA518B18356617F6F9F460C012501DA2819EC7E5C1D80BD8F5DE20492DB0C') {
        Stop-Safe 'Core ONNX Runtime 1.31.1 missing or changed.'
    }
    Copy-Item -LiteralPath $ort -Destination $stage
    $hashApp = (Get-FileHash (Join-Path $stage 'Moss.Native.exe') -Algorithm SHA256).Hash
    $hashWorker = (Get-FileHash (Join-Path $stage 'moss-ocr-studio.exe') -Algorithm SHA256).Hash
    # Build manifest: SAFE_TEST refuses to run unless staged hashes AND every
    # source hash below still match, so tests always cover this exact build.
    $sourceFiles = @(
        'native-wpf\Moss.Native\App.xaml', 'native-wpf\Moss.Native\App.xaml.cs',
        'native-wpf\Moss.Native\MainWindow.xaml', 'native-wpf\Moss.Native\MainWindow.xaml.cs',
        'native-wpf\Moss.Native\TextTools.cs', 'native-wpf\Moss.Native\WindowsOcr.cs',
        'native-wpf\Moss.Native\ModelManagerWindow.cs', 'native-wpf\Moss.Native\RuntimeManagerWindow.cs',
        'native-wpf\Moss.Native\ModelSetup.cs', 'native-wpf\Moss.Native\ModelRegistry.cs',
        'native-wpf\Moss.Native\NuqtaWorker.cs',
        'work\easyocr_worker.py', 'native-wpf\Moss.Native\Moss.Native.csproj',
        'native-wpf\Moss.Native\AssemblyInfo.cs', 'native-wpf\Moss.Native\Assets\MDocr.ico',
        'native-wpf\Moss.Native\Themes\Dark.xaml', 'native-wpf\Moss.Native\Themes\Light.xaml',
        'src-tauri\src\main.rs', 'src-tauri\src\paddle.rs'
    )
    $sources = foreach ($rel in $sourceFiles) {
        $full = Join-Path $Root $rel
        if (Test-Path $full) { [ordered]@{ path = $rel; sha256 = (Get-FileHash $full -Algorithm SHA256).Hash } }
        else { [ordered]@{ path = $rel; sha256 = 'MISSING' } }
    }
    $manifest = [ordered]@{
        builtAt = (Get-Date).ToString('o')
        mossNativeExe = [ordered]@{ file = 'Moss.Native.exe'; sha256 = $hashApp; bytes = (Get-Item (Join-Path $stage 'Moss.Native.exe')).Length }
        workerExe = [ordered]@{ file = 'moss-ocr-studio.exe'; sha256 = $hashWorker; bytes = (Get-Item (Join-Path $stage 'moss-ocr-studio.exe')).Length }
        sources = @($sources)
    }
    [System.IO.File]::WriteAllText((Join-Path $stage 'build-manifest.json'), ($manifest | ConvertTo-Json -Depth 5), (New-Object System.Text.UTF8Encoding($false)))
    Write-Log "Build manifest written: distribution/win-x64-next/build-manifest.json (staged + $(@($sources).Count) source hashes)."
    $when = (Get-Item (Join-Path $stage 'Moss.Native.exe')).LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss')
    Write-Log "STAGED: $stage"
    Write-Log "Moss.Native.exe  SHA256 $hashApp  built $when"
    Write-Log "moss-ocr-studio.exe SHA256 $hashWorker"
    Add-Checkpoint ("- AFTER: WPF build+publish OK (-m:1), Cargo OK (-j 1 --offline --locked). Staged distribution/win-x64-next. Moss.Native.exe SHA256 {0} ({1}); worker SHA256 {2}. win-x64-repaired untouched. Next: RUN_SAFE_TEST.bat" -f $hashApp, $when, $hashWorker)
    # Always create a fresh directory. Copy only named application files.
    $edition = Join-Path $Root "distribution\MOSS OCR Studio - No Models Edition-$Stamp"
    New-Item -ItemType Directory -Path $edition | Out-Null
    foreach ($leaf in 'Moss.Native.exe','moss-ocr-studio.exe','pdfium.dll','winocr.ps1','easyocr_worker.py','onnxruntime.dll') {
        Copy-Item -LiteralPath (Join-Path $stage $leaf) -Destination $edition
    }
    Copy-Item -LiteralPath (Join-Path $Root 'LICENSES.md') -Destination $edition
    New-Item -ItemType File -Path (Join-Path $edition 'no-models.flag') | Out-Null
    $editionBytes = (Get-ChildItem -LiteralPath $edition -File | Measure-Object Length -Sum).Sum
    Add-Checkpoint "- No Models Edition staged at $edition ($editionBytes bytes). License audit and clean-machine validation pending."
    Write-Log "SAFE_BUILD SUCCESS. Next: run RUN_SAFE_TEST.bat (default L1)."
    $exitCode = 0
}
catch {
    Write-Log "SAFE_BUILD FAILED: $($_.Exception.Message)"
    $exitCode = 1
}
finally {
    Exit-Lock
}
exit $exitCode
