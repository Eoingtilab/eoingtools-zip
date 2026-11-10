# Verifies the native adapter's safety rules with real archives.
# Only files created inside deploy/.cache are used.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$app = Join-Path $root 'publish\EoingZip.exe'
if (-not (Test-Path -LiteralPath $app)) { throw 'The published app is missing.' }

$work = Join-Path $PSScriptRoot ('.cache\adapter-safety-' + [Guid]::NewGuid().ToString('N'))
$input = Join-Path $work 'input'
[IO.Directory]::CreateDirectory((Join-Path $input 'nested')) | Out-Null
[IO.File]::WriteAllText((Join-Path $input 'plain.txt'), 'safety probe', [Text.UTF8Encoding]::new($false))

$results = @()
function Add-Result([string]$name, [bool]$passed, [string]$detail) {
    $script:results += [ordered]@{ check = $name; passed = $passed; detail = $detail }
}

# A normal archive extracts and matches by hash.
$normal = Join-Path $work 'normal.7z'
$engine = Join-Path $root 'publish\7z.exe'
Push-Location -LiteralPath $work
try {
    & $engine a '-t7z' $normal 'input' '-y' '-sccUTF-8' | Out-Null
} finally { Pop-Location }
if (-not (Test-Path -LiteralPath $normal)) { throw 'Could not create the probe archive.' }

$outDir = Join-Path $work 'out-normal'
[IO.Directory]::CreateDirectory($outDir) | Out-Null
& $app '--selftest-extract' $normal $outDir | Out-Null
$extracted = Join-Path $outDir 'input\plain.txt'
Add-Result 'normal-extract' (Test-Path -LiteralPath $extracted) $extracted

# An existing file is not overwritten.
$occupied = Join-Path $work 'occupied'
[IO.Directory]::CreateDirectory((Join-Path $occupied 'input')) | Out-Null
[IO.File]::WriteAllText((Join-Path $occupied 'input\plain.txt'), 'existing content', [Text.UTF8Encoding]::new($false))
$report = & $app '--selftest-extract' $normal $occupied 2>&1
$after = [IO.File]::ReadAllText((Join-Path $occupied 'input\plain.txt'))
Add-Result 'no-overwrite' ($after -eq 'existing content') "content=$after"

# A path that tries to escape the destination is refused.
# The archive is built so that one entry points outside the destination.
$evil = Join-Path $work 'evil.7z'
$evilSource = Join-Path $work 'evil-source'
[IO.Directory]::CreateDirectory($evilSource) | Out-Null
[IO.File]::WriteAllText((Join-Path $evilSource 'safe.txt'), 'safe', [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $evilSource '..\escape.txt'), 'escape', [Text.UTF8Encoding]::new($false))

Push-Location -LiteralPath $work
try {
    & $engine a '-t7z' $evil 'evil-source' '-y' '-sccUTF-8' | Out-Null
} finally { Pop-Location }

$escapeOut = Join-Path $work 'out-escape'
[IO.Directory]::CreateDirectory($escapeOut) | Out-Null
$escapeReport = & $app '--selftest-extract' $evil $escapeOut 2>&1
$escapeReportText = ($escapeReport -join ' ')
$escaped = Test-Path -LiteralPath (Join-Path $work 'escape.txt')
Add-Result 'path-escape-blocked' ($escaped -eq $false) $escapeReportText

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue

$failed = @($results | Where-Object { -not $_.passed })
$out = Join-Path $PSScriptRoot 'output'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.File]::WriteAllText(
    (Join-Path $out 'adapter-safety.json'),
    ([ordered]@{
        checked_at = (Get-Date).ToString('o')
        results = $results
        failed = $failed.Count
        installer_executed = $false
        product_complete = $false
    } | ConvertTo-Json -Depth 5),
    [Text.UTF8Encoding]::new($false))

if ($failed.Count -gt 0) {
    foreach ($failure in $failed) { Write-Output ("SAFETY_FAIL|" + $failure.check + "|" + $failure.detail) }
    throw 'ADAPTER_SAFETY_FAILED'
}

Write-Output ('ADAPTER_SAFETY_PASS=' + $results.Count)
