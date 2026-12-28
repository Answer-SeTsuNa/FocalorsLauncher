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
            Title = "芙卡洛斯启动器",
            Content = $"本地版 V{AppVersionHelper.FullVersion}\n\n协议、帮助和主插件验签均在本机完成。第三方插件请在「插件管理」确认来源。\n\n临近《原神》版本更新或主插件出现异常时，可在「注入设置」尝试轻量模式。两种模式各自保留配置。\n\n祈愿记录组件随完整安装包提供。游戏更新和米游社签到仍需联网。",
            CloseButtonText = "关闭",
            XamlRoot = XamlRoot
        });
    }
}
