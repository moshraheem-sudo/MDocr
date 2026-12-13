# Elevated read-only: historical WER kernel report signatures.
$diag = 'D:\App Window\MOSS OCR Studio\work\diag'
$out = Join-Path $diag 'wer-kernel-sigs.txt'
Remove-Item $out -ErrorAction SilentlyContinue
$dirs = Get-ChildItem 'C:\ProgramData\Microsoft\Windows\WER\ReportArchive' -Force -ErrorAction SilentlyContinue |
  Where-Object { $_.Name -match '^Kernel_' } | Sort-Object LastWriteTime
foreach ($d in $dirs) {
  "--- $($d.LastWriteTime) $($d.Name)" | Out-File $out -Append -Encoding ascii
  $wer = Join-Path $d.FullName 'Report.wer'
  if (Test-Path $wer) {
    Get-Content $wer -ErrorAction SilentlyContinue |
      Where-Object { $_ -match '^(EventType|Sig\[|DynamicSig\[|OsInfo\[)' } |
      Out-File $out -Append -Encoding ascii
  } else { "(no Report.wer readable)" | Out-File $out -Append -Encoding ascii }
}
"DONE3" | Out-File (Join-Path $diag 'DONE3.txt') -Encoding ascii
