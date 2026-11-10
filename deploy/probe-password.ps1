# Determines how a password can be handed to 7z.exe WITHOUT putting it in the process argument list.
# Uses only files created inside deploy/.cache.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$engine = Join-Path $root 'publish\7z.exe'
if (-not (Test-Path -LiteralPath $engine)) { throw '7z.exe is missing from publish.' }

$work = Join-Path $PSScriptRoot ('.cache\engine-pwd-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $work 'input') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $work 'input\secret.txt'), 'classified payload', [Text.UTF8Encoding]::new($false))
$password = 'Probe!Pass123'

Push-Location -LiteralPath $work
try {
    $enc = Join-Path $work 'enc.zip'
    & $engine a '-tzip' $enc 'input' ("-p" + $password) '-y' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'encrypted archive creation failed' }

    # Case 1: password supplied on the argument list (current implementation).
    $outArg = Join-Path $work 'out-arg'
    $logArg = & $engine x $enc ('-o' + $outArg) ("-p" + $password) '-y' '-sccUTF-8' 2>&1
    $codeArg = $LASTEXITCODE
    $fileArg = Test-Path -LiteralPath (Join-Path $outArg 'input\secret.txt')

    # Case 2: '-p' with no value, password supplied on standard input.
    $outIn = Join-Path $work 'out-stdin'
    $psi = [Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $engine
    $psi.Arguments = 'x "' + $enc + '" "-o' + $outIn + '" -p -y -sccUTF-8'
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [Text.Encoding]::UTF8
    $proc = [Diagnostics.Process]::Start($psi)
    $proc.StandardInput.WriteLine($password)
    $proc.StandardInput.Close()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $proc.StandardError.ReadToEnd()
    $proc.WaitForExit()
    $codeIn = $proc.ExitCode
    $fileIn = Test-Path -LiteralPath (Join-Path $outIn 'input\secret.txt')

    # Case 3: wrong password on the argument list -> exit code and text.
    $outBad = Join-Path $work 'out-bad'
    $logBad = & $engine x $enc ('-o' + $outBad) '-pWrongPassword' '-y' '-sccUTF-8' 2>&1
    $codeBad = $LASTEXITCODE

    $report = [ordered]@{
        checked_at = (Get-Date).ToString('o')
        argument_list_exit = $codeArg
        argument_list_produced_file = $fileArg
        argument_list_log = ($logArg -join "`n")
        stdin_exit = $codeIn
        stdin_produced_file = $fileIn
        stdin_stdout = $stdout
        stdin_stderr = $stderr
        wrong_password_exit = $codeBad
        wrong_password_log = ($logBad -join "`n")
    }
    New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot 'output') -Force | Out-Null
    [IO.File]::WriteAllText(
        (Join-Path $PSScriptRoot 'output\engine-password-probe.json'),
        ($report | ConvertTo-Json -Depth 6),
        [Text.UTF8Encoding]::new($false))
} finally {
    Pop-Location
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
Write-Output 'PASSWORD_PROBE_WRITTEN=deploy/output/engine-password-probe.json'
