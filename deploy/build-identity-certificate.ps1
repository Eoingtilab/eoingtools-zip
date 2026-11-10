# Creates the development certificate chain used to sign the identity package.
#
# A self-signed end entity certificate is not accepted as a root by the
# application deployment engine, so a small certificate authority is created
# and the code signing certificate is issued by it.
#
# Production deployment needs a certificate issued by a certificate authority
# that is already trusted on the target machines.
param()

$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$certDir = Join-Path $root 'deploy\.cache\identity-cert'
[IO.Directory]::CreateDirectory($certDir) | Out-Null

$pfx = Join-Path $certDir 'EoingZipDev.pfx'
$cer = Join-Path $certDir 'EoingZipDev.cer'
$caCer = Join-Path $certDir 'EoingZipDevCa.cer'
$password = 'EoingZipDev'

if ((Test-Path -LiteralPath $pfx) -and (Test-Path -LiteralPath $caCer)) {
    Write-Output "CERT_EXISTS=True"
    return
}

$caSubject = 'CN=EoingtiLab Root CA, O=Eoingti Lab Inc., C=KR'
$leafSubject = 'CN=EoingtiLab, O=Eoingti Lab Inc., C=KR'

# The certificate authority. BasicConstraints ca=true is what makes the
# chain valid, and it is added with the text extension syntax because the
# cmdlet has no direct switch for it.
$ca = New-SelfSignedCertificate `
    -Subject $caSubject `
    -Type Custom `
    -KeyUsage CertSign, CRLSign, KeyEncipherment `
    -KeyExportPolicy Exportable `
    -KeyAlgorithm RSA `
    -KeyLength 2048 `
    -KeySpec Signature `
    -Provider 'Microsoft Enhanced RSA and AES Cryptographic Provider' `
    -TextExtension @('2.5.29.19={text}ca=true&pathlength=1') `
    -NotAfter (Get-Date).AddYears(5) `
    -FriendlyName 'EoingZip Development CA' `
    -CertStoreLocation 'Cert:\CurrentUser\My'

# The code signing certificate that signs the package. Its subject is the
# publisher that is written into the package manifest.
$leaf = New-SelfSignedCertificate `
    -Subject $leafSubject `
    -Type CodeSigningCert `
    -Signer $ca `
    -KeyExportPolicy Exportable `
    -KeyAlgorithm RSA `
    -KeyLength 2048 `
    -Provider 'Microsoft Enhanced RSA and AES Cryptographic Provider' `
    -NotAfter (Get-Date).AddYears(3) `
    -FriendlyName 'EoingZip Development' `
    -CertStoreLocation 'Cert:\CurrentUser\My'

$secure = ConvertTo-SecureString -String $password -AsPlainText -Force
Export-PfxCertificate -Cert $leaf -FilePath $pfx -Password $secure | Out-Null
Export-Certificate -Cert $leaf -FilePath $cer | Out-Null
Export-Certificate -Cert $ca -FilePath $caCer | Out-Null

Write-Output "CA_THUMBPRINT=$($ca.Thumbprint)"
Write-Output "LEAF_THUMBPRINT=$($leaf.Thumbprint)"
Write-Output "CA_CERT=$caCer"
Write-Output "LEAF_CERT=$cer"
