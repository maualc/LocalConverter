$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dll = Join-Path $root 'artifacts\stage\shell\LocalConverter.Shell.dll'
if (!(Test-Path $dll)) { throw 'Compila primero la extensión con scripts/build-shell.ps1.' }
$vswhere = 'C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe'
$installation = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
& (Join-Path $installation 'Common7\Tools\Launch-VsDevShell.ps1') -SkipAutomaticLocation -Arch amd64 -HostArch amd64
$exe = Join-Path $root 'artifacts\ShellSmoke.exe'
& cl.exe /nologo /utf-8 /std:c++17 /EHsc /MT (Join-Path $root 'tests\ShellSmoke.cpp') shell32.lib ole32.lib /link "/OUT:$exe"
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar la prueba de la extensión.' }
$sample = Join-Path $env:TEMP 'LocalConverter-prueba á.webp'
[System.IO.File]::WriteAllBytes($sample, [byte[]]@(1,2,3))
try {
    $register = Start-Process "$env:WINDIR\System32\regsvr32.exe" -ArgumentList @('/s',"`"$dll`"") -Wait -PassThru -WindowStyle Hidden
    if ($register.ExitCode -ne 0) { throw 'Falló el registro COM de prueba.' }
    & $exe $sample
    if ($LASTEXITCODE -ne 0) { throw "La prueba COM falló: $LASTEXITCODE" }
}
finally {
    Start-Process "$env:WINDIR\System32\regsvr32.exe" -ArgumentList @('/u','/s',"`"$dll`"") -Wait -WindowStyle Hidden | Out-Null
    Remove-Item $sample -ErrorAction SilentlyContinue
}
