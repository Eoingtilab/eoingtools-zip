# Runs the whole local packaging pipeline.
#
# PowerShell is used because the project folder name contains characters that
# are special to cmd.exe (! and %), which break batch argument handling.
# Every path is resolved from this script's own location.
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$deploy = Join-Path $root 'deploy'
$stage = Join-Path $env:TEMP 'EoingZipPackage'

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Output "STEP=$Name"
    & $Action
    if ($LASTEXITCODE -ne 0) { throw "Step failed: $Name (exit $LASTEXITCODE)" }
}

Invoke-Step 'packaging-policy' {
    & pwsh -NoProfile -File (Join-Path $deploy 'verify-packaging-policy.ps1') -SelfTest
}

Invoke-Step 'release-gate' {
    & pwsh -NoProfile -File (Join-Path $deploy 'verify-release-gate.ps1')
}

Invoke-Step 'engine-prepare' {
    & pwsh -NoProfile -File (Join-Path $deploy 'prepare-7z.ps1')
}

Invoke-Step 'icon-prepare' {
    & python (Join-Path $deploy 'prepare-icon.py')
}

Invoke-Step 'logo-prepare' {
    & python (Join-Path $deploy 'prepare-logo.py')
}

Invoke-Step 'native-engine' {
    & cmd /c (Join-Path $root 'native\EoingZipEngine\build-native.bat')
}

Invoke-Step 'native-shell-extension' {
    & cmd /c (Join-Path $root 'native\EoingZipShellExt\build-shell-ext.bat')
}

Invoke-Step 'publish' {
    & dotnet publish (Join-Path $root 'EoingZip\EoingZip.csproj') -c Release -r win-x64 --self-contained false -o (Join-Path $root 'publish')
}

Invoke-Step 'engine-verify' {
    & pwsh -NoProfile -File (Join-Path $deploy 'verify-engine.ps1')
}

# The sparse identity package is built and signed before staging so the
# installer can ship it. The installer registers it with external location.
Invoke-Step 'identity-package' {
    & pwsh -NoProfile -ExecutionPolicy Bypass -File (Join-Path $deploy 'build-identity-package.ps1')
}

Invoke-Step 'stage-package' {
    & pwsh -NoProfile -ExecutionPolicy Bypass -File (Join-Path $deploy 'stage-package.ps1') -StageRoot $stage
}

# Locate the installer compiler.
$iscc = $null
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe'),
    (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
    (Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'),
    (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
)
foreach ($candidate in $isccCandidates) {
    if ($candidate -and (Test-Path -LiteralPath $candidate)) { $iscc = $candidate; break }
}
if (-not $iscc) {
    $found = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($found) { $iscc = $found.Source }
}
if (-not $iscc) {
    throw 'PACKAGING_BLOCKED: Inno Setup compiler is not available in checked locations.'
}

Invoke-Step 'installer-compile' {
    Push-Location $stage
    try {
        & $iscc 'deploy\EoingZipSetup.iss'
        if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit $LASTEXITCODE" }
        $built = Join-Path $stage 'deploy\output\EoingZipSetup.exe'
        if (-not (Test-Path -LiteralPath $built)) { throw 'The installer output is missing.' }
        $target = Join-Path $deploy 'output'
        [IO.Directory]::CreateDirectory($target) | Out-Null
        Copy-Item -LiteralPath $built -Destination (Join-Path $target 'EoingZipSetup.exe') -Force
    } finally {
        Pop-Location
    }
}

Write-Output 'INSTALLER_COMPILED=deploy\output\EoingZipSetup.exe'
Write-Output 'ENGINE_INCLUDED=7z.exe+7z.dll+LICENSE+CORRESPONDING_SOURCE'
Write-Output 'SHELL_EXTENSION_INCLUDED=EoingZipShellExt.dll+Package.appxmanifest'
Write-Output 'INSTALLER_NOT_EXECUTED_AND_NOT_UPLOADED'
Write-Output 'LOCAL_TEST_PACKAGE_ONLY: .NET Desktop Runtime x64 and full product verification remain separate.'
