<#
.SYNOPSIS
    Point the MDocr Runtime Manager at GitHub Release assets for the optional runtimes.

.DESCRIPTION
    MDocr's Runtime Manager (RuntimeManagerWindow.cs) resolves its download URL from the
    user environment variables MDOCR_TESSERACT_RUNTIME_URL and MDOCR_EASYOCR_RUNTIME_URL
    (HTTPS only). Before installing, it verifies the exact byte size and SHA-256 from the
    built-in catalog (dist\runtimes\runtime-catalog.json), so the uploaded assets must be
    byte-identical to the local ZIPs in dist\runtimes.

    PRE-REQUISITES (one-time, release owner):
      1. Create a GitHub Release tagged "runtimes-v1" in the repository below.
      2. Upload dist\runtimes\MDocr-Tesseract-Runtime.zip and
         dist\runtimes\MDocr-EasyOCR-Runtime.zip as release assets (exact file names).
      3. Set $RepoOwner / $RepoName below to the real repository, then run this script
         once on each user machine (sets User-scope env vars; restart MDocr afterwards).

    Expected hashes (see distribution\SHA256SUMS.txt):
      MDocr-Tesseract-Runtime.zip  7722FFD7AD8E9439F1487A3DD57AE8BD2AAE3D1824AF3A6DF9CF18AE8EA48AA1 (75,667,836 B)
      MDocr-EasyOCR-Runtime.zip    E173AB9A9034480C9E66295265FF445C95FF5B05E128192E875E29C45AF9A329 (266,910,464 B)
#>
param(
    # Proposed repository (pending owner confirmation + creation + asset upload).
    # NOTE: the bundled app catalog already defaults to these URLs, so this script is
    # only needed to override them via environment variables. End users need neither.
    [string]$RepoOwner = "moshraheem-sudo",
    [string]$RepoName  = "MDocr",
    [string]$Tag       = "runtimes-v1"
)

$base = "https://github.com/$RepoOwner/$RepoName/releases/download/$Tag"
$tessUrl = "$base/MDocr-Tesseract-Runtime.zip"
$easyUrl = "$base/MDocr-EasyOCR-Runtime.zip"

[Environment]::SetEnvironmentVariable("MDOCR_TESSERACT_RUNTIME_URL", $tessUrl, "User")
[Environment]::SetEnvironmentVariable("MDOCR_EASYOCR_RUNTIME_URL", $easyUrl, "User")

Write-Host "MDOCR_TESSERACT_RUNTIME_URL = $tessUrl"
Write-Host "MDOCR_EASYOCR_RUNTIME_URL   = $easyUrl"
Write-Host "Restart MDocr, then use Runtime Manager > Download & Install."
