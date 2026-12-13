param(
    [string]$Job,
    [Parameter(Mandatory = $true)][string]$Out,
    [switch]$Languages
)
$ErrorActionPreference = 'Stop'
[void][Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
[void][Windows.Storage.StorageFile, Windows.Storage, ContentType = WindowsRuntime]
[void][Windows.Graphics.Imaging.BitmapDecoder, Windows.Graphics, ContentType = WindowsRuntime]
[void][Windows.Globalization.Language, Windows.Foundation, ContentType = WindowsRuntime]
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
    $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'
})[0]
function Await($operation, $type) {
    $asTask.MakeGenericMethod($type).Invoke($null, @($operation)).GetAwaiter().GetResult()
}

function New-Engine([string]$tag) {
    $language = [Windows.Globalization.Language]::new($tag)
    if ([Windows.Media.Ocr.OcrEngine]::IsLanguageSupported($language)) {
        return [Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage($language)
    }
    return $null
}

if ($Languages) {
    $tags = New-Object System.Collections.ArrayList
    foreach ($language in [Windows.Media.Ocr.OcrEngine]::AvailableRecognizerLanguages) { [void]$tags.Add($language.LanguageTag) }
    $langJson = ConvertTo-Json -InputObject @($tags) -Compress
    [System.IO.File]::WriteAllText($Out, $langJson, (New-Object System.Text.UTF8Encoding($false)))
    exit 0
}

$items = Get-Content -LiteralPath $Job -Raw -Encoding UTF8 | ConvertFrom-Json
$engineCache = @{}
$results = New-Object System.Collections.ArrayList

foreach ($item in $items) {
    $entry = [ordered]@{ id = $item.id; ok = $true; language = $item.lang; text = ''; lines = @(); error = $null }
    try {
        $engine = $null
        if ($engineCache.ContainsKey($item.lang)) { $engine = $engineCache[$item.lang] }
        else { $engine = New-Engine $item.lang; $engineCache[$item.lang] = $engine }
        if ($null -eq $engine) { throw "Windows OCR language pack is not installed: $($item.lang)" }

        $winPath = [System.IO.Path]::GetFullPath($item.path)
        $file = Await ([Windows.Storage.StorageFile]::GetFileFromPathAsync($winPath)) ([Windows.Storage.StorageFile])
        $stream = Await ($file.OpenAsync([Windows.Storage.FileAccessMode]::Read)) ([Windows.Storage.Streams.IRandomAccessStream])
        $decoder = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $bitmap = Await ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        try {
            $ocr = Await ($engine.RecognizeAsync($bitmap)) ([Windows.Media.Ocr.OcrResult])
            $entry.text = $ocr.Text
            $lines = New-Object System.Collections.ArrayList
            foreach ($line in $ocr.Lines) {
                $words = New-Object System.Collections.ArrayList
                foreach ($word in $line.Words) {
                    [void]$words.Add([ordered]@{
                        text = $word.Text
                        x = [math]::Round($word.BoundingRect.X, 2)
                        y = [math]::Round($word.BoundingRect.Y, 2)
                        w = [math]::Round($word.BoundingRect.Width, 2)
                        h = [math]::Round($word.BoundingRect.Height, 2)
                    })
                }
                [void]$lines.Add([ordered]@{ text = $line.Text; words = $words })
            }
            $entry.lines = $lines
        }
        finally {
            $bitmap.Dispose()
            $stream.Dispose()
        }
    }
    catch {
        $entry.ok = $false
        $entry.error = $_.Exception.Message
    }
    [void]$results.Add($entry)
}

$json = ConvertTo-Json -InputObject @($results) -Depth 8 -Compress
[System.IO.File]::WriteAllText($Out, $json, (New-Object System.Text.UTF8Encoding($false)))
