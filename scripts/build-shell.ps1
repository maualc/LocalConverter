param([string]$Output = (Join-Path $PSScriptRoot '..\artifacts\stage\shell'))
$ErrorActionPreference = 'Stop'
$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path $vswhere)) { throw 'Visual Studio Build Tools no está instalado.' }
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$installation) { throw 'Falta la carga de trabajo C++ de Visual Studio Build Tools.' }
& (Join-Path $installation 'Common7\Tools\Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64
New-Item -ItemType Directory -Force $Output | Out-Null
$source = Join-Path $PSScriptRoot '..\src\LocalConverter.Shell\ShellCommand.cpp'
$dll = Join-Path $Output 'LocalConverter.Shell.dll'
& cl.exe /nologo /utf-8 /std:c++17 /EHsc /MT /W4 /LD /DUNICODE /D_UNICODE $source shell32.lib advapi32.lib /link "/OUT:$dll" /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE /EXPORT:DllRegisterServer,PRIVATE /EXPORT:DllUnregisterServer,PRIVATE
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar la extensión del Explorador.' }
