/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using FufuLauncher.Helpers;
using FufuLauncher.Services.PluginMirror;

namespace FufuLauncher.ViewModels;

public partial class SettingsViewModel
{
    #region 更新与公告

    partial void OnIsUseThirdPartyCDNEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync("IsUseThirdPartyCDNEnabled", value);
    }

    partial void OnIsPreviewUpdateAnnouncementEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync("IsPreviewUpdateAnnouncementEnabled", value);
    }

    partial void OnIsPluginMirrorAccelerationEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        _ = _localSettingsService.SaveSettingAsync(PluginMirrorDownloadService.SettingKey, value);
    }

    private void CheckUpdate()
    {
        LaunchUpdater();
    }

    private void CheckPreviewUpdate()
    {
        LaunchUpdater(isPreview: true);
    }

    private void CheckRollback()
    {
        LaunchUpdater(rollback: true);
    }

    private void LaunchUpdater(bool isPreview = false, bool rollback = false)
    {
        // Only the local release package is used. No external updater is started.
    }

    private static string GetVersionDescription()
    {
        return $"芙卡洛斯启动器 V{AppVersionHelper.FullVersion}（芙芙启动器1.7.3.0 · 离线本地版）";
    }

    #endregion
}
