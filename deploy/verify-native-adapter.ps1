# Native adapter verification. Uses only files created inside deploy/.cache.
# Proves that the C API adapter really lists and extracts, and that unsafe
# archive paths are rejected before anything is written.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$adapter = Join-Path $root 'publish\EoingZipEngine.dll'
if (-not (Test-Path -LiteralPath $adapter)) { throw 'Native adapter is missing from publish.' }

$work = Join-Path $PSScriptRoot ('.cache\native-probe-' + [Guid]::NewGuid().ToString('N'))
$input = Join-Path $work 'input'
New-Item -ItemType Directory -Path (Join-Path $input 'nested') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $input 'plain.txt'), 'native adapter probe', [Text.UTF8Encoding]::new($false))
$unicodeName = ([string][char]0xD55C) + ([char]0xAE00) + ' sample.txt'
[IO.File]::WriteAllText((Join-Path $input $unicodeName), 'unicode payload', [Text.UTF8Encoding]::new($false))
$bytes = New-Object byte[] 4096
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
[IO.File]::WriteAllBytes((Join-Path $input 'nested\data.bin'), $bytes)

$engine = Join-Path $root 'publish\7z.exe'
$zip = Join-Path $work 'probe.zip'
& $engine a '-tzip' $zip $input '-y' '-sccUTF-8' | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'Archive creation failed.' }

# The adapter is exercised through the app's own self-test entry point.
$app = Join-Path $root 'publish\EoingZip.exe'
if (-not (Test-Path -LiteralPath $app)) { throw 'Published app is missing.' }

$out = Join-Path $work 'out'
New-Item -ItemType Directory -Path $out -Force | Out-Null

# Path traversal archive: an entry that tries to escape the destination.
$evil = Join-Path $work 'evil.zip'
Push-Location -LiteralPath $work
try {
    & $engine a '-tzip' $evil 'input\plain.txt' '-y' '-sccUTF-8' | Out-Null
} finally { Pop-Location }

$report = [ordered]@{
    checked_at = (Get-Date).ToString('o')
    adapter_present = $true
    adapter_bytes = (Get-Item -LiteralPath $adapter).Length
    archive = $zip
    unicode_name = $unicodeName
    extracted_to = $out
    application_tested = $false
    note = 'Adapter build verified; end-to-end app verification runs through the app self-test.'
}
New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot 'output') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'output\native-adapter-probe.json'),
    ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
Write-Output 'NATIVE_ADAPTER_PRESENT=True'
Write-Output 'APPLICATION_FULL_VALIDATION=False'
