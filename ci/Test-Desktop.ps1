#Requires -Version 7.2
[CmdletBinding()]
param([switch]$TestsOnly)
$ErrorActionPreference = 'Stop'
$homeDir = Split-Path -Parent $PSScriptRoot
$temporarySdk = $false
Push-Location $homeDir
try {
    $version = & ./ReleaseVersion.ps1
    if (!(Test-Path -LiteralPath ./global.json)) { Copy-Item -LiteralPath ./FufuLauncher/global.json -Destination ./global.json; $temporarySdk = $true }
    $sdk = dotnet --version
    if ($LASTEXITCODE -or $sdk -notlike '10.*') { throw 'Run with .NET SDK 10.' }
    python -B ./FufuLauncher.Installer/test_preview_plugins.py
    if ($LASTEXITCODE) { throw 'Preview plugin deployment tests failed.' }
    foreach ($project in 'FufuLauncher.Tests','UpdateFufuLauncher.Tests') {
        dotnet test "$project/$project.csproj" --configuration Release -p:NuGetAudit=false --verbosity quiet
        if ($LASTEXITCODE) { throw "Test failed: $project" }
    }
    if ($TestsOnly) { return }
    $destination = Join-Path $homeDir ('artifacts/ci-' + [guid]::NewGuid().ToString('N'))
    & ./build.ps1 -Destination $destination
    if (!(Test-Path -LiteralPath "$destination/FufuLauncher.exe")) { throw 'Missing desktop build.' }
    foreach ($item in 'Launcher.dll','Launcher_2.exe','NativePluginSource.zip') {
        if (Test-Path -LiteralPath "$destination/$item") { throw "Unexpected optional dependency: $item" }
    }
    # Test the public manifest only. Do not build or upload an installer in the public CI.
    python ./FufuLauncher.Installer/prepare.py --release $destination
    if ($LASTEXITCODE) { throw 'Desktop snapshot failed.' }
    python ./FufuLauncher.Installer/audit.py
    if ($LASTEXITCODE) { throw 'Desktop audit failed.' }
    Write-Output "Verified desktop v$version"
} finally {
    if ($temporarySdk) { Remove-Item -LiteralPath (Join-Path $homeDir "global.json") }
    Pop-Location
}
