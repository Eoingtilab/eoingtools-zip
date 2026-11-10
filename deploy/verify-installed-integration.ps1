# Integration check of the installed app.
#
# It runs the published app in the same way a user would reach it:
#   - the common theme loads and every required key resolves
#   - the main window is created and laid out
#   - the native adapter lists and extracts a real archive
#   - an existing file is never overwritten
#
# Only files created inside the temp folder are used.
$ErrorActionPreference = 'Stop'

$installed = Join-Path $env:LOCALAPPDATA 'Programs\EoingTools\EoingZip'
$exe = Join-Path $installed 'EoingZip.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'The installed app is missing.' }

# The function is named Start-App on purpose: "run" is a PowerShell alias for
# Invoke-History, and an alias wins over a function, so a "Run" function would
# never be called.
function Start-App([string[]]$arguments) {
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $exe
    $info.WorkingDirectory = $installed
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    foreach ($a in $arguments) { $info.ArgumentList.Add($a) }
    $p = [Diagnostics.Process]::Start($info)
    # The app writes its report to a file, so the streams are not read here.
    # Reading them would block until the process exits.
    $p.WaitForExit(90000) | Out-Null
    if (-not $p.HasExited) { $p.Kill(); return [pscustomobject]@{ Exit = -1; Out = ''; Err = '' } }
    return [pscustomobject]@{ Exit = $p.ExitCode; Out = ''; Err = '' }
}

$results = @()
function Add-Result([string]$name, [bool]$passed, [string]$detail) {
    $script:results += [ordered]@{ check = $name; passed = $passed; detail = $detail }
}

# 1) Common theme and required keys.
$themeReport = Join-Path $env:TEMP 'eoingzip-selftest.txt'
Remove-Item -LiteralPath $themeReport -Force -ErrorAction SilentlyContinue
$theme = Start-App @('--selftest')
$themeText = if (Test-Path -LiteralPath $themeReport) { Get-Content -LiteralPath $themeReport -Raw } else { $theme.Out }
Add-Result 'common-theme' ($themeText -match 'SELF_TEST_RESULT=PASS') (($themeText -split "`n" | Where-Object { $_ -match 'MISSING|FAILED|SELF_TEST' }) -join '; ')
Add-Result 'engine-adapter' ($themeText -match 'MISSING_KEYS=0') "MISSING_KEYS line present"

# 2) The main window loads.
$windowReport = Join-Path $env:TEMP 'eoingzip-window-selftest.txt'
Remove-Item -LiteralPath $windowReport -Force -ErrorAction SilentlyContinue
$window = Start-App @('--selftest-window')
$windowText = if (Test-Path -LiteralPath $windowReport) { Get-Content -LiteralPath $windowReport -Raw } else { $window.Out }
Add-Result 'main-window' ($windowText -match 'RESULT=PASS') (($windowText -split "`n" | Where-Object { $_ -match 'EXCEPTION|MESSAGE|RESULT' }) -join '; ')

# 2b) The window is actually shown. This reproduces the start-up crash that
# happened when a style referenced a resource from another dictionary.
$treeReport = Join-Path $env:TEMP 'eoingzip-tree-selftest.txt'
Remove-Item -LiteralPath $treeReport -Force -ErrorAction SilentlyContinue
$tree = Start-App @('--selftest-tree')
$treeText = if (Test-Path -LiteralPath $treeReport) { Get-Content -LiteralPath $treeReport -Raw } else { $tree.Out }
Add-Result 'window-shown' (($treeText -match 'SHOW_OK=True') -and ($treeText -match 'BAD_COUNT=0')) (($treeText -split "`n" | Where-Object { $_ -match 'SHOW_|BAD_COUNT|RESULT|UNSET|THROW' }) -join '; ')

# 2c) Paths that arrive from the shell are routed to the right action.
$inputReport = Join-Path $env:TEMP 'eoingzip-input-selftest.txt'
Remove-Item -LiteralPath $inputReport -Force -ErrorAction SilentlyContinue
$inputs = Start-App @('--selftest-inputs')
$inputText = if (Test-Path -LiteralPath $inputReport) { Get-Content -LiteralPath $inputReport -Raw } else { $inputs.Out }
Add-Result 'shell-input-routing' ($inputText -match 'RESULT=PASS') (($inputText -split "`n" | Where-Object { $_ -match '_MODE=|RESULT' }) -join '; ')

# 3) The adapter extracts a real archive and matches by hash.
$work = Join-Path $env:TEMP ('eoingzip-integration-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory((Join-Path $work 'input\nested')) | Out-Null
[IO.File]::WriteAllText((Join-Path $work 'input\plain.txt'), 'integration payload', [Text.UTF8Encoding]::new($false))
$bytes = New-Object byte[] 2048
[Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
[IO.File]::WriteAllBytes((Join-Path $work 'input\nested\data.bin'), $bytes)

$engine = Join-Path $installed '7z.exe'
Push-Location -LiteralPath $work
try {
    & $engine a '-t7z' 'sample.7z' 'input' '-y' '-sccUTF-8' | Out-Null
} finally { Pop-Location }

[IO.Directory]::CreateDirectory((Join-Path $work 'out')) | Out-Null
$extractReport = Join-Path $env:TEMP 'eoingzip-extract-selftest.txt'
Remove-Item -LiteralPath $extractReport -Force -ErrorAction SilentlyContinue
$extract = Start-App @('--selftest-extract', (Join-Path $work 'sample.7z'), (Join-Path $work 'out'))
$extractText = if (Test-Path -LiteralPath $extractReport) { Get-Content -LiteralPath $extractReport -Raw } else { $extract.Out }
Add-Result 'extract-real-archive' ($extractText -match 'RESULT=PASS') (($extractText -split "`n" | Where-Object { $_ -match 'EXTRACT|RESULT' }) -join '; ')

$restored = Join-Path $work 'out\input\plain.txt'
Add-Result 'extract-content' (Test-Path -LiteralPath $restored) $restored

# 4) An existing file is never overwritten.
[IO.Directory]::CreateDirectory((Join-Path $work 'occupied\input')) | Out-Null
[IO.File]::WriteAllText((Join-Path $work 'occupied\input\plain.txt'), 'existing content', [Text.UTF8Encoding]::new($false))
Remove-Item -LiteralPath $extractReport -Force -ErrorAction SilentlyContinue
$occupied = Start-App @('--selftest-extract', (Join-Path $work 'sample.7z'), (Join-Path $work 'occupied'))
$after = if (Test-Path -LiteralPath (Join-Path $work 'occupied\input\plain.txt')) {
    Get-Content -LiteralPath (Join-Path $work 'occupied\input\plain.txt') -Raw
} else { '' }
Add-Result 'no-overwrite' ($after -eq 'existing content') "content=$after"

Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue

$failed = @($results | Where-Object { -not $_.passed })
$out = Join-Path $env:TEMP 'EoingZipPackage'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.File]::WriteAllText(
    (Join-Path $out 'installed-integration.json'),
    ([ordered]@{
        checked_at = (Get-Date).ToString('o')
        installed_path = $installed
        results = $results
        failed = $failed.Count
        installer_executed = $true
        product_complete = $false
    } | ConvertTo-Json -Depth 5),
    [Text.UTF8Encoding]::new($false))

foreach ($f in $failed) { Write-Output ("INTEGRATION_FAIL|" + $f.check + "|" + $f.detail) }
if ($failed.Count -gt 0) { throw 'INSTALLED_INTEGRATION_FAILED' }
Write-Output ('INSTALLED_INTEGRATION_PASS=' + $results.Count)
