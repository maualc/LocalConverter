param([string]$Stage = (Join-Path $PSScriptRoot '..\artifacts\stage'))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$cache = Join-Path $root 'artifacts\cache\qpdf'
New-Item -ItemType Directory -Force $cache | Out-Null
$version = '12.4.2'
$archive = Join-Path $cache "qpdf-$version-mingw64.zip"
$expectedHash = '773D2FA0C7D161E2271430734338E560A07B25D0EDF11CEEE8E53DE435012766'
if (!(Test-Path $archive)) {
    Invoke-WebRequest "https://github.com/qpdf/qpdf/releases/download/v$version/qpdf-$version-mingw64.zip" -OutFile $archive
}
if ((Get-FileHash $archive -Algorithm SHA256).Hash -ne $expectedHash) {
    throw 'The qpdf package does not match the pinned SHA256 hash.'
}
$expanded = Join-Path $cache "qpdf-$version"
if (!(Test-Path $expanded)) { Expand-Archive -LiteralPath $archive -DestinationPath $expanded }
$binary = Get-ChildItem -LiteralPath $expanded -Recurse -Filter qpdf.exe | Select-Object -First 1
if (!$binary) { throw 'qpdf.exe was not found in the pinned package.' }
$destination = Join-Path $Stage 'engine\qpdf'
$binDestination = Join-Path $destination 'bin'
New-Item -ItemType Directory -Force $binDestination | Out-Null
Copy-Item -Path (Join-Path $binary.Directory.FullName '*') -Destination $binDestination -Force
$license = Get-ChildItem -LiteralPath $expanded -Recurse -Filter license.html | Select-Object -First 1
if (!$license) { throw 'The qpdf license was not found in the pinned package.' }
Copy-Item -LiteralPath $license.FullName -Destination (Join-Path $destination 'LICENSE.html') -Force
@"
qpdf $version (Windows x64)
Source: https://github.com/qpdf/qpdf/releases/tag/v$version
SHA256 of build archive: $expectedHash
The unmodified package is distributed with its included license and notices.
"@ | Set-Content -LiteralPath (Join-Path $destination 'SOURCE.txt') -Encoding utf8
if (!(Test-Path (Join-Path $destination 'bin\qpdf.exe'))) { throw 'qpdf staging failed.' }
