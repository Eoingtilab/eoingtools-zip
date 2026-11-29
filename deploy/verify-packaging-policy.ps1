# Static packaging regression checks. Does not install, alter registry, or upload.
[CmdletBinding()]
param([switch]$SelfTest)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Test-InstallerPolicy([string]$Text) {
	$errors = [Collections.Generic.List[string]]::new()
	$section = ''
	$optionalMenu = $false
	$hasRegistry = $false
	foreach ($raw in ($Text -split '\r?\n')) {
		$line = $raw.Trim()
		if ($line -match '^\[([^\]]+)\]') { $section = $Matches[1]; continue }
		if (!$line -or $line.StartsWith(';') -or $line.StartsWith('#')) { continue }
		if ($section -in @('InstallDelete','UninstallDelete') -and $line -match '(?i)Name:\s*"?\{app\}(?:"|\s*$|\\[^;]*[?*])') {
			$errors.Add('Do not delete the application directory or wildcard user contents.')
		}
		if ($section -eq 'Tasks' -and $line -match 'Name:\s*"notcontextmenu"\s*;') { $optionalMenu = $true }
		if ($section -eq 'Registry') {
			$hasRegistry = $true
			# The subkey text contains a literal '*' and backslashes, so it is
			# compared literally instead of as a regular expression.
			$ownedSubkeys = @(
				'Software\Classes\*\shell\EoingZip',
				'Software\Classes\*\shell\EoingZip\command',
				'Software\Classes\Directory\shell\EoingZip',
				'Software\Classes\Directory\shell\EoingZip\command',
				# The install path the shell extension reads to find the app.
				'Software\EoingTools\EoingZip'
			)
			$isOwned = $false
			if ($line -match 'Subkey:\s*"([^"]+)"') {
				$subkey = $Matches[1]
				$isOwned = ($ownedSubkeys -contains $subkey) -or
					($subkey -like 'Software\Classes\*\shell\EoingZip\shell\*') -or
					($subkey -like 'Software\Classes\Directory\shell\EoingZip\shell\*') -or
					($subkey -like 'Software\Classes\EoingZip.Archive*') -or
					($subkey -like 'Software\EoingTools\EoingZip\Capabilities*') -or
					($subkey -match '^Software\\Classes\\\.(zip|7z|rar|tar|gz|bz2|xz)\\OpenWithProgids$') -or
					($subkey -eq 'Software\RegisteredApplications' -and $line -match 'ValueName:\s*"EoingZip"')
			}
			if ($line -notmatch '^Root:\s*HKCU;' -or !$isOwned) {
				$errors.Add('Explorer registration must be per-user and limited to owned EoingZip keys.')
			}
		}
	}
	if ($hasRegistry -and !$optionalMenu) { $errors.Add('The contextmenu opt-out task must be declared explicitly.') }
	return [pscustomobject]@{valid=($errors.Count -eq 0); errors=$errors.ToArray()}
}
$scriptPath = Join-Path $PSScriptRoot 'EoingZipSetup.iss'
$text = [IO.File]::ReadAllText($scriptPath)
$result = Test-InstallerPolicy $text
$negativeTests = 0
if ($SelfTest) {
	$baseline = "[Tasks]`nName: `"notcontextmenu`"; Flags: unchecked`n[Registry]`nRoot: HKCU; Subkey: `"Software\Classes\*\shell\EoingZip`"`n"
	if (!(Test-InstallerPolicy $baseline).valid) { throw 'Guard baseline self-test failed.' }
	$unsafe = @(
		($baseline + "[UninstallDelete]`nType: filesandordirs; Name: `"{app}\*`"`n"),
		($baseline + "[InstallDelete]`nType: files; Name: `"{app}\*.txt`"`n"),
		($baseline.Replace('Root: HKCU;', 'Root: HKCR;')),
		($baseline -replace 'notcontextmenu', 'other')
	)
	foreach ($fixture in $unsafe) {
		if ((Test-InstallerPolicy $fixture).valid) { throw 'Guard failed to reject an unsafe test fixture.' }
		$negativeTests++
	}
}
$out = Join-Path $PSScriptRoot 'output'
[IO.Directory]::CreateDirectory($out) | Out-Null
$report = [ordered]@{
	checked_at = [DateTimeOffset]::Now.ToString('o')
	checks = 'Static installer safety policy only; not installation or UI validation'
	valid = $result.valid
	errors = @($result.errors)
	negative_self_tests = $negativeTests
	installer_executed = $false
	registry_changed = $false
	product_complete = $false
}
[IO.File]::WriteAllText((Join-Path $out 'packaging-policy.json'), ($report | ConvertTo-Json -Depth 5), [Text.UTF8Encoding]::new($false))
if (!$result.valid) { throw ('PACKAGING_POLICY_FAILED: ' + ($result.errors -join ' | ')) }
Write-Output ('PACKAGING_POLICY_PASS; negative_self_tests=' + $negativeTests)
Write-Output 'INSTALLER_EXECUTED=False; REGISTRY_CHANGED=False; PRODUCT_COMPLETE=False'
