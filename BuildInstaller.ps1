param(
    [string]$Compiler = '',
    [string]$RuntimeDirectory = '',
    [string]$Feed = '',
    [switch]$SkipRebuild,
    [switch]$WithPlugins,
    [string]$PluginInputs = '',
    [string]$DesktopDirectory = (Join-Path $PSScriptRoot 'artifacts\desktop')
)
$ErrorActionPreference = 'Stop'
if ($PluginInputs -and !$WithPlugins) { throw 'PluginInputs requires WithPlugins.' }
if ($WithPlugins) {
    # The installer only verifies. Creating signatures requires a separate explicit maintainer action.
    & pwsh -NoProfile -NonInteractive -File (Join-Path $PSScriptRoot 'SignOfficialPlugins.ps1') -Verify
    if ($LASTEXITCODE) { throw 'Missing or invalid staged plugin signatures. Review pinned distribution before signing.' }
}
$localVersion = & (Join-Path $PSScriptRoot 'ReleaseVersion.ps1')
$work = Join-Path $PSScriptRoot 'artifacts\installer'
if (!$Compiler) {
    $Compiler = (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (!$Compiler) {
        $Compiler = @(
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe')
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        ) | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
    }
}
if (!$Compiler -or !(Test-Path -LiteralPath $Compiler -PathType Leaf)) {
    throw 'Install Inno Setup 6 or specify -Compiler with the full path to ISCC.exe.'
}
if (!$SkipRebuild) {
    & (Join-Path $PSScriptRoot 'build.ps1') -Feed $Feed -Destination $DesktopDirectory
}
$builtVersion = (Get-Item -LiteralPath (Join-Path $DesktopDirectory 'FufuLauncher.exe')).VersionInfo.ProductVersion.Split('+')[0]
if ($builtVersion -ne $localVersion) { throw "Expected $localVersion but found $builtVersion. Rebuild first." }
$modeArgs = @()
$variant = '主程序'
if ($WithPlugins) {
    $modeArgs = @('--with-plugins')
    if ($PluginInputs) { $modeArgs += @('--plugin-inputs', (Resolve-Path -LiteralPath $PluginInputs).Path) }
    $variant = '完整'
}
python (Join-Path $PSScriptRoot 'FufuLauncher.Installer\prepare.py') --release $DesktopDirectory @modeArgs
if ($LASTEXITCODE) { throw 'Preparing installer payload failed.' }
python (Join-Path $PSScriptRoot 'FufuLauncher.Installer\audit.py') @modeArgs
if ($LASTEXITCODE) { throw 'Distribution privacy audit failed.' }

# No repository, credentials or personal build cache is required for the desktop installer.
$downloads = Join-Path $work 'downloads'
[void][IO.Directory]::CreateDirectory($downloads)
$net = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'FufuLauncher.Installer\dotnet-metadata.json') -Raw | ConvertFrom-Json
$sources = [ordered]@{
    'windowsdesktop-runtime-win-x64.exe' = $net.url
    'vc_redist.x64.exe' = 'https://aka.ms/vs/17/release/vc_redist.x64.exe'
    'MicrosoftEdgeWebView2RuntimeInstallerX64.exe' = 'https://go.microsoft.com/fwlink/?linkid=2124701'
}
foreach ($name in $sources.Keys) {
    $file = Join-Path $downloads $name
    $candidate = $file
    if ($RuntimeDirectory) {
        $candidate = (Resolve-Path -LiteralPath (Join-Path $RuntimeDirectory $name)).Path
    } elseif (!(Test-Path -LiteralPath $file -PathType Leaf)) {
        $candidate = "$file.partial.exe"
        curl.exe -fSL --silent --show-error --retry 3 --proto '=https' --proto-redir '=https' -o $candidate $sources[$name]
        if ($LASTEXITCODE) { throw "Download failed: $name. Supply -RuntimeDirectory to build offline." }
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $candidate
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'Microsoft Corporation') {
        throw "Microsoft prerequisite verification failed: $name"
    }
    if ($name -eq $net.name -and (Get-FileHash -LiteralPath $candidate -Algorithm SHA512).Hash -ne $net.hash) {
        throw '.NET runtime digest differs from Microsoft release metadata.'
    }
    if ($candidate -ne $file) { Copy-Item -LiteralPath $candidate -Destination $file -Force }
}
$stem = "芙卡洛斯启动器-离线本地版V$localVersion-$variant-安装包"
$compilerArgs = @("/DWorkDir=$work", "/DLocalVersion=$localVersion", "/F$stem")
if ($WithPlugins) { $compilerArgs += '/DWithPlugins=1' }
& $Compiler @compilerArgs (Join-Path $PSScriptRoot 'FufuLauncher.Installer\setup.iss')
if ($LASTEXITCODE) { throw 'Inno Setup compilation failed.' }
$installer = Join-Path $PSScriptRoot "$stem.exe"
$hash = (Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($installer + '.sha256', $hash + '  ' + [IO.Path]::GetFileName($installer) + "`n")
Get-Item -LiteralPath $installer | Select-Object FullName, Length, LastWriteTime
