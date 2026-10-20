param([Parameter(Mandatory)][string]$CertificateFile)
$ErrorActionPreference = 'Stop'
$cert = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new($CertificateFile)
$trusted = Join-Path 'Cert:\LocalMachine\TrustedPeople' $cert.Thumbprint
if (Test-Path $trusted) { Remove-Item $trusted }
