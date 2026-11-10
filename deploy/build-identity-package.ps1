# Builds and signs the sparse identity package that gives EoingZip package identity.
#
# Windows 11 only shows a context menu command in the primary menu when the app
# has package identity. The identity is granted by a sparse package that points
# at the external installation directory.
# (Microsoft docs: grant-identity-to-nonpackaged-apps,
#  integrate-packaged-app-with-file-explorer)
#
# The identity package is a real MSIX, so it is built with MakeAppx.exe and
# signed with SignTool.exe.
param()

$ErrorActionPreference = 'Stop'

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$stage = Join-Path $env:TEMP 'EoingZipPackage'
$build = Join-Path $stage 'identity'
$output = Join-Path $root 'deploy\output'
# The development certificate lives outside the staging folder.
# Staging wipes its folder, and a new certificate on every build would make
# the trusted copy in the certificate store useless.
$certDir = Join-Path $root 'deploy\.cache\identity-cert'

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

$makeAppx = Find-SdkTool 'makeappx.exe'
$signTool = Find-SdkTool 'signtool.exe'
if (-not $makeAppx) { throw 'MakeAppx.exe was not found in the Windows SDK.' }
if (-not $signTool) { throw 'SignTool.exe was not found in the Windows SDK.' }

# The identity package contains the manifest, the command DLL and the logos.
# The rest of the app stays outside the package and is referenced by external
# location.
if (Test-Path -LiteralPath $build) { Remove-Item -LiteralPath $build -Recurse -Force }
[IO.Directory]::CreateDirectory($build) | Out-Null

# MakeAppx requires the manifest to be named exactly AppxManifest.xml.
Copy-Item -LiteralPath (Join-Path $root 'deploy\Package.appxmanifest') -Destination (Join-Path $build 'AppxManifest.xml') -Force
Copy-Item -LiteralPath (Join-Path $root 'publish\EoingZipShellExt.dll') -Destination $build -Force
Copy-Item -LiteralPath (Join-Path $root 'publish\7z.dll') -Destination $build -Force
foreach ($logo in @('logo.png', 'logo-44.png', 'logo-71.png', 'logo-150.png', 'logo-310.png')) {
    $source = Join-Path $root "deploy\$logo"
    if (Test-Path -LiteralPath $source) { Copy-Item -LiteralPath $source -Destination $build -Force }
}

[IO.Directory]::CreateDirectory($output) | Out-Null
$msix = Join-Path $output 'EoingZipIdentity.msix'

if (Test-Path -LiteralPath $msix) { Remove-Item -LiteralPath $msix -Force }

& $makeAppx pack /o /d $build /nv /p $msix
if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed with exit $LASTEXITCODE" }
Write-Output "MSIX_BUILT=$msix"

# Development signing certificate. A production deployment needs a certificate
# that is trusted on the target machines; see the release notes.
[IO.Directory]::CreateDirectory($certDir) | Out-Null
$pfx = Join-Path $certDir 'EoingZipDev.pfx'
$cer = Join-Path $certDir 'EoingZipDev.cer'

# The certificate chain is created once and then reused, so the copy that is
# trusted in the certificate store keeps matching the signature.
& pwsh -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'build-identity-certificate.ps1')

# The signing step lives in its own script because signtool can block on an
# interactive prompt when it is started through the PowerShell call operator
# in an unattended build.
& pwsh -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'sign-identity-package.ps1')
