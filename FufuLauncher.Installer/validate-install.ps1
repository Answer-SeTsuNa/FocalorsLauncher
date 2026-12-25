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
function Invoke-ValidationInstall([string]$LogName) {
    $arguments = @('/VERYSILENT','/SUPPRESSMSGBOXES','/SP-','/NORESTART','/VALIDATE=1',
        ('/DIR="' + $target + '"'), ('/LOG="' + (Join-Path $work $LogName) + '"'))
    $process = Start-Process -FilePath $installer -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "Installation returned $($process.ExitCode)" }
}
Invoke-ValidationInstall 'install-first.log'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'payload-manifest.json') -Raw | ConvertFrom-Json
foreach ($item in $manifest) {
    $installed = Join-Path $target $item.path
    if ((Get-FileHash -LiteralPath $installed -Algorithm SHA256).Hash -ne $item.sha256) {
        throw "Installed payload mismatch: $($item.path)"
    }
}
$config = Join-Path $target 'Plugins\FuFuPlugin\config.ini'
[IO.File]::AppendAllText($config, "`r`n; Installer validation marker - no personal information`r`n")
$configHash = (Get-FileHash -LiteralPath $config).Hash
Invoke-ValidationInstall 'install-upgrade.log'
if ((Get-FileHash -LiteralPath $config).Hash -ne $configHash) { throw 'Upgrade overwrote existing plugin settings.' }
if ($shortcutHash -and (Get-FileHash -LiteralPath $shortcut).Hash -ne $shortcutHash) { throw 'Validation changed the production shortcut.' }
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B103D233-7C9C-40A5-AE33-D0CF95489B42}_is1'
if (Test-Path -LiteralPath $arp) { throw 'Validation unexpectedly registered a production installation.' }
$report = [ordered]@{
    fresh_install = 'passed'
    verified_payload_files = $manifest.Count
    upgrade_preserved_plugin_configuration = $true
    production_shortcut_unchanged = $true
    validation_did_not_register_production_installation = $true
    validation_directory = $target
}
$report | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'installation-validation.json') -Encoding utf8
$report | ConvertTo-Json
