# Elevated read-only dump analysis v2. Approved for crash-dump analysis only.
$ErrorActionPreference = 'Continue'
$diag = 'D:\App Window\MOSS OCR Studio\work\diag'
New-Item -ItemType Directory -Force -Path $diag, 'D:\Symbols' | Out-Null
Remove-Item (Join-Path $diag 'DONE2.txt') -ErrorAction SilentlyContinue
$cdb = 'D:\Tools\WinDbg\amd64\cdb.exe'
$sym = 'srv*D:\Symbols*https://msdl.microsoft.com/download/symbols'

function Analyze($dump, $name) {
  $out = Join-Path $diag "$name.log"
  "Analyzing $name : $dump" | Out-File (Join-Path $diag 'analyze-index.txt') -Append -Encoding ascii
  & $cdb -y $sym -z $dump -c "!analyze -v; lm t n; q" *> $out
  "$name log bytes=$((Get-Item $out -ErrorAction SilentlyContinue).Length)" | Out-File (Join-Path $diag 'analyze-index.txt') -Append -Encoding ascii
}

$minis = Get-ChildItem 'C:\WINDOWS\Minidump' -Filter '*.dmp' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending
$i = 0
foreach ($m in $minis) { Analyze $m.FullName ("minidump-{0}-{1}" -f $i, $m.BaseName); $i++ }

$lives = Get-ChildItem 'C:\WINDOWS\LiveKernelReports' -Recurse -Filter '*.dmp' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 6
$i = 0
foreach ($l in $lives) { Analyze $l.FullName ("live-{0}-{1}" -f $i, $l.BaseName); $i++ }
"live dumps found: $($lives.Count)" | Out-File (Join-Path $diag 'analyze-index.txt') -Append -Encoding ascii

# Moss.Native WER: dump first 120 lines of latest 3 reports (ASCII-safe copy)
$werOut = Join-Path $diag 'moss-wer.txt'
try {
  $dirs = Get-ChildItem 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive' -Force -ErrorAction Stop |
    Where-Object { $_.Name -match '^AppCrash_Moss\.Native' } | Sort-Object LastWriteTime -Descending | Select-Object -First 3
  foreach ($d in $dirs) {
    "--- $($d.Name) ($($d.LastWriteTime))" | Out-File $werOut -Append -Encoding ascii
    $wer = Join-Path $d.FullName 'Report.wer'
    if (Test-Path $wer) {
      Get-Content $wer -ErrorAction SilentlyContinue | Select-Object -First 120 | Out-File $werOut -Append -Encoding ascii
    }
  }
} catch { "WER read failed: $($_.Exception.Message)" | Out-File $werOut -Append -Encoding ascii }

# Storage reliability counters (read-only)
$stoOut = Join-Path $diag 'storage.txt'
try {
  Get-PhysicalDisk | ForEach-Object {
    $c = $_ | Get-StorageReliabilityCounter -ErrorAction SilentlyContinue
    if ($c) { "$($_.FriendlyName): Temp=$($c.Temperature) Wear=$($c.Wear) ReadErrorsTotal=$($c.ReadErrorsTotal) WriteErrorsTotal=$($c.WriteErrorsTotal) PowerOnHours=$($c.PowerOnHours) StartStopCycleCount=$($c.StartStopCycleCount)" | Out-File $stoOut -Append -Encoding ascii }
  }
} catch { "storage counters failed: $($_.Exception.Message)" | Out-File $stoOut -Append -Encoding ascii }

"DONE2 $(Get-Date)" | Out-File (Join-Path $diag 'DONE2.txt') -Encoding ascii
