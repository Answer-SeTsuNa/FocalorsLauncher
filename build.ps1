param(
    [string]$Destination = (Join-Path $PSScriptRoot 'artifacts\desktop'),
    [string]$Cache = '',
    [string]$Feed = '',
    [switch]$WithPlugins
)
$ErrorActionPreference = 'Stop'
$localVersion = & (Join-Path $PSScriptRoot 'ReleaseVersion.ps1')
$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
$daily = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'artifacts\desktop'))
$isDaily = $Destination.TrimEnd('\','/') -eq $daily
$localInputs = Join-Path $PSScriptRoot '.preview-plugins'
# Never silently downgrade an opted-in daily preview. A public checkout and
# independent CI builds do not need the private plugin repositories.
$fullPreview = $WithPlugins -or ($isDaily -and (
    (Test-Path -LiteralPath $localInputs) -or
    (Test-Path -LiteralPath (Join-Path $Destination 'Plugins\YuanShen-UnlockerLite'))
))
function Invoke-PreviewPlugins([switch]$Preflight) {
    $arguments = @('-B', (Join-Path $PSScriptRoot 'FufuLauncher.Installer\preview_plugins.py'), $Destination)
    if ($Preflight) { $arguments += '--preflight' }
    & python @arguments
    if ($LASTEXITCODE) { throw '本地预览未完成。请核对主插件和轻量插件的版本、文件与启停状态。' }
}
if ($fullPreview) { Invoke-PreviewPlugins -Preflight }
$project = Join-Path $PSScriptRoot 'FufuLauncher\FufuLauncher.csproj'
$restoreArgs = @()
if ($Feed) { $restoreArgs = @('--source', $Feed) }
if($Cache){$env:NUGET_PACKAGES=$Cache}
function Assert-CaptureBundle([string]$Directory) {
    $file = Join-Path $Directory "CaptureApp.exe"
    $manifest = Join-Path $Directory "Assets\Launcher\hash.txt"
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne "4A15856E3740E243D8A8A37A66ECCF6156CF7E16440C3444DA74C85DA74DA269" -or
        (Get-FileHash -LiteralPath $manifest -Algorithm SHA256).Hash -ne "1B120102F6F2E116F43654A35B0690B47A4012C9C6E9C5A80E1E86D0BCF1F5CE") {
        throw "CaptureApp or hash manifest differs from the verified 1.7.3.0 distribution."
    }
    $lines = [IO.File]::ReadAllLines($manifest)
    if ($lines.Length -lt 2 -or $lines[1].Trim() -ne (Get-FileHash -LiteralPath $file -Algorithm SHA512).Hash) {
        throw "CaptureApp SHA-512 mismatch."
    }
    Write-Output "Verified CaptureApp.exe and original SHA-512 manifest."
}
$sourceDir = Split-Path $project
Assert-CaptureBundle $sourceDir
$common=@("-p:Platform=x64","-p:SelfContained=false","-p:NuGetAudit=false","-r","win-x64","-p:Configuration=Release","-p:DebugType=None","-p:DebugSymbols=false","-p:PathMap=$PSScriptRoot=/_/src")
$preservedConfigs = @{}
$existingPlugins = Join-Path $Destination 'Plugins'
if (Test-Path -LiteralPath $existingPlugins) {
    Get-ChildItem -LiteralPath $existingPlugins -Recurse -File -Filter '*.ini' | ForEach-Object {
        $preservedConfigs[$_.FullName] = [IO.File]::ReadAllBytes($_.FullName)
    }
}
try {
dotnet restore $project @restoreArgs @common
if ($LASTEXITCODE) { throw "NuGet restore failed." }
dotnet build $project --no-restore -c Release @common
if ($LASTEXITCODE) { throw "Build failed." }
dotnet publish $project --no-restore --no-build -c Release @common -o $Destination
if ($LASTEXITCODE) { throw "Publish failed." }
# WinUI publish omits some generated XBF and PRI-related content. Mirror the
# compiled resources from the same Release build used by the upstream workflow.
$bin=Join-Path (Split-Path $project) 'bin\x64\Release\net8.0-windows10.0.26100.0\win-x64'
foreach($dir in @("Assets","Controls","Strings","Styles","Tray","Views")){
  Copy-Item -LiteralPath (Join-Path $bin $dir) -Destination $Destination -Recurse -Force
}
foreach($file in @("MainWindow.xbf","App.xbf","FufuLauncher.pri")){
  Copy-Item -LiteralPath (Join-Path $bin $file) -Destination $Destination -Force
}
# Keep a compressed, version-matched copy outside the WinUI resource search path.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$pri = Join-Path $Destination 'FufuLauncher.pri'
$priHash = (Get-FileHash -LiteralPath $pri -Algorithm SHA256).Hash
$recovery = Join-Path $Destination 'LocalFiles\WinUI.zip'
$stream = [IO.File]::Create($recovery)
try {
    $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $pri, "$localVersion/$priHash.pri")
    } finally { $zip.Dispose() }
} finally { $stream.Dispose() }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $Destination 'LICENSE.txt') -Force
$pluginConfig = Join-Path $Destination 'Plugins\FuFuPlugin\config.ini'
if (!(Test-Path -LiteralPath $pluginConfig)) {
    New-Item -ItemType Directory -Path (Split-Path $pluginConfig) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $sourceDir 'Plugins\FuFuPlugin\config.ini') -Destination $pluginConfig
}
foreach($n in @('FufuLauncher.exe','FufuLauncher.dll','FufuLauncher.pri','Assets\WindowIcon.ico','Assets\DefaultAvatar.png','Assets\achievements.json','Views\Windows\AchievementWindow.xbf','Views\Windows\InventoryWindow.xbf','Views\Windows\GachaAnalysisWindow.xbf','App.xbf','MainWindow.xbf','LocalFiles\CN-UserAgreement.txt','LocalFiles\EN-UserAgreement.txt','LocalFiles\Update.json','LocalFiles\Help\docs.json','LocalFiles\Help\signin.md','LocalFiles\Help\desktop.md','LocalFiles\CutsceneNames.json','LocalFiles\config.ini','Microsoft.UI.Xaml.dll')){
 if(!(Test-Path -LiteralPath (Join-Path $Destination $n) -PathType Leaf)){ throw "Missing $n" }
}
Copy-Item -LiteralPath (Join-Path $sourceDir 'CaptureApp.exe') -Destination $Destination -Force
Copy-Item -LiteralPath (Join-Path $sourceDir 'Assets\Launcher\hash.txt') -Destination (Join-Path $Destination 'Assets\Launcher\hash.txt') -Force
# Incremental WinUI builds may still carry retired XBF and certificate resources.
foreach ($stale in @(
    'Views\Pages\PluginStorePage.xbf', 'Views\Windows\PluginInstallWindow.xbf', 'Views\Windows\DeviceInfoWindow.xbf',
    'Views\Windows\CommunityWindow.xbf', 'Views\Windows\PluginMirrorDownloadWindow.xbf',
    'Views\Windows\ServiceOverviewWebWindow.xbf', 'MoonSharp.Interpreter.dll',
    'Controls\ServiceResponseTimeGraph.xbf',
    'Controls\ServiceUptimeGraph.xbf',
    'Views\Windows\ServiceMonitorDetailWindow.xbf',
    'Views\Windows\ServiceStatusWindow.xbf',
    'Views\Windows\UpdateNotificationWindow.xbf',
    'Assets\Trust\ModsIntermediateCA.cer', 'Assets\Trust\ModsManifestSigner.cer', 'Assets\Trust\ModsRootCA.cer',
    'Assets\Trust\POLICY.txt', 'Assets\Trust\trust-manifest.json', 'Assets\Trust\trust-manifest.json.sig'
)) {
    $stalePath = Join-Path $Destination $stale
    if (Test-Path -LiteralPath $stalePath -PathType Leaf) { Remove-Item -LiteralPath $stalePath -Force }
}
$oldTrustDirectory = Join-Path $Destination 'Assets\Trust'
if ((Test-Path -LiteralPath $oldTrustDirectory -PathType Container) -and
    !(Get-ChildItem -LiteralPath $oldTrustDirectory -Force)) {
    [IO.Directory]::Delete($oldTrustDirectory, $false)
}
Assert-CaptureBundle $Destination
} finally {
    foreach ($configPath in $preservedConfigs.Keys) {
        [IO.Directory]::CreateDirectory((Split-Path $configPath)) | Out-Null
        [IO.File]::WriteAllBytes($configPath, $preservedConfigs[$configPath])
    }
}
$exeVersion = (Get-Item -LiteralPath (Join-Path $Destination 'FufuLauncher.exe')).VersionInfo
if ($exeVersion.ProductVersion.Split('+')[0] -ne $localVersion -or $exeVersion.FileVersion -ne "$localVersion.0") {
    throw "Published EXE version mismatch. Expected $localVersion."
}
if ($fullPreview) {
    & python -B (Join-Path $PSScriptRoot 'FufuLauncher.Installer\feature_audit.py') $Destination
    if ($LASTEXITCODE) { throw '本地预览未完成。请检查成就目录、界面资源和语言文件。' }
    Invoke-PreviewPlugins
}
Write-Output "Release V$localVersion ready at $Destination"

