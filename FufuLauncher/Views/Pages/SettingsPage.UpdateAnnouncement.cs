using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage
{
    private async void OnOpenUpdateAnnouncementClick(object sender, RoutedEventArgs e)
    {
        await ShowSafeDialogAsync(new ContentDialog
        {
            Title = "芙芙启动器 · 本地独立版",
            Content = $"基于 {AppVersionHelper.FullVersion}\n\n离线包已包含祈愿记录组件和校验清单。完整性校验在启动时和调用组件前各执行一次。\n\n本地版不请求芙芙更新、插件分发、开发者认证或云同步服务。游戏更新和米游社签到仍需联网。",
            CloseButtonText = "关闭",
            XamlRoot = XamlRoot
        });
    }
}
