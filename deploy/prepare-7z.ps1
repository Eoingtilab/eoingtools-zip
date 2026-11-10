# Prepare the unmodified 7-Zip engine locally. Never run the 7-Zip installer.
[CmdletBinding()]
param([string]$SourceInstaller)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version = '26.06'
$installerName = '7z2606-x64.exe'
$installerHash = '9b697f65ecc2d9b0152f5ee96d72dde522a7827690349d9307935dacf40f42ec'
$sourceName = '7z2606-src.tar.xz'
$sourceHash = 'a4e374c8f864f51df48c2cfd0e1413ec3b2ea030deae852d6a655402ebb61ac4'
$baseUrl = 'https://github.com/ip7z/7zip/releases/download/26.06/'
$cache = Join-Path $PSScriptRoot '.cache\7zip-26.06'
$vendor = Join-Path $PSScriptRoot 'vendor\7zip\26.06\x64'
$licenses = Join-Path $vendor 'licenses\7zip'
$publish = Join-Path $root 'publish'
$tar = (Get-Command tar.exe -ErrorAction Stop).Source

function Assert-LocalPath([string]$Path) {
	$full = [IO.Path]::GetFullPath($Path)
	if (-not $full.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Output is outside the product project.' }
	$current = $full
	while ($current -and $current.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) {
		if (Test-Path -LiteralPath $current) {
			$item = Get-Item -LiteralPath $current -Force
			if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw ('Refusing redirected output: ' + $current) }
		}
		if ($current -eq $root) { break }
		$current = [IO.Path]::GetDirectoryName($current)
	}
}
function Test-Digest([string]$Path, [string]$Expected) {
	return (Test-Path -LiteralPath $Path -PathType Leaf) -and ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $Expected)
}
function Get-VerifiedFile([string]$Name, [string]$Hash, [string]$LocalSource = '') {
	$dest = Join-Path $cache $Name
	Assert-LocalPath $dest
	if (Test-Digest $dest $Hash) { return $dest }
	$part = $dest + '.' + [Guid]::NewGuid().ToString('N') + '.part'
	if ($LocalSource) {
		if (-not (Test-Digest $LocalSource $Hash)) { throw ('Official SHA-256 mismatch: ' + $Name) }
		Copy-Item -LiteralPath $LocalSource -Destination $part
	} else {
		Invoke-WebRequest -UseBasicParsing -Uri ($baseUrl + $Name) -OutFile $part -TimeoutSec 90
	}
	if (-not (Test-Digest $part $Hash)) { throw ('Downloaded SHA-256 mismatch; nothing executed: ' + $Name) }
	Move-Item -LiteralPath $part -Destination $dest -Force
	return $dest
}
foreach ($dir in @($cache, $vendor, $licenses, $publish)) {
	Assert-LocalPath $dir
	New-Item -ItemType Directory -Path $dir -Force | Out-Null
}
$installer = Get-VerifiedFile $installerName $installerHash $SourceInstaller
$source = Get-VerifiedFile $sourceName $sourceHash
$stage = Join-Path $cache ('extract-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
# Windows tar/libarchive reads the installer as an archive; installer code is NOT executed.
& $tar -xf $installer -C $stage '7z.exe' '7z.dll' 'License.txt' 'readme.txt'
if ($LASTEXITCODE -ne 0) { throw 'Archive payload extraction failed.' }
foreach ($name in @('7z.exe', '7z.dll')) {
	$file = Join-Path $stage $name
	$bytes = [IO.File]::ReadAllBytes($file)
	if ($bytes.Length -lt 256 -or $bytes[0] -ne 77 -or $bytes[1] -ne 90) { throw ('Invalid PE file: ' + $name) }
	$pe = [BitConverter]::ToInt32($bytes, 60)
	if ($pe -lt 0 -or ($pe + 6) -ge $bytes.Length -or [BitConverter]::ToUInt16($bytes, $pe + 4) -ne 0x8664) { throw ('Engine is not x64: ' + $name) }
	Copy-Item -LiteralPath $file -Destination (Join-Path $vendor $name) -Force
}
foreach ($name in @('License.txt', 'readme.txt')) {
	Copy-Item -LiteralPath (Join-Path $stage $name) -Destination (Join-Path $licenses $name) -Force
}
Copy-Item -LiteralPath $source -Destination (Join-Path $licenses $sourceName) -Force
$sourceNotice = @"
7-Zip $version by Igor Pavlov, unmodified upstream binaries (7z.exe and 7z.dll).
Project: https://www.7-zip.org/
Upstream binary: $baseUrl$installerName
Upstream source: $baseUrl$sourceName
Corresponding source archive is included in this directory.
License.txt contains LGPL, BSD and unRAR restrictions applicable to the bundled components.
SHA-256 values were checked against the official GitHub release asset metadata.
These binaries are called as a separate process, not statically linked into EoingZip.
No installer, shell extension, file association or system registration was executed.
"@
[IO.File]::WriteAllText((Join-Path $licenses 'SOURCE.txt'), $sourceNotice, [Text.UTF8Encoding]::new($false))
$files = @('7z.exe', '7z.dll', 'licenses\7zip\License.txt', 'licenses\7zip\readme.txt', 'licenses\7zip\SOURCE.txt', ('licenses\7zip\' + $sourceName))
$manifestFiles = foreach ($relative in $files) {
	$src = Join-Path $vendor $relative
	$dest = Join-Path $publish $relative
	Assert-LocalPath $dest
	New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($dest)) -Force | Out-Null
	Copy-Item -LiteralPath $src -Destination $dest -Force
	[ordered]@{path=$relative; sha256=(Get-FileHash -LiteralPath $src -Algorithm SHA256).Hash.ToLowerInvariant(); bytes=(Get-Item -LiteralPath $src).Length}
}
$manifest = [ordered]@{version=$version; architecture='x64'; upstream_installer_sha256=$installerHash; upstream_source_sha256=$sourceHash; system_install_performed=$false; files=@($manifestFiles)} | ConvertTo-Json -Depth 6
[IO.File]::WriteAllText((Join-Path $vendor 'engine-manifest.json'), $manifest, [Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath (Join-Path $vendor 'engine-manifest.json') -Destination (Join-Path $publish 'engine-manifest.json') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $publish 'THIRD-PARTY-NOTICES.txt') -Force
$engine = Join-Path $publish '7z.exe'
$info = & $engine i 2>&1
if ($LASTEXITCODE -ne 0) { throw 'Bundled engine could not load its matching DLL.' }
Write-Output 'ENGINE_READY=26.06/x64/7z.exe+7z.dll'
Write-Output 'OFFICIAL_INPUT_SHA256_MATCH=True'
Write-Output 'CORRESPONDING_SOURCE_AND_LICENSE_INCLUDED=True'
Write-Output 'SYSTEM_INSTALL_PERFORMED=False'
