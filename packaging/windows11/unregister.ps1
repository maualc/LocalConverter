param([Parameter(Mandatory)][string]$InstallPath)
$ErrorActionPreference = 'Stop'
$package = Get-AppxPackage -Name LocalConverter.Personal -ErrorAction SilentlyContinue
if ($package) { Remove-AppxPackage -Package $package.PackageFullName }
$certificateFile = Join-Path $InstallPath 'LocalConverter.Development.cer'
if (Test-Path $certificateFile) {
    $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($certificateFile)
    $trusted = Join-Path 'Cert:\LocalMachine\TrustedPeople' $certificate.Thumbprint
    if (Test-Path $trusted) {
        $helper = Join-Path $InstallPath 'packaging\remove-development-certificate.ps1'
        $powershell = "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe"
        $arguments = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$helper`"", '-CertificateFile', "`"$certificateFile`"")
        $result = Start-Process -FilePath $powershell -ArgumentList $arguments -Verb RunAs -WindowStyle Hidden -Wait -PassThru
        if ($result.ExitCode -ne 0) { throw 'Could not remove the development certificate.' }
    }
}
