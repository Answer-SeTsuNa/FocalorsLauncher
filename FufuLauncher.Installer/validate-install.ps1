param([switch]$WithPlugins)
$ErrorActionPreference = 'Stop'
$out = Split-Path $PSScriptRoot
$work = [IO.Path]::GetFullPath((Join-Path $out 'artifacts\installer'))
$target = Join-Path $work ('ValidationInstall-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$variant = if ($WithPlugins) { '完整' } else { '主程序' }
$localVersion = & (Join-Path $out 'ReleaseVersion.ps1')
$installer = Join-Path $out "芙卡洛斯启动器-离线本地版V$localVersion-$variant-安装包.exe"
$shortcut = Join-Path $env:USERPROFILE 'DeskBox\自制工具\芙卡洛斯启动器.lnk'
$shortcutHash = if (Test-Path -LiteralPath $shortcut) { (Get-FileHash -LiteralPath $shortcut).Hash } else { '' }
function Invoke-ValidationInstall([string]$LogName, [int]$ExpectedExit = 0) {
    $arguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART','/VALIDATE=1',
        ('/DIR="' + $target + '"'), ('/LOG="' + (Join-Path $work $LogName) + '"'))
    $process = Start-Process -FilePath $installer -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne $ExpectedExit) { throw "$LogName returned $($process.ExitCode), expected $ExpectedExit." }
}
Invoke-ValidationInstall 'install-first.log'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'payload-manifest.json') -Raw | ConvertFrom-Json
$liteRelative = 'Plugins/YuanShen-UnlockerLite/YuanShen-UnlockerLite.dll'
$liteDll = Join-Path $target $liteRelative
$liteDisabled = "$liteDll.disabled"
$liteConfig = Join-Path $target 'Plugins/YuanShen-UnlockerLite/Config.ini'
if ((Test-Path -LiteralPath $liteDll) -or ((Test-Path -LiteralPath $liteDisabled) -ne [bool]$WithPlugins)) {
    throw 'Fresh install must start in standard mode. Only the full package should contain Lite.'
}
foreach ($item in $manifest) {
    $installed = Join-Path $target $item.path
    if ($item.path -eq $liteRelative) { $installed = $liteDisabled }
    if ((Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ne $item.sha256) {
        throw "Installed payload mismatch: $($item.path)"
    }
}
$config = Join-Path $target 'Plugins\FuFuPlugin\config.ini'
[IO.File]::AppendAllText($config, "`r`n; Installer validation marker - no personal information`r`n")
$configHash = (Get-FileHash -LiteralPath $config).Hash
$retired = Join-Path $target 'Assets\Trust'
[void][IO.Directory]::CreateDirectory($retired)
$oldRoot = Join-Path $retired 'ModsRootCA.cer'
$untouched = Join-Path $retired 'local-marker.txt'
[IO.File]::WriteAllText($oldRoot, 'Synthetic old certificate resource')
[IO.File]::WriteAllText($untouched, 'Preserve')
# Reproduce the V1.2.0 upgrade failure before any InstallDelete or payload changes.
$dll = Join-Path $target 'CommunityToolkit.Mvvm.dll'
$marker = Join-Path $target 'App.xbf'
[IO.File]::WriteAllText($marker, 'Synthetic previous release')
$markerHash = (Get-FileHash -LiteralPath $marker).Hash
$held = [IO.File]::Open($dll, 'Open', 'Read', 'Read')
try {
    Invoke-ValidationInstall 'install-locked.log' 7
} finally {
    $held.Dispose()
}
$attributes = [IO.File]::GetAttributes($dll)
try {
    [IO.File]::SetAttributes($dll, $attributes -bor [IO.FileAttributes]::ReadOnly)
    Invoke-ValidationInstall 'install-readonly.log' 7
} finally {
    [IO.File]::SetAttributes($dll, $attributes)
}
if (!(Test-Path -LiteralPath $oldRoot) -or (Get-FileHash -LiteralPath $marker).Hash -ne $markerHash) {
    throw 'Blocked upgrade changed files before the lock was resolved.'
}

if ($WithPlugins) {
    $liteHash = (Get-FileHash -LiteralPath $liteDisabled).Hash
    $liteSignatureHash = (Get-FileHash -LiteralPath "$liteDll.sig").Hash
    [IO.File]::WriteAllText("$liteDll.sig", 'Synthetic previous Lite signature')
    [IO.File]::AppendAllText($liteConfig, "`r`n; Lite validation marker`r`n")
    $liteConfigHash = (Get-FileHash -LiteralPath $liteConfig).Hash
    [IO.File]::WriteAllText($liteDisabled, 'Synthetic disabled previous version')
    $mainDll = Join-Path $target 'Plugins\FuFuPlugin\FufuLauncher.UnlockerIsland.dll'
    $disabled = "$mainDll.disabled"
    $moduleHash = (Get-FileHash -LiteralPath $mainDll).Hash
    $signatureHash = (Get-FileHash -LiteralPath "$mainDll.sig").Hash
    Rename-Item -LiteralPath $mainDll -NewName ([IO.Path]::GetFileName($disabled))
    [IO.File]::WriteAllText($disabled, 'Synthetic previous version')
    [IO.File]::WriteAllText("$mainDll.sig", 'Synthetic previous signature')
}
Invoke-ValidationInstall 'install-upgrade.log'
if ((Get-FileHash -LiteralPath $marker).Hash -ne ($manifest | Where-Object path -eq 'App.xbf').sha256) {
    throw 'Upgrade did not replace the marker after releasing the lock.'
}
if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'Upgrade overwrote existing plugin settings.' }
if ((Test-Path -LiteralPath $oldRoot) -or [IO.File]::ReadAllText($untouched) -ne 'Preserve') {
    throw 'Upgrade did not selectively remove retired certificate resources.'
}
if ($WithPlugins -and ((Test-Path -LiteralPath $mainDll) -or
        (Get-FileHash -LiteralPath $disabled).Hash -ne $moduleHash -or
        (Get-FileHash -LiteralPath "$mainDll.sig").Hash -ne $signatureHash)) {
    throw 'Upgrade did not update the disabled plugin and its detached signature in place.'
}
if ($WithPlugins) {
    if ((Test-Path -LiteralPath $liteDll) -or (Get-FileHash -LiteralPath $liteDisabled).Hash -ne $liteHash -or
            (Get-FileHash -LiteralPath "$liteDll.sig").Hash -ne $liteSignatureHash -or
            (Get-FileHash -LiteralPath $liteConfig).Hash -ne $liteConfigHash) {
        throw 'Upgrade did not preserve the disabled Lite plugin and its settings.'
    }
    Rename-Item -LiteralPath $liteDisabled -NewName ([IO.Path]::GetFileName($liteDll))
    [IO.File]::WriteAllText($liteDll, 'Synthetic enabled previous version')
    [IO.File]::WriteAllText("$liteDll.sig", 'Synthetic enabled Lite signature')
    Invoke-ValidationInstall 'install-upgrade-lite.log'
    if ((Test-Path -LiteralPath $liteDisabled) -or (Get-FileHash -LiteralPath $liteDll).Hash -ne $liteHash -or
            (Get-FileHash -LiteralPath "$liteDll.sig").Hash -ne $liteSignatureHash -or
            (Get-FileHash -LiteralPath $liteConfig).Hash -ne $liteConfigHash -or (Test-Path -LiteralPath $mainDll)) {
        throw 'Upgrade did not preserve Lite mode and its settings.'
    }
}
if ($shortcutHash -and (Get-FileHash -LiteralPath $shortcut).Hash -ne $shortcutHash) { throw 'Validation changed the production shortcut.' }
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B103D233-7C9C-40A5-AE33-D0CF95489B42}_is1'
if (Test-Path -LiteralPath $arp) { throw 'Validation unexpectedly registered a production installation.' }
$report = [ordered]@{
    fresh_install = 'passed'
    locked_and_readonly_files_blocked_before_upgrade = $true
    verified_payload_files = $manifest.Count
    upgrade_preserved_plugin_configuration = $true
    obsolete_trust_assets_cleaned = $true
    disabled_signed_plugin_upgrade_tested = [bool]$WithPlugins
    lite_mode_upgrade_tested = [bool]$WithPlugins
    production_shortcut_unchanged = $true
    validation_did_not_register_production_installation = $true
    validation_directory = $target
}
$report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'installation-validation.json') -Encoding utf8
$report | ConvertTo-Json
