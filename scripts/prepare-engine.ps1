param([string]$Stage = (Join-Path $PSScriptRoot '..\artifacts\stage'))
$ErrorActionPreference = 'Stop'
$cache = Join-Path $env:LOCALAPPDATA 'LocalConverterBuild'
New-Item -ItemType Directory -Force $cache | Out-Null
$version = '26.2.4'
$fileName = "LibreOfficePortable_${version}_MultilingualStandard.paf.exe"
$package = Join-Path $cache $fileName
$expectedHash = '4BDE93374AEF4409243505B20D16561A4628AC7591457DD01FC6E1CCF571BA65'
if (!(Test-Path $package)) {
    Invoke-WebRequest "https://download.documentfoundation.org/libreoffice/portable/$version/$fileName" -OutFile $package
}
if ((Get-FileHash $package -Algorithm SHA256).Hash -ne $expectedHash) { throw 'The LibreOffice package does not match the official SHA256 hash.' }

$extracted = Join-Path $cache 'LibreOfficeExtracted'
$soffice = Join-Path $extracted 'App\libreoffice\program\soffice.com'
if (!(Test-Path $soffice)) {
    $seven = Join-Path $cache '7zfull\7z.exe'
    if (!(Test-Path $seven)) {
        $extractor = Join-Path $cache '7zr.exe'
        $extra = Join-Path $cache '7z-extra.7z'
        $msi = Join-Path $cache '7z2604-x64.msi'
        if (!(Test-Path $extractor)) { Invoke-WebRequest 'https://www.7-zip.org/a/7zr.exe' -OutFile $extractor }
        if (!(Test-Path $extra)) { Invoke-WebRequest 'https://www.7-zip.org/a/7z2604-extra.7z' -OutFile $extra }
        if (!(Test-Path $msi)) { Invoke-WebRequest 'https://www.7-zip.org/a/7z2604-x64.msi' -OutFile $msi }
        & $extractor x $extra "-o$(Join-Path $cache '7z')" -y | Out-Null
        $fullDir = Join-Path $cache '7zfull'
        New-Item -ItemType Directory -Force $fullDir | Out-Null
        & (Join-Path $cache '7z\x64\7za.exe') e $msi '_7z.exe' '_7z.dll' "-o$fullDir" -y | Out-Null
        Move-Item (Join-Path $fullDir '_7z.exe') $seven
        Move-Item (Join-Path $fullDir '_7z.dll') (Join-Path $fullDir '7z.dll')
    }
    & $seven x $package "-o$extracted" -y | Out-Null
    if (!(Test-Path $soffice)) { throw 'soffice.com was not found in the portable package.' }
}
$destination = Join-Path $Stage 'engine\libreoffice'
New-Item -ItemType Directory -Force $destination | Out-Null
Copy-Item (Join-Path $extracted 'App\libreoffice\*') $destination -Recurse -Force
if (!(Test-Path (Join-Path $destination 'program\soffice.com'))) { throw 'The private document engine was not copied correctly.' }
