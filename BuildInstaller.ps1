param([string]$Compiler = (Join-Path $PSScriptRoot '..\..\work\installer-v4\InnoSetup\ISCC.exe'), [switch]$SkipRebuild)
$ErrorActionPreference = 'Stop'
$work = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'artifacts\installer'))
$downloads = Join-Path $work 'downloads'
$cache = Join-Path $PSScriptRoot '..\..\work\installer-v4\downloads'
if (!(Test-Path -LiteralPath $downloads) -and (Test-Path -LiteralPath $cache)) {
    [void][IO.Directory]::CreateDirectory($downloads)
    foreach ($file in 'windowsdesktop-runtime-win-x64.exe','vc_redist.x64.exe','MicrosoftEdgeWebView2RuntimeInstallerX64.exe','dotnet-metadata.json') {
        Copy-Item -LiteralPath (Join-Path $cache $file) -Destination $downloads
    }
}
if (!$SkipRebuild) {
    & (Join-Path $PSScriptRoot 'build.ps1') -Destination (Join-Path $work 'CleanRelease')
}
python (Join-Path $PSScriptRoot 'FufuLauncher.Installer\prepare.py')
if ($LASTEXITCODE) { throw 'Preparing installer payload failed.' }
python (Join-Path $PSScriptRoot 'FufuLauncher.Installer\audit.py')
if ($LASTEXITCODE) { throw 'Distribution privacy audit failed.' }
foreach ($name in @('windowsdesktop-runtime-win-x64.exe', 'vc_redist.x64.exe', 'MicrosoftEdgeWebView2RuntimeInstallerX64.exe')) {
    $file = Join-Path $work ('downloads\' + $name)
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Microsoft Corporation') {
        throw "Microsoft prerequisite verification failed: $name"
    }
}
$runtimeMetadata = Get-Content -LiteralPath (Join-Path $work 'downloads\dotnet-metadata.json') -Raw | ConvertFrom-Json
if ((Get-FileHash -LiteralPath (Join-Path $work 'downloads\windowsdesktop-runtime-win-x64.exe') -Algorithm SHA512).Hash -ne $runtimeMetadata.hash) {
    throw '.NET runtime digest differs from Microsoft release metadata.'
}
& $Compiler ("/DWorkDir=" + $work) (Join-Path $PSScriptRoot 'FufuLauncher.Installer\setup.iss')
if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
$installer = Join-Path $PSScriptRoot '芙卡洛斯启动器-离线本地版V1.1-安装包.exe'
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($installer + '.sha256', $hash + '  ' + [IO.Path]::GetFileName($installer) + "`n")
Get-Item -LiteralPath $installer | Select-Object FullName, Length, LastWriteTime
