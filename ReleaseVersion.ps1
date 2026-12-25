param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$SetVersion
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'FufuLauncher/FufuLauncher.csproj'
$current = ([xml][IO.File]::ReadAllText($project)).SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$version = if ($SetVersion) { $SetVersion } else { $current }
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "Expected major.minor.patch, got $version" }

# Preserve UTF-8 BOMs, original line endings, and the independent upstream and plugin versions.
$changes = @{}
function Test-ReleaseText([string]$file, [string]$pattern, [int]$count) {
    $raw = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file))
    $found = [regex]::Matches($raw, $pattern)
    if ($found.Count -ne $count) { throw "Unexpected version fields in $file" }
    $next = [regex]::Replace($raw, $pattern, $version)
    if ($raw -cne $next) {
        if (!$SetVersion) { throw "Version mismatch in $file. Run ./ReleaseVersion.ps1 -SetVersion $version" }
        $changes[$file] = $next
    }
}

Test-ReleaseText $project '(?<=<Version>)\d+\.\d+\.\d+(?=</Version>)' 1
foreach ($file in @('README.md','ReleaseNotes.md','FufuLauncher.Installer/InstallerReadme.txt')) {
    Test-ReleaseText (Join-Path $PSScriptRoot $file) '(?<=V)\d+\.\d+(?:\.\d+)?(?=（|。|\r?\n|$)' 1
}
foreach ($file in @('FufuLauncher/Update.json','FufuLauncher/LocalFiles/Update.json')) {
    Test-ReleaseText (Join-Path $PSScriptRoot $file) '(?<="Version":")\d+(?:\.\d+){1,3}(?=")' 1
}
$resources = Get-ChildItem -Path (Join-Path $PSScriptRoot 'FufuLauncher/Strings/*/Resources.resw') -File
if (!$resources) { throw 'Missing localized application titles.' }
foreach ($file in $resources) {
    Test-ReleaseText $file.FullName '(?<=芙卡洛斯启动器 V)\d+\.\d+(?:\.\d+)?(?=（)' 2
}
foreach ($file in $changes.Keys) {
    [IO.File]::WriteAllBytes($file, [Text.Encoding]::UTF8.GetBytes($changes[$file]))
}
$version
