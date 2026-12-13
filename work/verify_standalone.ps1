$ErrorActionPreference = 'Stop'
$source = 'D:\App Window\MOSS OCR Studio\distribution\win-x64-repaired'
$target = Join-Path $env:TEMP 'moss-standalone-check'
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item "$source\*" $target
Get-ChildItem $target | ForEach-Object { "{0}`t{1} bytes" -f $_.Name, $_.Length }

$env:MOSS_DATA_DIR = 'D:\App Window\MOSS OCR Studio\data'
$env:LITEPARSE_MODEL_DIR = 'D:\App Window\MOSS OCR Studio\data\models'
$process = Start-Process -FilePath (Join-Path $target 'Moss.Native.exe') -WorkingDirectory $target -PassThru
Start-Sleep -Seconds 8
$process.Refresh()
"alive: $(-not $process.HasExited)"
if (-not $process.HasExited) {
    "window title: '$($process.MainWindowTitle)'"
    "responding: $($process.Responding)"
    "memory MB: $([math]::Round($process.WorkingSet64 / 1MB, 1))"
    Stop-Process -Id $process.Id -Force
} else {
    "exit code: $($process.ExitCode)"
}
