<#
.SYNOPSIS
    Offline safe verification for MOSS OCR Studio at an approved ladder level (L1-L5).
.DESCRIPTION
    Run locally by the user; works with no Internet and no coding agent.
    Enforces data/safe-mode.json: one operation at a time (shared PID lock with the
    build script), free RAM >= 3.2 GB, commit headroom, D: free >= 10 GB, CPU-only with
    MOSS_ORT_THREADS=2, engines exercised strictly one at a time in sequence, bounded
    timeouts with process-tree cleanup. No engine is ever substituted: a missing engine
    fails its step and is named. Levels above the corpus size stop as INCOMPLETE-CORPUS
    (exit 2) instead of fabricating pages. Network settings are never changed.
    Existing harnesses are reused: work/bench_engines.py (OCRia, PaddleOCR, Windows OCR,
    native text; CER/WER/time/peak RAM), work/test_tess.py (Tesseract Fast/Best),
    work/test_paddle.py (PaddleOCR on a scanned PDF page).
    UI verification is an automated launch smoke test plus a printed manual checklist.
#>
param(
    [Parameter(Position = 0)]
    [ValidateSet('L1', 'L2', 'L3', 'L4', 'L5')]
    [string]$Level = 'L1'
)
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$LogDir = Join-Path $Root 'work\safe-logs'
$Stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$LogFile = Join-Path $LogDir "test-$Level-$Stamp.log"
$LockFile = Join-Path $Root 'work\.safe-op.lock'
$script:LogReady = $false
$script:LockOwned = $false

function Write-Log([string]$Text) {
    $line = "[{0}] {1}" -f (Get-Date -Format 'HH:mm:ss'), $Text
    Write-Host $line
    if ($script:LogReady) { [System.IO.File]::AppendAllText($LogFile, "$line`r`n", (New-Object System.Text.UTF8Encoding($false))) }
}
function Add-Checkpoint([string]$Text) {
    $entry = "`r`n## Safe test checkpoint $Stamp ($Level)`r`n" + $Text + "`r`n"
    [System.IO.File]::AppendAllText((Join-Path $Root 'CHECKPOINT.md'), $entry, (New-Object System.Text.UTF8Encoding($false)))
}
function Stop-Safe([string]$Reason, [int]$Code = 1) {
    Write-Log "STOPPED: $Reason"
    Add-Checkpoint "- STOPPED: $Reason"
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

function Run-Step([string]$Name, [string]$Exe, [string[]]$StepArgs, [int]$TimeoutSec, [string]$WorkDir) {
    # Manual ProcessStartInfo + async stream reads: Start-Process returned a null
    # ExitCode in this host, which blanked every logged exit code. Here the code is
    # always an integer: real exit code, -99 timeout, -100 unknown.
    $outFile = Join-Path $LogDir "step-$Name-$Stamp.out.log"
    $errFile = Join-Path $LogDir "step-$Name-$Stamp.err.log"
    $quotedArgs = $StepArgs | ForEach-Object { if ($_ -match '\s' -and $_ -notmatch '^"') { '"' + $_ + '"' } else { $_ } }
    $argLine = $quotedArgs -join ' '
    Write-Log "STEP ${Name}: $Exe $argLine (timeout ${TimeoutSec}s)"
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

function Test-BuildManifest {
    # Mandatory gate: tests may only run against the distribution staged by a
    # successful SAFE_BUILD whose manifest still matches the staged binaries
    # AND the current source tree. Stale/incomplete/source-drifted = stop.
    $stage = Join-Path $Root 'distribution\win-x64-next'
    $manifestPath = Join-Path $stage 'build-manifest.json'
    if (-not (Test-Path $manifestPath)) {
        Stop-Safe "No successful build manifest at '$manifestPath'. Run RUN_SAFE_BUILD.bat to completion first; refusing to test any other distribution (including win-x64-repaired)."
    }
    $manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
    foreach ($pair in @(@('mossNativeExe', 'Moss.Native.exe'), @('workerExe', 'moss-ocr-studio.exe'))) {
        $exePath = Join-Path $stage $pair[1]
        if (-not (Test-Path $exePath)) { Stop-Safe "Staged executable missing: $exePath" }
        $expected = $manifest.($pair[0]).sha256
        $actual = (Get-FileHash $exePath -Algorithm SHA256).Hash
        if ($actual -ne $expected) { Stop-Safe "Staged $($pair[1]) SHA-256 mismatch (manifest $expected, actual $actual); distribution is stale or incomplete. Rebuild." }
    }
    $checked = 0
    foreach ($src in @($manifest.sources)) {
        $full = Join-Path $Root $src.path
        if (-not (Test-Path $full)) { Stop-Safe "Manifest source file missing: $($src.path)" }
        if ($src.sha256 -eq 'MISSING') { Stop-Safe "Manifest recorded $($src.path) as MISSING at build time; rebuild." }
        $actual = (Get-FileHash $full -Algorithm SHA256).Hash
        if ($actual -ne $src.sha256) { Stop-Safe "Source differs from the verified build manifest: $($src.path). Rebuild with RUN_SAFE_BUILD.bat before testing." }
        $checked += 1
    }
    Write-Log "Build manifest verified: staged app+worker hashes and $checked source hashes match (built $($manifest.builtAt))."
}

function Get-CorpusPages {
    $py = (Get-Command python -ErrorAction SilentlyContinue).Source
    $scan = Join-Path $Root 'work\corpus\ar-ladder-scan.pdf'
    if (-not (Test-Path $scan)) { $scan = Join-Path $Root 'work\corpus\ar-scan.pdf' }
    $out = & $py -c "import pymupdf,sys; print(pymupdf.open(sys.argv[1]).page_count)" $scan 2>$null
    $n = 0
    if ([int]::TryParse(($out | Select-Object -Last 1).Trim(), [ref]$n)) { return $n }
    return 0
}

function Test-UiSmoke {
    $stage = Join-Path $Root 'distribution\win-x64-next'
    $appExe = Join-Path $stage 'Moss.Native.exe'
    if (-not (Test-Path $appExe)) { Stop-Safe "UI smoke: built app not found at '$appExe'. Run RUN_SAFE_BUILD.bat first." }
    Write-Log "UI SMOKE: launching $appExe"
    $proc = Start-Process -FilePath $appExe -WorkingDirectory $stage -PassThru
    Start-Sleep -Seconds 12
    $proc.Refresh()
    if ($proc.HasExited) {
        $logTail = ''
        $errLog = Join-Path $Root 'data\logs\app-errors.log'
        if (Test-Path $errLog) { $logTail = (Get-Content $errLog -Tail 15) -join "`r`n" }
        Stop-Safe "UI smoke FAILED: app exited during startup (exit $($proc.ExitCode)). app-errors.log tail:`r`n$logTail"
    }
    $title = $proc.MainWindowTitle
    $responding = $proc.Responding
    $memMB = [math]::Round($proc.WorkingSet64 / 1MB, 1)
    $errLog = Join-Path $Root 'data\logs\app-errors.log'
    $startupLogged = $false
    if (Test-Path $errLog) {
        $today = Get-Date -Format 'yyyy-MM-dd'
        $startupLogged = [bool](Select-String -Path $errLog -Pattern "^\[$today\].*Startup" -Quiet)
    }
    Write-Log "UI SMOKE: alive, title='$title', responding=$responding, working set ${memMB} MB, startup line in app-errors.log: $startupLogged"
    $closed = $proc.CloseMainWindow()
    if (-not $proc.WaitForExit(8000)) {
        Stop-Process -Id $proc.Id -Force
        Write-Log "UI SMOKE: app did not close on request; stopped process $($proc.Id)."
    } else {
        Write-Log "UI SMOKE: app closed gracefully (close requested: $closed)."
    }
    if (-not $responding) { Stop-Safe "UI smoke FAILED: main window not responding after startup." }
    if (-not $startupLogged) { Write-Log "UI SMOKE WARNING: no startup line found in app-errors.log for today; check the manual checklist." }
}

function Show-ManualChecklist {
    Write-Log "MANUAL UI CHECKLIST (verify by eye in the launched app; record results in CHECKPOINT.md):"
    @(
        'SearchBox readable; Find Next/Previous step through matches; match count updates.',
        'Bottom status bar fully readable (no clipped text at 10 DIP).',
        'Compact typography: editor 12 DIP, toolbar 12 DIP, secondary 11 DIP, status 10 DIP; no clipped icons/labels at current DPI.',
        'Maximize Editor opens the expanded RichTextBox in the viewer area: font family/size/color, B/I/U, alignment, RTL/LTR, lists, indent, find/replace, undo/redo, word/char counts; Back to PDF keeps edits; original OCR preserved separately.',
        'Progressive extraction: text appears per completed page with PAGE separators; progress shows real %, done/total, current page, engine, stage, pages/s, elapsed, ETA, failed count.',
        'Cancellation keeps completed pages; Retry Failed re-runs only failed pages; user edits preserved during extraction.',
        'Hybrid Auto on a text-bearing PDF (work/corpus/ar-text.pdf) and on ar-scan.pdf; Sequential Compare Engines on one image; Arabic line grouping on mixed-scan.pdf (mixed language + columns).',
        'Model Manager: installed/integrated/verified states, sizes, Safe Mode summary, Open Folder, default engine persistence.',
        'Dark and light themes both readable; dropdowns legible.',
        'Exports: TXT, Markdown, DOCX (edited + original), PDF (Image PDF mode - rendered pages, NOT searchable text; see PdfExport.cs header for remaining searchable-PDF requirements).'
    ) | ForEach-Object { Write-Log "  [ ] $_" }
}

$exitCode = 1
try {
    New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
    $script:LogReady = $true
    New-Item -ItemType File -Force -Path $LogFile | Out-Null
    Write-Log "SAFE_TEST $Level start (root $Root). Offline only; one engine at a time; CPU-only (MOSS_ORT_THREADS=2)."
    Enter-Lock
    $gates = Test-Gates
    Test-BuildManifest

    $env:MOSS_DATA_DIR = Join-Path $Root 'data'
    $env:LITEPARSE_MODEL_DIR = Join-Path $Root 'data\models'
    $env:MOSS_ORT_THREADS = '2'
    $env:ORT_DISABLE_TELEMETRY = '1'

    $python = (Get-Command python -ErrorAction SilentlyContinue)
    if (-not $python) { Stop-Safe "Missing dependency: 'python' is not on PATH (needed by work/bench_engines.py, test_tess.py, test_paddle.py)." }
    $pyVer = & $python.Source -c "import pymupdf, PIL; print('ok')" 2>&1
    if ($LASTEXITCODE -ne 0) { Stop-Safe "Missing dependency: python packages pymupdf/Pillow failed to import ($pyVer). Install them manually while online, then rerun offline." }
    $worker = Join-Path $Root 'distribution\win-x64-next\moss-ocr-studio.exe'
    if (-not (Test-Path $worker)) { Stop-Safe "Missing staged worker '$worker'. Run RUN_SAFE_BUILD.bat first. (Harnesses target the staged worker only.)" }
    foreach ($f in @('work\bench_engines.py', 'work\test_tess.py', 'work\test_paddle.py', 'work\corpus\ar-scan.pdf', 'work\corpus\ar-p1.png', 'work\corpus\ground_truth.json')) {
        if (-not (Test-Path (Join-Path $Root $f))) { Stop-Safe "Missing test asset: '$f'." }
    }
    Add-Checkpoint ("- BEFORE: gates RAM {0} MB, free commit {1} MB, D: free {2} GB. Level {4} starting; log work/safe-logs/test-{4}-{5}.log" -f $gates.FreeRamMB, $gates.FreeVirtMB, $gates.DiskFreeGB, $Level, $Level, $Stamp)

    $wantPages = switch ($Level) { 'L3' { 5 } 'L4' { 10 } 'L5' { 25 } default { 1 } }
    $incomplete = $false

    if ($Level -eq 'L1') {
        $r = Run-Step 'bench-engines' $python.Source @((Join-Path $Root 'work\bench_engines.py')) 900 $Root
        if ($r.Code -ne 0) { Stop-Safe "bench_engines.py failed (exit $($r.Code)); see step log. No engine was substituted." }
        $benchJson = Join-Path $Root 'work\bench_engines.json'
        if (Test-Path $benchJson) { Copy-Item $benchJson (Join-Path $LogDir "bench-L1-$Stamp.json") -Force }
        $r = Run-Step 'tess-fast-1' $python.Source @((Join-Path $Root 'work\test_tess.py'), 'fast', '1') 300 $Root
        if ($r.Code -ne 0) { Stop-Safe "Tesseract Fast L1 failed (exit $($r.Code))." }
        if (Test-Path (Join-Path $Root 'data\models\Tesseract-OCR\tesseract.exe')) {
            $r = Run-Step 'compare-tesseract' $python.Source @((Join-Path $Root 'work\compare_tesseract.py')) 1200 $Root
            if ($r.Code -ne 0) { Stop-Safe "Tesseract comparison incomplete (exit $($r.Code))." }
        }
        $r = Run-Step 'tess-best-1' $python.Source @((Join-Path $Root 'work\test_tess.py'), 'best', '1') 300 $Root
        if ($r.Code -ne 0) { Stop-Safe "Tesseract Best L1 failed (exit $($r.Code))." }
    }
    else {
        $avail = Get-CorpusPages
        $runPages = [math]::Min($wantPages, $avail)
        Write-Log "Corpus ladder PDF has $avail page(s); level $Level wants $wantPages; running $runPages page(s)."
        if ($runPages -lt 1) { Stop-Safe "Corpus page count unavailable (ar-scan.pdf). Cannot run $Level." }
        if ($Level -eq 'L2') { $runPages = [math]::Min(1, $runPages) }
        $pageArgs = @()
        for ($i = 1; $i -le $runPages; $i++) { $pageArgs += [string]$i }
        $r = Run-Step 'tess-best-pages' $python.Source (@((Join-Path $Root 'work\test_tess.py'), 'best') + $pageArgs) 1800 $Root
        if ($r.Code -ne 0) { Stop-Safe "Tesseract Best page run failed (exit $($r.Code))." }
        $scanPdf = Join-Path $Root 'work\corpus\ar-ladder-scan.pdf'
        if (-not (Test-Path $scanPdf)) { $scanPdf = Join-Path $Root 'work\corpus\ar-scan.pdf' }
        for ($i = 0; $i -lt $runPages; $i++) {
            $r = Run-Step "paddle-page-$i" $python.Source @((Join-Path $Root 'work\test_paddle.py'), $scanPdf, [string]$i) 600 $Root
            if ($r.Code -ne 0) { Stop-Safe "PaddleOCR page $i failed (exit $($r.Code))." }
        }
        if ($runPages -lt $wantPages) {
            $incomplete = $true
            Write-Log "LEVEL $Level INCOMPLETE-CORPUS: ran $runPages of $wantPages requested pages. Ladder corpus has $avail page(s); extend it (work/make_corpus_ladder.py) and rerun. 200-page benchmark stays deferred."
        }
    }

    Test-UiSmoke
    Show-ManualChecklist

    if ($incomplete) {
        Add-Checkpoint "- AFTER: level $Level INCOMPLETE-CORPUS (ran $runPages/$wantPages pages; corpus limit). Completed steps above logged in work/safe-logs/test-$Level-$Stamp.log. UI smoke passed."
        Write-Log "SAFE_TEST $Level finished INCOMPLETE-CORPUS (exit 2)."
        $exitCode = 2
    }
    else {
        Add-Checkpoint "- AFTER: level $Level engine steps passed (bench CER/WER/time/peak in work/safe-logs/, step-*-$Stamp logs); UI smoke passed. Manual checklist still requires human confirmation before claiming UI features verified."
        Write-Log "SAFE_TEST $Level SUCCESS (automated parts). Complete the manual checklist in the log above."
        $exitCode = 0
    }
}
catch {
    Write-Log "SAFE_TEST FAILED: $($_.Exception.Message)"
    $exitCode = 1
}
finally {
    Exit-Lock
}
exit $exitCode
