/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Helpers;

namespace FufuLauncher.ViewModels;

public partial class SettingsViewModel
{
    private static string GetVersionDescription()
    {
        return $"芙卡洛斯启动器 V{AppVersionHelper.FullVersion}（芙芙启动器1.7.3.0 · 离线本地版）";
    }
}
