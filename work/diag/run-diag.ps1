# Elevated read-only crash diagnostics. Approved 2026-12-12 for dump analysis only.
# No OCR, no builds, no installs, no modifications to dumps or system settings.
$ErrorActionPreference = 'Continue'
$diag = 'D:\App Window\MOSS OCR Studio\work\diag'
New-Item -ItemType Directory -Force -Path $diag, 'D:\Symbols' | Out-Null
$log = Join-Path $diag 'inventory.txt'
"Started $(Get-Date) as $([Security.Principal.WindowsIdentity]::GetCurrent().Name)" | Out-File $log -Encoding utf8

function Section($t) { "`r`n===== $t =====`r`n$(Get-Date)" | Tee-Object -FilePath $log -Append }

Section 'Dump inventory'
foreach ($p in @('C:\WINDOWS\MEMORY.DMP', 'C:\WINDOWS\Minidump', 'C:\WINDOWS\LiveKernelReports')) {
  "--- $p (exists=$(Test-Path $p))" | Tee-Object -FilePath $log -Append
  if (Test-Path $p) {
    $item = Get-Item $p -Force -ErrorAction SilentlyContinue
    if ($item -and -not $item.PSIsContainer) { "  $($item.Length) bytes, LastWrite=$($item.LastWriteTime)" | Tee-Object -FilePath $log -Append }
    else {
      Get-ChildItem $p -Recurse -File -Force -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        ForEach-Object { "  $($_.LastWriteTime)  $([math]::Round($_.Length/1MB,2)) MB  $($_.FullName)" | Tee-Object -FilePath $log -Append }
    }
  }
}

Section 'WER Kernel report folders'
Get-ChildItem 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive' -Force -ErrorAction SilentlyContinue |
  Where-Object { $_.Name -match '^Kernel_' } | Sort-Object LastWriteTime |
  ForEach-Object { "$($_.LastWriteTime)  $($_.Name)" | Tee-Object -FilePath $log -Append }

Section 'BugCheck 1001 events (actual kernel crashes, retained log)'
try {
  $ev = Get-WinEvent -FilterHashtable @{LogName='System'; Id=1001; ProviderName='Microsoft-Windows-WER-SystemErrorReporting'} -MaxEvents 60 -ErrorAction Stop
  "count(shown)=$($ev.Count)" | Tee-Object -FilePath $log -Append
  foreach ($e in $ev) { "$($e.TimeCreated) :: $(($e.Message -replace '\s+',' '))" | Tee-Object -FilePath $log -Append }
} catch { "query failed: $($_.Exception.Message)" | Tee-Object -FilePath $log -Append }

Section 'Kernel-Power 41 events (retained log)'
try {
  $ev = Get-WinEvent -FilterHashtable @{LogName='System'; Id=41; ProviderName='Microsoft-Windows-Kernel-Power'} -MaxEvents 60 -ErrorAction Stop
  "count(shown)=$($ev.Count)" | Tee-Object -FilePath $log -Append
  foreach ($e in $ev) { [xml]$x = $e.ToXml(); $pairs = @(); foreach ($d in $x.Event.EventData.Data) { $pairs += "$($d.Name)=$($d.'#text')" }; "$($e.TimeCreated) :: $($pairs -join ' ')" | Tee-Object -FilePath $log -Append }
} catch { "query failed: $($_.Exception.Message)" | Tee-Object -FilePath $log -Append }

$cdb = 'C:\Program Files\WindowsApps\Microsoft.WinDbg_1.2612.1001.0_x64__8wekyb3d8bbwe\amd64\cdb.exe'
$sym = 'srv*D:\Symbols*https://msdl.microsoft.com/download/symbols'
"Debugger: $cdb exists=$(Test-Path $cdb)" | Tee-Object -FilePath $log -Append

function Analyze($dump, $name) {
  $out = Join-Path $diag "$name.log"
  Section "Analyzing $name : $dump"
  if (-not (Test-Path $dump)) { "missing" | Tee-Object -FilePath $log -Append; return }
  & $cdb -y $sym -z $dump -c "!analyze -v; lm t n; q" 2>&1 | Out-File $out -Encoding utf8
  "wrote $out ($((Get-Item $out).Length) bytes)" | Tee-Object -FilePath $log -Append
}

if (Test-Path 'C:\WINDOWS\MEMORY.DMP') { Analyze 'C:\WINDOWS\MEMORY.DMP' 'memory-dmp' }

$minis = Get-ChildItem 'C:\WINDOWS\Minidump' -Filter '*.dmp' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending
$i = 0
foreach ($m in $minis) { Analyze $m.FullName ("minidump-{0}-{1}" -f $i, $m.BaseName); $i++ }

$lives = Get-ChildItem 'C:\WINDOWS\LiveKernelReports' -Recurse -Filter '*.dmp' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 6
$i = 0
foreach ($l in $lives) { Analyze $l.FullName ("live-{0}-{1}" -f $i, $l.BaseName); $i++ }

Section 'Moss.Native.exe WER metadata (latest 3 AppCrash reports)'
try {
  $dirs = Get-ChildItem 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive' -Force -ErrorAction Stop |
    Where-Object { $_.Name -match '^AppCrash_Moss\.Native' } | Sort-Object LastWriteTime -Descending | Select-Object -First 3
  foreach ($d in $dirs) {
    "--- $($d.Name) ($($d.LastWriteTime))" | Tee-Object -FilePath $log -Append
    $wer = Join-Path $d.FullName 'Report.wer'
    if (Test-Path $wer) {
      Get-Content $wer -ErrorAction SilentlyContinue |
        Where-Object { $_ -match '^(EventType|Sig\[|DynamicSig\[|FriendlyEventName|AppName|AppPath|ReportIdentifier)=' } |
        ForEach-Object { $_ | Tee-Object -FilePath $log -Append }
    }
  }
} catch { "WER read failed: $($_.Exception.Message)" | Tee-Object -FilePath $log -Append }

Section 'Driver list (driverquery snapshot)'
try { driverquery /v /fo csv 2>&1 | Out-File (Join-Path $diag 'drivers.csv') -Encoding utf8; "drivers.csv written" | Tee-Object -FilePath $log -Append } catch { "driverquery failed: $($_.Exception.Message)" }

Section 'Storage reliability counters (read-only)'
try {
  Get-PhysicalDisk | ForEach-Object {
    $c = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
    if ($c) { "$($_.FriendlyName): Temp=$($c.Temperature) Wear=$($c.Wear) ReadErrors=$($c.ReadErrorsTotal) WriteErrors=$($c.WriteErrorsTotal) PowerOnHours=$($c.PowerOnHours)" | Tee-Object -FilePath $log -Append }
    else { "$($_.FriendlyName): counters unavailable" | Tee-Object -FilePath $log -Append }
  }
} catch { "storage counters failed: $($_.Exception.Message)" }

Section 'Done'
"DONE $(Get-Date)" | Out-File (Join-Path $diag 'DONE.txt') -Encoding utf8
