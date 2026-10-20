param([Parameter(Mandatory)][string]$Stage)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$destination = Join-Path $Stage 'engine\tesseract'
$dataDestination = Join-Path $destination 'tessdata'
$cache = Join-Path $root 'artifacts\cache\tessdata'
$package = Join-Path $env:USERPROFILE '.nuget\packages\tesseractocr\5.5.2'
if (!(Test-Path $package)) { throw 'Restore NuGet packages before preparing the OCR engine.' }
New-Item -ItemType Directory -Force $dataDestination, $cache | Out-Null
Copy-Item (Join-Path $package 'x64\tesseract.exe') $destination -Force
Copy-Item (Join-Path $package 'x64\tesseract55.dll') $destination -Force
Copy-Item (Join-Path $package 'x64\leptonica-1.85.0.dll') $destination -Force

$revision = '87416418657359cb625c412a48b6e1d6d41c29bd'
$hashes = @{
    'eng.traineddata' = '7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2'
    'spa.traineddata' = '6F2E04D02774A18F01BED44B1111F2CD7F3BA7AC9DC4373CD3F898A40EA6B464'
    'LICENSE' = 'CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30'
}
foreach ($name in $hashes.Keys) {
    $cached = Join-Path $cache $name
    if (!(Test-Path $cached) -or (Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash -ne $hashes[$name]) {
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/$revision/$name" -OutFile $cached
    }
    if ((Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash -ne $hashes[$name]) {
        throw "OCR language data checksum mismatch: $name"
    }
    Copy-Item -LiteralPath $cached -Destination (Join-Path $dataDestination $name) -Force
}
