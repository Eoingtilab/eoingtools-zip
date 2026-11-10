# Release gate: checks that the shipped version is consistent and that the
# installer cannot silently keep an older build.
#
# The app version, the assembly version, the installer version and the package
# identity must all agree. The installer must not use the ignoreversion flag,
# because files without version information would then be skipped and an older
# build would stay installed.
param()

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$errors = [Collections.Generic.List[string]]::new()

$csprojPath = Join-Path $root 'EoingZip\EoingZip.csproj'
$issPath = Join-Path $root 'deploy\EoingZipSetup.iss'
$manifestPath = Join-Path $root 'deploy\Package.appxmanifest'

$csproj = [IO.File]::ReadAllText($csprojPath)
$iss = [IO.File]::ReadAllText($issPath)
$manifest = [IO.File]::ReadAllText($manifestPath)

function Match([string]$text, [string]$pattern, [string]$label) {
    $m = [regex]::Match($text, $pattern)
    if (-not $m.Success) {
        $script:errors.Add("$label 이(가) 없습니다: $pattern")
        return ''
    }
    return $m.Groups[1].Value
}

$version = Match $csproj '<Version>([^<]+)</Version>' '프로젝트 버전'
$assemblyVersion = Match $csproj '<AssemblyVersion>([^<]+)</AssemblyVersion>' '어셈블리 버전'
$fileVersion = Match $csproj '<FileVersion>([^<]+)</FileVersion>' '파일 버전'
$installerVersion = Match $iss 'AppVersion=([^\r\n]+)' '설치기 버전'
$packageVersion = Match $manifest 'Version="([^"]+)"' '패키지 버전'

if ($version -and $assemblyVersion -and ($version + '.0' -ne $assemblyVersion)) {
    $errors.Add("프로젝트 버전($version)과 어셈블리 버전($assemblyVersion)이 다릅니다.")
}
if ($version -and $fileVersion -and ($version + '.0' -ne $fileVersion)) {
    $errors.Add("프로젝트 버전($version)과 파일 버전($fileVersion)이 다릅니다.")
}
if ($version -and $installerVersion -and ($version -ne $installerVersion)) {
    $errors.Add("프로젝트 버전($version)과 설치기 버전($installerVersion)이 다릅니다.")
}
if ($version -and $packageVersion -and (($version + '.0') -ne $packageVersion)) {
    $errors.Add("프로젝트 버전($version)과 패키지 버전($packageVersion)이 다릅니다.")
}

# The ignoreversion flag leaves an older build in place when the file has no
# version information. That is exactly what broke the installed app.
# Comments are ignored, only real flags are inspected.
$filesSection = ''
if ($iss -match '(?s)\[Files\](.*?)\r?\n\[') { $filesSection = $Matches[1] }
$realFlags = ($filesSection -split "`r?`n" |
    Where-Object { $_ -notmatch '^\s*;' } |
    Select-String -Pattern 'ignoreversion' -SimpleMatch:$false)
if ($realFlags) {
    $errors.Add('설치기 [Files] 섹션에 ignoreversion 이 남아 있습니다. 구버전이 남을 수 있습니다.')
}

$out = Join-Path $PSScriptRoot 'output'
[IO.Directory]::CreateDirectory($out) | Out-Null
[IO.File]::WriteAllText(
    (Join-Path $out 'release-gate.json'),
    ([ordered]@{
        checked_at = (Get-Date).ToString('o')
        project_version = $version
        assembly_version = $assemblyVersion
        file_version = $fileVersion
        installer_version = $installerVersion
        package_version = $packageVersion
        errors = @($errors)
        valid = ($errors.Count -eq 0)
    } | ConvertTo-Json -Depth 5),
    [Text.UTF8Encoding]::new($false))

if ($errors.Count -gt 0) {
    foreach ($e in $errors) { Write-Output "RELEASE_GATE_FAIL|$e" }
    throw 'RELEASE_GATE_FAILED'
}

Write-Output "RELEASE_GATE_PASS=version $version"
