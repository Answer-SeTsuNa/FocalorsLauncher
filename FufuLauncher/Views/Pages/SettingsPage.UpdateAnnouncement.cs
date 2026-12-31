using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;
using FufuLauncher.Services;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage
{
    private string InstalledVersionLabel => $"当前版本 V{AppVersionHelper.FullVersion}";
    private CancellationTokenSource? _shareRequest;
    private CancellationTokenSource? _releaseRequest;
    private LauncherRelease? _release;
    private bool _showReleaseDetails;
    private bool _buttonInView;
    private DateTimeOffset _nextSilentCheck;

    private void OnReleaseViewportChanged(FrameworkElement sender, EffectiveViewportChangedEventArgs args)
    {
        // EffectiveViewport uses the button's coordinates, including clipping by the settings scroller.
        var visible = sender.ActualHeight > 0 && args.EffectiveViewport.Contains(
            new Windows.Foundation.Point(sender.ActualWidth / 2, sender.ActualHeight / 2));
        if (visible == _buttonInView) return;
        _buttonInView = visible;
        if (visible && !_showReleaseDetails && DateTimeOffset.UtcNow >= _nextSilentCheck)
            _ = CheckReleaseAsync();
    }

    private void OnReleaseCheckUnloaded(object sender, RoutedEventArgs e)
    {
        _buttonInView = false;
        _releaseRequest?.Cancel();
        _releaseRequest = null;
        _showReleaseDetails = false;
        ReleaseCheckButton.IsEnabled = true;
        ReleaseDownloads.Visibility = Visibility.Collapsed;
        ReleaseShareDetails.Visibility = Visibility.Collapsed;
        ReleaseCheckStatus.Text = "从 GitHub 或网盘下载正式版，手动安装。";
    }

    private async void OnReleaseCheckClick(object sender, RoutedEventArgs e)
    {
        if (_shareRequest != null || !ReleaseCheckButton.IsEnabled) return;
        _showReleaseDetails = true;
        ReleaseCheckButton.IsEnabled = false;
        ReleaseCheckStatus.Text = "正在检查正式版…";
        ReleaseShareDetails.Visibility = Visibility.Collapsed;
        // If the viewport check is still running it will fill in the same row.
        if (_releaseRequest != null) return;
        if (_release != null && DateTimeOffset.UtcNow < _nextSilentCheck &&
            ReleaseDownloads.Visibility == Visibility.Collapsed)
            DisplayRelease();
        else
            await CheckReleaseAsync();
    }

    private async Task CheckReleaseAsync()
    {
        if (_releaseRequest != null) return;
        using var request = new CancellationTokenSource();
        _releaseRequest = request;
        LauncherRelease? release = null;
        try
        {
            release = await LauncherRelease.ReadAsync(request.Token);
        }
        catch (Exception)
        {
            // No notification, navigation badge or error dialog on a passive check.
        }
        if (request.IsCancellationRequested) return;
        _releaseRequest = null;
        _release = release;
        _nextSilentCheck = DateTimeOffset.UtcNow.AddMinutes(release == null ? 1 : 15);
        DisplayRelease();
    }

    private void DisplayRelease()
    {
        var comparison = AppVersionHelper.TryParseVersion(AppVersionHelper.NumericVersion, out var installed)
            ? _release?.CompareTo(installed) : null;
        ReleaseUpdateDot.Visibility = comparison > 0 ? Visibility.Visible : Visibility.Collapsed;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(ReleaseCheckButton,
            comparison > 0 ? "有新的正式版可下载" : "");
        if (!_showReleaseDetails) return;

        ReleaseCheckStatus.Text = comparison switch
        {
            null => "暂时无法检查版本，请重试或直接查看下载渠道。",
            > 0 => $"可更新至 V{_release!.Version}。下载后请退出启动器，再覆盖安装。",
            < 0 => $"当前版本高于已发布的 V{_release!.Version}，无需更新。",
            _ => $"当前已是最新正式版 V{_release!.Version}。"
        };
        GithubReleaseLink.NavigateUri = new Uri(_release?.Page ?? LauncherRelease.LatestPage);
        ReleaseDownloads.Visibility = Visibility.Visible;
        ReleaseCheckButton.IsEnabled = true;
    }

    private void OnReleaseShareUnloaded(object sender, RoutedEventArgs e) => _shareRequest?.Cancel();

    private async void OnReleaseShareClick(object sender, RoutedEventArgs e)
    {
        if (_shareRequest != null || _releaseRequest != null) return;
        using var request = new CancellationTokenSource();
        _shareRequest = request;
        ReleaseShareButton.IsEnabled = false;
        ReleaseShareLink.Visibility = Visibility.Collapsed;
        ReleaseShareLink.NavigateUri = null;
        ReleaseCheckButton.IsEnabled = false;
        ReleaseShareDetails.Visibility = Visibility.Visible;
        ReleaseShareStatus.Text = "正在获取网盘链接…";
        try
        {
            var release = await ReleaseShare.ReadAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            var version = $"V{release.Version}";
            var installed = AppVersionHelper.TryParseVersion(AppVersionHelper.NumericVersion, out var current)
                ? current : null;
            var availability = release.Check(_release, installed);
            if (availability != ReleaseShare.Availability.Available || release.Link == null)
            {
                ReleaseShareStatus.Text = availability switch
                {
                    ReleaseShare.Availability.DifferentRelease =>
                        "网盘尚未同步当前正式版，请从 GitHub 下载或稍后重试。",
                    ReleaseShare.Availability.OlderThanInstalled =>
                        $"网盘中的 {version} 低于本机版本，请稍后重试。",
                    _ => $"{version} 暂未提供网盘链接。"
                };
                return;
            }

            ReleaseShareLink.NavigateUri = release.Link;
            ReleaseShareLink.Visibility = Visibility.Visible;
            try
            {
                var data = new DataPackage();
                data.SetText(release.Link.OriginalString);
                Clipboard.SetContent(data);
                ReleaseShareStatus.Text = $"{version} 网盘链接已复制。";
            }
            catch (Exception)
            {
                ReleaseShareStatus.Text = $"未能复制 {version} 链接，请重试或直接打开网盘。";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            ReleaseShareStatus.Text = "已取消获取网盘链接，点击可重试。";
        }
        catch (Exception)
        {
            ReleaseShareStatus.Text = "暂时无法获取网盘链接，请稍后重试。";
        }
        finally
        {
            ReleaseCheckButton.IsEnabled = true;
            ReleaseShareButton.IsEnabled = true;
            _shareRequest = null;
        }
    }

    private async void OnOpenUpdateAnnouncementClick(object sender, RoutedEventArgs e)
    {
        await ShowSafeDialogAsync(new ContentDialog
        {
            Title = "芙卡洛斯启动器",
            Content = $"本地版 V{AppVersionHelper.FullVersion}\n\n协议、帮助以及主插件和轻量插件的验签均在本机完成。第三方插件请在「插件管理」确认来源。\n\n临近《原神》版本更新或主插件出现异常时，可在「注入设置」尝试轻量模式。两种模式各自保留配置。\n\n祈愿记录组件随完整安装包提供。游戏更新和米游社签到仍需联网。",
            CloseButtonText = "关闭",
            XamlRoot = XamlRoot
        });
    }
}
