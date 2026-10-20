$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$dotnet = if (Get-Command dotnet -ErrorAction SilentlyContinue) { (Get-Command dotnet).Source } else { Join-Path $env:LOCALAPPDATA 'LocalConverterSdk\dotnet\dotnet.exe' }
if (!(Test-Path $dotnet)) { throw 'Install the .NET 10 SDK to build LocalConverter.' }
$stage = Join-Path $root 'artifacts\stage'
New-Item -ItemType Directory -Force $stage | Out-Null
Remove-Item -LiteralPath (Join-Path $stage 'LocalConverter.Identity.msix') -ErrorAction SilentlyContinue
Remove-Item -LiteralPath (Join-Path $stage 'LocalConverter.Development.cer') -ErrorAction SilentlyContinue
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:MSBUILDDISABLENODEREUSE = '1'
& $dotnet publish (Join-Path $root 'src\LocalConverter.App\LocalConverter.App.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -m:1 -nodeReuse:false -o $stage
if ($LASTEXITCODE -ne 0) { throw 'App publish failed.' }
$shellStage = Join-Path $stage 'shell'
if (Test-Path -LiteralPath $shellStage) {
    Get-ChildItem -LiteralPath $shellStage -Filter 'LocalConverter.Shell.*.dll' -File |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force }
}
& (Join-Path $PSScriptRoot 'build-shell.ps1') -Output (Join-Path $stage 'shell')
& (Join-Path $PSScriptRoot 'prepare-engine.ps1') -Stage $stage
& (Join-Path $PSScriptRoot 'prepare-media-engine.ps1') -Stage $stage
& (Join-Path $PSScriptRoot 'prepare-pdf-engine.ps1') -Stage $stage
& (Join-Path $PSScriptRoot 'prepare-ocr-engine.ps1') -Stage $stage
Copy-Item (Join-Path $root 'packaging\THIRD-PARTY-NOTICES.txt') $stage -Force
$iscc = 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe'
if (!(Test-Path $iscc)) { $iscc = 'C:\Program Files\Inno Setup 6\ISCC.exe' }
if (!(Test-Path $iscc)) { $iscc = Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe' }
if (!(Test-Path $iscc)) { throw 'Install Inno Setup 6 to build the installer.' }
$log = Join-Path $root 'artifacts\inno-build.log'
& $iscc (Join-Path $root 'packaging\LocalConverter.iss') *> $log
if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
Get-Content $log -Tail 8
