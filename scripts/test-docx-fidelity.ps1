param([Parameter(Mandatory)][string]$InputPdf, [Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$sdk = if (Get-Command dotnet -ErrorAction SilentlyContinue) { (Get-Command dotnet).Source } else {
    Join-Path $env:LOCALAPPDATA 'LocalConverterSdk\dotnet\dotnet.exe'
}
$engine = Join-Path $root 'artifacts\stage\engine'
$env:LOCALCONVERTER_SOFFICE = Join-Path $engine 'libreoffice\program\soffice.com'
$env:LOCALCONVERTER_QPDF = Join-Path $engine 'qpdf\bin\qpdf.exe'
$env:LOCALCONVERTER_TESSERACT = Join-Path $engine 'tesseract\tesseract.exe'
$env:LOCALCONVERTER_TESSDATA = Join-Path $engine 'tesseract\tessdata'
$project = Join-Path $root 'tools\LocalConverter.FidelityCheck\LocalConverter.FidelityCheck.csproj'
& $sdk run --project $project -c Release -- (Resolve-Path -LiteralPath $InputPdf).Path ([IO.Path]::GetFullPath($OutputDirectory))
if ($LASTEXITCODE -ne 0) { throw 'The fidelity check failed; inspect the report and rendered document.' }
