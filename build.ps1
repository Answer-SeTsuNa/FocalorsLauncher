param(
    [string]$Destination = (Join-Path $PSScriptRoot 'artifacts\desktop'),
    [string]$Cache = '',
    [string]$Feed = ''
)
$ErrorActionPreference = 'Stop'
$localVersion = & (Join-Path $PSScriptRoot 'ReleaseVersion.ps1')
$Destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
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
function Assert-LocalTrustAssets([string]$Directory) {
    $hashes = @{
        'ModsIntermediateCA.cer' = '2637AC83DD50A333E9A9B594BE0F9C2DF422A4C1D03C26D1970E32B1035213A1'
        'ModsManifestSigner.cer' = '16FDE43A8F140C8E58B9A1AC3CF37FD5368622B795355AE6B7ED0D07BE542B6E'
        'ModsRootCA.cer' = 'E11F0D745FDFFC102D791BCF876740835DEA5CBEB68C2218029A27984125F54D'
        'POLICY.txt' = 'A34667D3D08E34917761DEFCD22F37620AE6A3595AC8CAE6BDB9AA6EAD96BE30'
        'trust-manifest.json' = 'C0785E15312C08845BED1CB7B94BC9B2B574051A6A08A4F1F85EA2827E61C454'
        'trust-manifest.json.sig' = '05A4DA6D9E16F9D439117F6668D0AFDB8F3E45E86E2B3D0A963B09C828DDFF88'
    }
    foreach ($name in $hashes.Keys) {
        $file = Join-Path $Directory ("Assets\Trust\" + $name)
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hashes[$name]) {
            throw "Trust assets changed, check the original bytes and line endings of $name."
        }
    }
    Write-Output 'Verified all six trust package files.'
}
$sourceDir = Split-Path $project
Assert-LocalTrustAssets $sourceDir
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
# A main-only build must not inherit plugin binaries from an earlier full package.
foreach($stale in @('Launcher.dll','Launcher_2.exe','Plugins\FuFuPlugin\FufuLauncher.UnlockerIsland.dll')) {
    $stalePath = Join-Path $Destination $stale
    if (Test-Path -LiteralPath $stalePath -PathType Leaf) { Remove-Item -LiteralPath $stalePath -Force }
}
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
foreach($n in @('FufuLauncher.exe','FufuLauncher.dll','FufuLauncher.pri','Assets\WindowIcon.ico','App.xbf','MainWindow.xbf','LocalFiles\CN-UserAgreement.txt','LocalFiles\EN-UserAgreement.txt','LocalFiles\Update.json','LocalFiles\Help\docs.json','LocalFiles\Help\signin.md','LocalFiles\config.ini','Microsoft.UI.Xaml.dll')){
 if(!(Test-Path -LiteralPath (Join-Path $Destination $n) -PathType Leaf)){ throw "Missing $n" }
}
Copy-Item -LiteralPath (Join-Path $sourceDir 'CaptureApp.exe') -Destination $Destination -Force
Copy-Item -LiteralPath (Join-Path $sourceDir 'Assets\Launcher\hash.txt') -Destination (Join-Path $Destination 'Assets\Launcher\hash.txt') -Force
Copy-Item -Path (Join-Path $sourceDir 'Assets\Trust\*') -Destination (Join-Path $Destination 'Assets\Trust') -Force
Assert-LocalTrustAssets $Destination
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
Write-Output "Release V$localVersion ready at $Destination"

