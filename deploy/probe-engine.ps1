# Captures the real 7z.exe -slt listing shape and password handling into a JSON file.
# Uses only files created inside deploy/.cache. Never touches user archives.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$engine = Join-Path $root 'publish\7z.exe'
if (-not (Test-Path -LiteralPath $engine)) { throw '7z.exe is missing from publish.' }

$work = Join-Path $PSScriptRoot ('.cache\engine-probe-' + [Guid]::NewGuid().ToString('N'))
$inputDir = Join-Path $work 'input'
New-Item -ItemType Directory -Path (Join-Path $inputDir 'nested') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $inputDir 'plain.txt'), 'probe', [Text.UTF8Encoding]::new($false))
$unicodeName = ([string][char]0xD55C) + ([char]0xAE00) + ' sample.txt'
[IO.File]::WriteAllText((Join-Path $inputDir $unicodeName), 'unicode', [Text.UTF8Encoding]::new($false))
[IO.File]::WriteAllText((Join-Path $inputDir 'nested\child.txt'), 'child', [Text.UTF8Encoding]::new($false))

Push-Location -LiteralPath $work
try {
    $zip = Join-Path $work 'probe.zip'
    & $engine a '-tzip' $zip 'input' '-y' '-sccUTF-8' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'probe archive creation failed' }

    $slt = (& $engine l '-slt' $zip '-sccUTF-8' 2>&1) -join "`n"

    # Directory detection: compare the -slt attributes line against the plain list output.
    $plain = (& $engine l $zip '-sccUTF-8' 2>&1) -join "`n"

    # Encrypted archive: create with -p, then list without a password to observe the failure text.
    $enc = Join-Path $work 'encrypted.zip'
    & $engine a '-tzip' $enc 'input' '-pProbePass123' '-y' '-sccUTF-8' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'encrypted archive creation failed' }

    $encListNoPwd = (& $engine l '-slt' $enc '-sccUTF-8' 2>&1) -join "`n"
    $encListNoPwdCode = $LASTEXITCODE
    $encListWithPwd = (& $engine l '-slt' $enc '-pProbePass123' '-sccUTF-8' 2>&1) -join "`n"
    $encListWithPwdCode = $LASTEXITCODE

    # Does -p read from stdin when no value follows? Test -p with no argument.
    $stdinProbe = & $engine l '-slt' $enc '-p' '-sccUTF-8' 2>&1 | Out-String
    $stdinProbeCode = $LASTEXITCODE

    # Integrity test text on a corrupted archive.
    $bad = Join-Path $work 'corrupt.zip'
    [IO.File]::WriteAllBytes($bad, [byte[]]@(0x50, 0x4B, 0x03, 0x04, 0x00, 0x00))
    $badTest = (& $engine t $bad '-sccUTF-8' 2>&1) -join "`n"
    $badTestCode = $LASTEXITCODE

    $report = [ordered]@{
        checked_at = (Get-Date).ToString('o')
        slt_output = $slt
        plain_output = $plain
        encrypted_list_without_password_exit = $encListNoPwdCode
        encrypted_list_without_password_output = $encListNoPwd
        encrypted_list_with_password_exit = $encListWithPwdCode
        encrypted_list_with_password_output = $encListWithPwd
        password_prompt_without_value_exit = $stdinProbeCode
        password_prompt_without_value_output = $stdinProbe
        corrupt_test_exit = $badTestCode
        corrupt_test_output = $badTest
    }
    New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot 'output') -Force | Out-Null
    [IO.File]::WriteAllText(
        (Join-Path $PSScriptRoot 'output\engine-probe.json'),
        ($report | ConvertTo-Json -Depth 6),
        [Text.UTF8Encoding]::new($false))
} finally {
    Pop-Location
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Output 'ENGINE_PROBE_WRITTEN=deploy/output/engine-probe.json'
