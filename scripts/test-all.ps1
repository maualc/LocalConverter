param([switch]$Strict)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$localSdk = Join-Path $env:LOCALAPPDATA 'LocalConverterSdk\dotnet\dotnet.exe'
$dotnet = if (Test-Path $localSdk) {
    $localSdk
} elseif (Get-Command dotnet -ErrorAction SilentlyContinue) {
    (Get-Command dotnet).Source
} else {
    $localSdk
}
if (!(Test-Path $dotnet)) { throw 'Install the .NET 10 SDK to run the tests.' }
$engine = Join-Path $root 'artifacts\stage\engine'
$locations = @{
    LOCALCONVERTER_SOFFICE = Join-Path $engine 'libreoffice\program\soffice.com'
    LOCALCONVERTER_FFMPEG = Join-Path $engine 'ffmpeg\bin\ffmpeg.exe'
    LOCALCONVERTER_QPDF = Join-Path $engine 'qpdf\bin\qpdf.exe'
    LOCALCONVERTER_TESSERACT = Join-Path $engine 'tesseract\tesseract.exe'
    LOCALCONVERTER_TESSDATA = Join-Path $engine 'tesseract\tessdata'
}
foreach ($variable in $locations.Keys) {
    if (Test-Path $locations[$variable]) {
        [Environment]::SetEnvironmentVariable($variable, $locations[$variable], 'Process')
    } elseif ($Strict) {
        throw "Required engine is missing: $variable at $($locations[$variable])"
    }
}
& $dotnet test (Join-Path $root 'LocalConverter.slnx') --configuration Release
if ($LASTEXITCODE -ne 0) { throw 'The .NET test suite failed.' }
if ($Strict) {
    & (Join-Path $PSScriptRoot 'test-shell.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'The Explorer integration test failed.' }
}
