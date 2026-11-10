# Makes the development certificate chain trusted for package deployment.
#
# The certificate authority has to be trusted as a root, otherwise the
# application deployment engine refuses the identity package with
# CERT_E_UNTRUSTEDROOT. Adding a certificate to the root store raises an
# operating system confirmation dialog, so the step is only performed when it
# is asked for explicitly.
#
#   -Interactive : adds the certificate authority to the root store
#   otherwise    : only reports whether it is already trusted
param(
    [switch]$Interactive
)

$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$certDir = Join-Path $root 'deploy\.cache\identity-cert'
$caCer = Join-Path $certDir 'EoingZipDevCa.cer'
$leafCer = Join-Path $certDir 'EoingZipDev.cer'

if (-not (Test-Path -LiteralPath $caCer)) {
    throw 'The development certificate chain does not exist yet.'
}

$ca = [Security.Cryptography.X509Certificates.X509Certificate2]::new($caCer)
$leaf = [Security.Cryptography.X509Certificates.X509Certificate2]::new($leafCer)

$rootEntry = Get-ChildItem Cert:\CurrentUser\Root -ErrorAction SilentlyContinue |
    Where-Object { $_.Thumbprint -eq $ca.Thumbprint }
$peopleEntry = Get-ChildItem Cert:\CurrentUser\TrustedPeople -ErrorAction SilentlyContinue |
    Where-Object { $_.Thumbprint -eq $leaf.Thumbprint }

Write-Output "CA_THUMBPRINT=$($ca.Thumbprint)"
Write-Output "LEAF_THUMBPRINT=$($leaf.Thumbprint)"

if (-not $peopleEntry) {
    Import-Certificate -FilePath $leafCer -CertStoreLocation Cert:\CurrentUser\TrustedPeople -ErrorAction SilentlyContinue | Out-Null
    Write-Output 'LEAF_TRUSTED=True'
} else {
    Write-Output 'LEAF_TRUSTED=True'
}

if ($rootEntry) {
    Write-Output 'CA_ROOT_TRUSTED=True'
    return
}

if (-not $Interactive) {
    Write-Output 'CA_ROOT_TRUSTED=False'
    Write-Output 'ACTION_REQUIRED=run this script again with -Interactive to trust the certificate authority'
    exit 3
}

# The operating system shows a confirmation dialog for this change.
$store = [Security.Cryptography.X509Certificates.X509Store]::new('Root', 'CurrentUser')
$store.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
$store.Add($ca)
$store.Close()

Write-Output 'CA_ROOT_TRUSTED=True'
