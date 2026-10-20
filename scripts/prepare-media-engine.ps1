param([string]$Stage = (Join-Path $PSScriptRoot '..\artifacts\stage'))
$ErrorActionPreference = 'Stop'
$cache = Join-Path $env:LOCALAPPDATA 'LocalConverterBuild'
New-Item -ItemType Directory -Force $cache | Out-Null
$release = 'autobuild-2026-10-19-13-06'
$name = 'ffmpeg-n9.0.2-28-g669f5ab083-win64-lgpl-shared-9.0'
$expectedHash = '557513674C1628D82CAD40515D75BC28D26C4730582B4029B018C4A1FF77A49C'
$package = Join-Path $cache "$name.zip"
if (!(Test-Path $package)) {
    Invoke-WebRequest "https://github.com/BtbN/FFmpeg-Builds/releases/download/$release/$name.zip" -OutFile $package
}
if ((Get-FileHash $package -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'The FFmpeg package does not match the pinned SHA256 hash.'
}

$extracted = Join-Path $cache $name
$sourceBin = Join-Path $extracted 'bin'
if (!(Test-Path (Join-Path $sourceBin 'ffmpeg.exe')) -or !(Test-Path (Join-Path $sourceBin 'ffprobe.exe'))) {
    Expand-Archive -LiteralPath $package -DestinationPath $cache -Force
}
if (!(Test-Path (Join-Path $sourceBin 'ffmpeg.exe')) -or !(Test-Path (Join-Path $sourceBin 'ffprobe.exe'))) {
    throw 'The FFmpeg executables were not found in the pinned package.'
}

$destination = Join-Path $Stage 'engine\ffmpeg'
$bin = Join-Path $destination 'bin'
New-Item -ItemType Directory -Force $bin | Out-Null
Copy-Item (Join-Path $sourceBin 'ffmpeg.exe') $bin -Force
Copy-Item (Join-Path $sourceBin 'ffprobe.exe') $bin -Force
Copy-Item (Join-Path $sourceBin '*.dll') $bin -Force
Copy-Item (Join-Path $extracted 'LICENSE.txt') $destination -Force
@"
FFmpeg build: $name
Build source: https://github.com/BtbN/FFmpeg-Builds/releases/tag/$release
FFmpeg source: https://github.com/FFmpeg/FFmpeg/tree/669f5ab083
SHA256 of build archive: $expectedHash
The unmodified LGPL shared build is distributed with its LICENSE.txt.
"@ | Set-Content -Path (Join-Path $destination 'SOURCE.txt') -Encoding utf8

$encoders = & (Join-Path $bin 'ffmpeg.exe') -hide_banner -encoders 2>&1
if ($LASTEXITCODE -ne 0 -or !($encoders | Select-String 'libmp3lame')) {
    throw 'The FFmpeg build does not provide the libmp3lame encoder.'
}
