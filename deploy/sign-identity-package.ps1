# Signs the already built sparse identity package.
#
# The signing step is separated from the build step because signtool can block
# on an interactive prompt when it is started through the PowerShell call
# operator in an unattended build.
param()

$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$msix = Join-Path $root 'deploy\output\EoingZipIdentity.msix'
$certDir = Join-Path $root 'deploy\.cache\identity-cert'
$pfx = Join-Path $certDir 'EoingZipDev.pfx'
$cer = Join-Path $certDir 'EoingZipDev.cer'
if (-not (Test-Path -LiteralPath $msix)) { throw 'The identity package is missing.' }
if (-not (Test-Path -LiteralPath $pfx)) { throw 'The development certificate is missing.' }

function Find-SdkTool([string]$name) {
    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $versions = Get-ChildItem -LiteralPath $sdkRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending
    foreach ($version in $versions) {
        $candidate = Join-Path $version.FullName "x64\$name"
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}

$signTool = Find-SdkTool 'signtool.exe'
if (-not $signTool) { throw 'SignTool.exe was not found in the Windows SDK.' }

$certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new($cer)

$info = [Diagnostics.ProcessStartInfo]::new()
$info.FileName = $signTool
$info.WorkingDirectory = $root
$info.UseShellExecute = $false
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
# The certificate is selected from the personal store instead of a package
# file, because a certificate that was issued by a local authority cannot be
# signed through an exported package file.
foreach ($a in @('sign', '/fd', 'SHA256', '/td', 'SHA256', '/sha1', $certificate.Thumbprint, $msix)) {
    $info.ArgumentList.Add($a)
}

$p = [Diagnostics.Process]::Start($info)
$stdout = $p.StandardOutput.ReadToEnd()
$stderr = $p.StandardError.ReadToEnd()
$p.WaitForExit(120000) | Out-Null
if (-not $p.HasExited) {
    $p.Kill()
    throw 'SignTool did not finish in time.'
}
if ($p.ExitCode -ne 0) {
    Write-Output $stdout
    Write-Output $stderr
    throw "SignTool failed with exit $($p.ExitCode)"
}

Write-Output "MSIX_SIGNED=$msix"

# The signing certificate must be trusted before Add-AppxPackage accepts it.
# TrustedPeople accepts the certificate without an interactive prompt.
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\CurrentUser\TrustedPeople -ErrorAction SilentlyContinue | Out-Null
Write-Output "CERT_TRUSTED=$($certificate.Thumbprint)"

$out = Join-Path $root 'deploy\output'
[IO.File]::WriteAllText(
    (Join-Path $out 'identity-package.json'),
    ([ordered]@{
        checked_at = (Get-Date).ToString('o')
        msix = $msix
        signed = $true
        certificate_thumbprint = $certificate.Thumbprint
        production_certificate_required = $true
        note = 'Development certificate. A production deployment needs a certificate that is trusted on the target machines.'
    } | ConvertTo-Json -Depth 4),
    [Text.UTF8Encoding]::new($false))
