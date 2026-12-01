param([switch]$Full, [switch]$DigitalOnly)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { (Get-Command dotnet).Source } else { Join-Path $env:LOCALAPPDATA 'LocalConverterSdk\dotnet\dotnet.exe' }
if (!(Test-Path $dotnet)) { throw 'Install the .NET 10 SDK to run benchmarks.' }
$engine = Join-Path $root 'artifacts\stage\engine'
$env:LOCALCONVERTER_SOFFICE = Join-Path $engine 'libreoffice\program\soffice.com'
$env:LOCALCONVERTER_FFMPEG = Join-Path $engine 'ffmpeg\bin\ffmpeg.exe'
$env:LOCALCONVERTER_QPDF = Join-Path $engine 'qpdf\bin\qpdf.exe'
$env:LOCALCONVERTER_TESSERACT = Join-Path $engine 'tesseract\tesseract.exe'
$env:LOCALCONVERTER_TESSDATA = Join-Path $engine 'tesseract\tessdata'
$required = @($env:LOCALCONVERTER_SOFFICE, $env:LOCALCONVERTER_FFMPEG,
    $env:LOCALCONVERTER_QPDF, $env:LOCALCONVERTER_TESSERACT, $env:LOCALCONVERTER_TESSDATA)
foreach ($path in $required) { if (!(Test-Path $path)) { throw "Missing benchmark engine: $path" } }
$project = Join-Path $root 'benchmarks\LocalConverter.Benchmarks\LocalConverter.Benchmarks.csproj'
if ($Full -and $DigitalOnly) { throw 'Choose either -Full or -DigitalOnly.' }
if ($Full) { & $dotnet run --project $project -c Release -- --full }
elseif ($DigitalOnly) { & $dotnet run --project $project -c Release -- --digital-only }
else { & $dotnet run --project $project -c Release }
if ($LASTEXITCODE -ne 0) { throw 'Benchmark run failed.' }
