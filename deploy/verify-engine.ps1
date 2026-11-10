# Tests only files generated inside deploy/.cache; never uses user archives.
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$publish = Join-Path $root 'publish'
$engine = Join-Path $publish '7z.exe'
$manifest = Get-Content -LiteralPath (Join-Path $publish 'engine-manifest.json') -Raw | ConvertFrom-Json
foreach ($entry in $manifest.files) {
	$file = Join-Path $publish $entry.path
	if (-not (Test-Path -LiteralPath $file) -or (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $entry.sha256) { throw ('Bundle digest mismatch: ' + $entry.path) }
}
$work = Join-Path $PSScriptRoot ('.cache\engine-smoke-' + [Guid]::NewGuid().ToString('N'))
$inputDir = Join-Path $work 'input'
New-Item -ItemType Directory -Path (Join-Path $inputDir 'nested') -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $inputDir 'plain.txt'), 'EoingZip engine packaging test', [Text.UTF8Encoding]::new($false))
$unicodeName = ([string][char]0xD55C) + ([char]0xAE00) + ' sample.txt'
[IO.File]::WriteAllText((Join-Path $inputDir $unicodeName), $unicodeName, [Text.UTF8Encoding]::new($false))
$bytes = New-Object byte[] 4096
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
[IO.File]::WriteAllBytes((Join-Path $inputDir 'nested\data.bin'), $bytes)
New-Item -ItemType Directory -Path (Join-Path $PSScriptRoot 'output') -Force | Out-Null
$results = @()
Push-Location -LiteralPath $work
try {
	foreach ($format in @('zip','7z')) {
		$archive = Join-Path $work ('sample.' + $format)
		$outDir = Join-Path $work ('extracted-' + $format)
		$log = & $engine a ('-t' + $format) $archive 'input' '-y' '-sccUTF-8' 2>&1
		if ($LASTEXITCODE -ne 0) { throw ('Create failed: ' + $format + ' ' + ($log -join ' ')) }
		$log = & $engine t $archive '-sccUTF-8' 2>&1
		if ($LASTEXITCODE -ne 0) { throw ('Integrity test failed: ' + $format) }
		$log = & $engine x $archive ('-o' + $outDir) '-aos' '-y' '-sccUTF-8' 2>&1
		if ($LASTEXITCODE -ne 0) { throw ('Extract failed: ' + $format) }
		$originals = @(Get-ChildItem -LiteralPath $inputDir -Recurse -File)
		$actual = @(Get-ChildItem -LiteralPath (Join-Path $outDir 'input') -Recurse -File)
		if ($originals.Count -ne $actual.Count) { throw ('File count mismatch: ' + $format) }
		foreach ($file in $originals) {
			$relative = $file.FullName.Substring($inputDir.Length + 1)
			$restored = Join-Path (Join-Path $outDir 'input') $relative
			if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $restored).Hash) { throw ('Content mismatch: ' + $relative) }
		}
		$results += [ordered]@{format=$format; created=$true; integrity_pass=$true; extracted=$true; files=$originals.Count; hashes_match=$true}
	}
} finally { Pop-Location }

# The product's own engine path (native adapter) is verified through the app.
$app = Join-Path $publish 'EoingZip.exe'
$appSelftest = $false
if (Test-Path -LiteralPath $app) {
	$report = Join-Path $PSScriptRoot 'output\app-engine-selftest.txt'
	& $app '--selftest-engine' | Out-Null
	if (Test-Path -LiteralPath $report) {
		$content = Get-Content -LiteralPath $report -Raw
		$appSelftest = $content -match 'RESULT=PASS'
	}
}

$report = [ordered]@{checked_at=(Get-Date).ToString('o'); engine_version=$manifest.version; input_digests_match=$true; results=$results; application_engine_selftest_pass=$appSelftest; application_ui_tested=$false; installer_executed=$false; system_7zip_installed=$false}
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'output\engine-verification.json'), ($report|ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false))
Write-Output ('ENGINE_TEST_PASS=ZIP+7z create/test/extract; 3 files each; SHA-256 identical; APP_ENGINE_SELFTEST=' + $appSelftest)
Write-Output 'APPLICATION_FULL_VALIDATION=False'
