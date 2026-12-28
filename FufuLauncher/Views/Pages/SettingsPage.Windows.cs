/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Helpers;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using FufuLauncher.Services.Background;
using Microsoft.UI.Windowing;
using WinRT.Interop;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage
{
    #region 子窗口

    private void OnOpenOfficialBackgroundWindowClick(object sender, RoutedEventArgs e)
    {
        OfficialBackgroundWindow.ShowOrActivate();
    }

    private void OnEasterEggClick(object sender, RoutedEventArgs e)
    {
        if (_easterEggWindow != null)
        {
            _easterEggWindow.Activate();
            return;
        }

        var window = new Window();
        var page = new EasterEggPage();
        window.Content = page;

        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(page.AppTitleBarElement);

        window.Title = "Philia093";

        IntPtr hWnd = WindowNative.GetWindowHandle(window);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        AppWindow appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow != null)
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            var size = new Windows.Graphics.SizeInt32(1300, 850);
            appWindow.Resize(size);

            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea != null)
            {
                var centeredX = (displayArea.WorkArea.Width - size.Width) / 2;
                var centeredY = (displayArea.WorkArea.Height - size.Height) / 2;
                appWindow.Move(new Windows.Graphics.PointInt32(centeredX, centeredY));
            }
        }

        window.Closed += (s, args) =>
        {
            page.Cleanup();
            _easterEggWindow = null;
        };

        _easterEggWindow = window;
        window.Activate();
    }

    private void OnOpenAchievementUpdaterClick(object sender, RoutedEventArgs e)
    {
        var updaterWindow = new AchievementUpdaterWindow();
        updaterWindow.ExtendsContentIntoTitleBar = true;

        IntPtr hWnd = WindowNative.GetWindowHandle(updaterWindow);
        var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow != null)
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            var size = new Windows.Graphics.SizeInt32(1100, 750);
            appWindow.Resize(size);

            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea != null)
            {
                var centeredX = (displayArea.WorkArea.Width - size.Width) / 2;
                var centeredY = (displayArea.WorkArea.Height - size.Height) / 2;
                appWindow.Move(new Windows.Graphics.PointInt32(centeredX, centeredY));
            }
        }

        updaterWindow.Activate();
    }

    private void OnOpenDatabaseEditorClick(object sender, RoutedEventArgs e)
    {
        var editorWindow = new DatabaseEditorWindow();

        editorWindow.ExtendsContentIntoTitleBar = true;

        IntPtr hWnd = WindowNative.GetWindowHandle(editorWindow);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        AppWindow appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow != null)
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            var size = new Windows.Graphics.SizeInt32(800, 550);
            appWindow.Resize(size);

            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea != null)
            {
                var centeredX = (displayArea.WorkArea.Width - size.Width) / 2;
                var centeredY = (displayArea.WorkArea.Height - size.Height) / 2;
                appWindow.Move(new Windows.Graphics.PointInt32(centeredX, centeredY));
            }
        }

        editorWindow.Activate();
    }

    private void OnOpenSponsorWindowClick(object sender, RoutedEventArgs e)
    {
        var sponsorWindow = new SponsorWindow();

        IntPtr hWnd = WindowNative.GetWindowHandle(sponsorWindow);
        var windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow != null)
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico");
            if (File.Exists(iconPath))
            {
                appWindow.SetIcon(iconPath);
            }

            var size = new Windows.Graphics.SizeInt32(640, 520);
            appWindow.Resize(size);

            var displayArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary);
            if (displayArea != null)
            {
                var centeredX = (displayArea.WorkArea.Width - size.Width) / 2;
                var centeredY = (displayArea.WorkArea.Height - size.Height) / 2;
                appWindow.Move(new Windows.Graphics.PointInt32(centeredX, centeredY));
            }

            var presenter = appWindow.Presenter as OverlappedPresenter;
            if (presenter != null)
            {
                presenter.IsMaximizable = false;
                presenter.IsResizable = false;
            }
        }

        sponsorWindow.Activate();
    }

    private void OnOpenAboutWindowClick(object sender, RoutedEventArgs e)
    {
        var window = new Window();
        var page = new AboutPage();
        window.Content = page;

        window.ExtendsContentIntoTitleBar = true;
        window.SetTitleBar(page.AppTitleBar);

        window.Title = "关于芙卡洛斯启动器";

        try
        {
            window.SystemBackdrop = new Microsoft.UI.Xaml.Media.MicaBackdrop();
        }
        catch
        {
        }

        IntPtr hWnd = WindowNative.GetWindowHandle(window);
        WindowId windowId = Win32Interop.GetWindowIdFromWindow(hWnd);
        AppWindow appWindow = AppWindow.GetFromWindowId(windowId);

        if (appWindow != null)
        {
            appWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico"));
            WindowManagerHelper.PlaceOnOwnerDisplay(appWindow, App.MainWindow, 800, 480);

            var presenter = appWindow.Presenter as OverlappedPresenter;
            if (presenter != null)
            {
                presenter.IsMaximizable = false;
                presenter.IsResizable = false;
            }
        }

        window.Activate();
    }

    private async void OnOpenLocalStatusClick(object sender, RoutedEventArgs e)
    {
        var required = new[] { "CN-UserAgreement.txt", "EN-UserAgreement.txt", "Update.json",
            "config.ini", "constraint.json", "CutsceneNames.json", "Help/docs.json",
            "Help/desktop.md", "Help/signin.md", "Help/profile.md", "Help/display.md" };
        static bool IsReadable(string path)
        {
            try
            {
                using var file = File.OpenRead(LocalFiles.Resolve(path));
                return file.Length > 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        var inaccessible = required.Where(name => !IsReadable(name)).Select(name => name switch
        {
            "CN-UserAgreement.txt" or "EN-UserAgreement.txt" => "用户协议",
            "config.ini" => "插件配置",
            "constraint.json" => "模式设置",
            "CutsceneNames.json" => "过场动画列表",
            "Update.json" => "版本信息",
            _ => "帮助文档"
        }).Distinct().ToArray();
        var summary = inaccessible.Length == 0 ? $"本地资源已就绪（{required.Length} 项）" :
            $"暂时无法读取{string.Join("、", inaccessible)}。请稍后重试，若仍无法读取，请用完整安装包修复。";
        var settings = App.GetService<FufuLauncher.Contracts.Services.ILocalSettingsService>();
        var value = await settings.ReadSettingAsync("IsAutoCheckinEnabled");
        var state = bool.TryParse(value?.ToString(), out var on) && on ? "已开启" : "已关闭";
        if (!IsLoaded) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "本地运行状态",
            Content = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
                Text = $"{summary}\n启动时自动签到　{state}（需要联网及有效登录）\n" +
                    "启动器从本机读取协议、帮助和插件配置。米游社签到和游戏官方公告仍需联网。\n\n" +
                    $"数据目录\n{AppPaths.DataDir}" },
            CloseButtonText = "关闭"
        };
        await ShowSafeDialogAsync(dialog);
    }

    private async void OnOpenLocalGalleryClick(object sender, RoutedEventArgs e)
    {
        while (IsLoaded)
        {
            try
            {
                Directory.CreateDirectory(Path.Combine(RandomBackgroundService.Gallery, "Home"));
                Directory.CreateDirectory(Path.Combine(RandomBackgroundService.Gallery, "Cg"));
                if (await Windows.System.Launcher.LaunchFolderPathAsync(RandomBackgroundService.Gallery)) return;
            }
            catch (Exception ex)
            {
                DebugLog.Info("LocalGallery", ex.GetType().Name);
            }

            if (!IsLoaded) return;
            var choice = await ShowSafeDialogAsync(new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "暂时无法打开本地图库",
                Content = "请确认数据目录所在的磁盘已连接，且你有权限在该目录中创建文件夹。",
                PrimaryButtonText = "Common_Retry".GetLocalized(),
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Primary
            });
            if (choice != ContentDialogResult.Primary) return;
        }
    }

    private void OnOpenMcpWindowClick(object sender, RoutedEventArgs e)
    {
        McpWindow.ShowOrActivate();
    }

    #endregion
}