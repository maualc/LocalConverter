param([string]$Output = (Join-Path $PSScriptRoot '..\artifacts\stage\shell'))
$ErrorActionPreference = 'Stop'
$version = (Get-Content (Join-Path $PSScriptRoot '..\packaging\version.txt') -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid package version.' }
$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path $vswhere)) { throw 'Visual Studio Build Tools is not installed.' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'The Visual Studio Build Tools C++ workload is missing.' }
& (Join-Path $installation 'Common7\Tools\Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64
New-Item -ItemType Directory -Force $Output | Out-Null
$source = Join-Path $PSScriptRoot '..\src\LocalConverter.Shell\ShellCommand.cpp'
$dll = Join-Path $Output "LocalConverter.Shell.$version.dll"
& cl.exe /nologo /utf-8 /std:c++17 /EHsc /MT /W4 /LD /DUNICODE /D_UNICODE $source shell32.lib advapi32.lib /link "/OUT:$dll" /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE /EXPORT:DllRegisterServer,PRIVATE /EXPORT:DllUnregisterServer,PRIVATE
if ($LASTEXITCODE -ne 0) { throw 'Could not compile the File Explorer extension.' }
