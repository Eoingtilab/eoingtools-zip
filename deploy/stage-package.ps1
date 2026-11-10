# Stages the installer sources into a folder whose name has no characters that
# are special to cmd.exe. The project folder name contains ! and % which break
# relative paths in the installer script and in batch copy commands.
#
# The project root is resolved from this script's own location so no path with
# special characters ever has to travel through a command line.
param(
    [Parameter(Mandatory = $true)][string]$StageRoot
)

$ErrorActionPreference = 'Stop'

$ProjectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Write-Output "PROJECT_ROOT=$ProjectRoot"

if (Test-Path -LiteralPath $StageRoot) {
    Remove-Item -LiteralPath $StageRoot -Recurse -Force
}

$deployStage = Join-Path $StageRoot 'deploy'
$publishStage = Join-Path $StageRoot 'publish'
[IO.Directory]::CreateDirectory($deployStage) | Out-Null
[IO.Directory]::CreateDirectory($publishStage) | Out-Null

# The installer script sits in the deploy folder and uses SourceDir=..,
# so the staged layout mirrors the project: publish/ next to deploy/.
$projectStage = $StageRoot

$deployFiles = @(
    'EoingZipSetup.iss',
    'Package.appxmanifest',
    'logo.png',
    'logo-44.png',
    'logo-71.png',
    'logo-150.png',
    'logo-310.png'
)

foreach ($name in $deployFiles) {
    $source = Join-Path (Join-Path $ProjectRoot 'deploy') $name
    if (-not (Test-Path -LiteralPath $source)) { throw "Missing staged file: $name" }
    Copy-Item -LiteralPath $source -Destination $deployStage -Force
}

$publishSource = Join-Path $ProjectRoot 'publish'
if (-not (Test-Path -LiteralPath $publishSource)) { throw 'publish folder is missing.' }

foreach ($file in Get-ChildItem -LiteralPath $publishSource -Recurse -File) {
    $relative = $file.FullName.Substring($publishSource.Length).TrimStart('\', '/')
    $target = Join-Path $publishStage $relative
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $target -Force
}

# The identity package is built before staging, so the installer can ship it.
# The installer script resolves "output\..." against the stage root.
$outputStage = Join-Path $StageRoot 'output'
[IO.Directory]::CreateDirectory($outputStage) | Out-Null
foreach ($name in @('EoingZipIdentity.msix', 'identity-package.json')) {
    $source = Join-Path (Join-Path $ProjectRoot 'deploy\output') $name
    if (-not (Test-Path -LiteralPath $source)) { throw "Missing staged file: $name" }
    Copy-Item -LiteralPath $source -Destination $outputStage -Force
}

Write-Output "STAGE_READY=$StageRoot"
