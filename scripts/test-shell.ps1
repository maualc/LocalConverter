param([string]$Stage = (Join-Path $PSScriptRoot '..\artifacts\stage'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$version = (Get-Content (Join-Path $root 'packaging\version.txt') -Raw).Trim()
$dll = Join-Path $Stage "shell\LocalConverter.Shell.$version.dll"
if (!(Test-Path $dll)) { throw 'Build the extension with scripts/build-shell.ps1 first.' }
$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path $vswhere)) { throw 'Visual Studio Build Tools is not installed.' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
& (Join-Path $installation 'Common7\Tools\Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64
$intermediate = Join-Path $root 'artifacts\shell-obj'
New-Item -ItemType Directory -Force $intermediate | Out-Null
$exe = Join-Path $root 'artifacts\ShellSmoke.exe'
$obj = Join-Path $intermediate 'ShellSmoke.obj'
& cl.exe /nologo /utf-8 /std:c++17 /EHsc /MT "/Fo$obj" (Join-Path $root 'tests\ShellSmoke.cpp') shell32.lib ole32.lib /link "/OUT:$exe"
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the extension smoke test.' }
$id = [guid]::NewGuid().ToString('N')
$sample = Join-Path $env:TEMP "LocalConverter-$id-naïve.webp"
$document = Join-Path $env:TEMP "LocalConverter-$id-document.docx"
$rtf = Join-Path $env:TEMP "LocalConverter-$id-document.rtf"
$pdf = Join-Path $env:TEMP "LocalConverter-$id-document.pdf"
$mp4 = Join-Path $env:TEMP "LocalConverter-$id-video.mp4"
$heic = Join-Path $env:TEMP "LocalConverter-$id-photo.heic"
$mediaSamples = @('.avi', '.mov', '.mkv', '.webm') | ForEach-Object { Join-Path $env:TEMP "LocalConverter-$id-media$_" }
$m4a = Join-Path $env:TEMP "LocalConverter-$id-audio.m4a"
$bmp = Join-Path $env:TEMP "LocalConverter-$id-image.bmp"
$image = Join-Path $env:TEMP "LocalConverter-$id-image.png"
$converted = [System.IO.Path]::ChangeExtension($image, '.jpg')
[System.IO.File]::WriteAllBytes($sample, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($document, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($rtf, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($pdf, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($mp4, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($heic, [byte[]]@(1,2,3))
[System.IO.File]::WriteAllBytes($m4a, [byte[]]@(1,2,3))
foreach ($mediaSample in $mediaSamples) { [System.IO.File]::WriteAllBytes($mediaSample, [byte[]]@(1,2,3)) }
[System.IO.File]::WriteAllBytes($bmp, [byte[]]@(1,2,3))
Add-Type -AssemblyName System.Drawing
$bitmap = [System.Drawing.Bitmap]::new(4,4)
try { $bitmap.Save($image, [System.Drawing.Imaging.ImageFormat]::Png) }
finally { $bitmap.Dispose() }
Remove-Item $converted -ErrorAction SilentlyContinue
$previousLocalAppData = $env:LOCALAPPDATA
$env:LOCALAPPDATA = Join-Path $root 'artifacts\test-localappdata'
try {
    & $exe $dll $sample 'JPG,PNG,BMP,TIFF,AVIF,JXL,ICO'
    if ($LASTEXITCODE -ne 0) { throw "COM smoke test failed: $LASTEXITCODE" }
    & $exe $dll $heic 'JPG,PNG,WEBP,BMP,TIFF,AVIF,JXL,ICO'
    if ($LASTEXITCODE -ne 0) { throw "COM HEIC submenu test failed: $LASTEXITCODE" }
    & $exe $dll $document 'PDF,ODT,RTF,TXT'
    if ($LASTEXITCODE -ne 0) { throw "COM document submenu test failed: $LASTEXITCODE" }
    & $exe $dll $rtf 'PDF,DOCX,ODT,TXT'
    if ($LASTEXITCODE -ne 0) { throw "COM RTF submenu test failed: $LASTEXITCODE" }
    & $exe $dll $pdf 'TXT,DOCX,ODT,RTF'
    if ($LASTEXITCODE -ne 0) { throw "COM PDF submenu test failed: $LASTEXITCODE" }
    & $exe $dll $mp4 'MP3,WAV,FLAC,M4A,OGG,WEBM,MKV,GIF'
    if ($LASTEXITCODE -ne 0) { throw "COM MP4 submenu test failed: $LASTEXITCODE" }
    & $exe $dll $m4a 'MP3,WAV,FLAC,OGG'
    if ($LASTEXITCODE -ne 0) { throw "COM M4A submenu test failed: $LASTEXITCODE" }
    & $exe $dll $bmp 'JPG,PNG,WEBP,TIFF,AVIF,JXL,ICO'
    if ($LASTEXITCODE -ne 0) { throw "COM BMP submenu test failed: $LASTEXITCODE" }
    & $exe $dll $image 'JPG,WEBP,BMP,TIFF,AVIF,JXL,ICO' 'JPG'
    if ($LASTEXITCODE -ne 0) { throw "COM conversion launch test failed: $LASTEXITCODE" }
    for ($attempt = 0; $attempt -lt 150 -and !(Test-Path $converted); $attempt++) { Start-Sleep -Milliseconds 100 }
    if (!(Test-Path $converted)) { throw 'The background conversion did not create a JPG.' }
}
finally {
    $env:LOCALAPPDATA = $previousLocalAppData
    Remove-Item $sample -ErrorAction SilentlyContinue
    Remove-Item $document -ErrorAction SilentlyContinue
    Remove-Item $rtf -ErrorAction SilentlyContinue
    Remove-Item $pdf -ErrorAction SilentlyContinue
    Remove-Item $mp4 -ErrorAction SilentlyContinue
    Remove-Item $heic -ErrorAction SilentlyContinue
    Remove-Item $m4a -ErrorAction SilentlyContinue
    foreach ($mediaSample in $mediaSamples) { Remove-Item $mediaSample -ErrorAction SilentlyContinue }
    Remove-Item $bmp -ErrorAction SilentlyContinue
    Remove-Item $image -ErrorAction SilentlyContinue
    Remove-Item $converted -ErrorAction SilentlyContinue
}
