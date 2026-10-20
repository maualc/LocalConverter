$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { (Get-Command dotnet).Source } else { Join-Path $env:LOCALAPPDATA 'LocalConverterSdk\dotnet\dotnet.exe' }
if (!(Test-Path $dotnet)) { throw 'Instala .NET 10 SDK para compilar LocalConverter.' }
$stage = Join-Path $root 'artifacts\stage'
New-Item -ItemType Directory -Force $stage | Out-Null
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
& $dotnet publish (Join-Path $root 'src\LocalConverter.App\LocalConverter.App.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o $stage
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación de la app.' }
& (Join-Path $PSScriptRoot 'build-shell.ps1') -Output (Join-Path $stage 'shell')
& (Join-Path $PSScriptRoot 'prepare-engine.ps1') -Stage $stage
$iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) { $iscc = 'C:\Program Files\Inno Setup 6\ISCC.exe' }
if (!(Test-Path $iscc)) { $iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe' }
if (!(Test-Path $iscc)) { throw 'Instala Inno Setup 6 para crear el instalador.' }
$log = Join-Path $root 'artifacts\inno-build.log'
& $iscc (Join-Path $root 'packaging\LocalConverter.iss') *> $log
if ($LASTEXITCODE -ne 0) { throw 'Falló la creación del instalador.' }
Get-Content $log -Tail 8
