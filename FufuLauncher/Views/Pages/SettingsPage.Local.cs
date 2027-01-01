using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage
{
    private static bool ResourceReadable(string name)
    {
        try
        {
            using var file = File.OpenRead(LocalFiles.Resolve(name));
            return file.Length > 0;
        }
        catch (Exception) { return false; }
    }

    private static LocalPluginStatus CheckPlugin(string active, string? disabled, string config)
    {
        var file = File.Exists(active) ? active : disabled;
        if (file == null) return default;
        try { return new(PluginTrustService.Current.Inspect(file).State, file != active, File.Exists(config)); }
        catch (Exception) { return new(PluginTrustState.Invalid, file != active, false); }
    }

    private static string WebViewVersion()
    {
        try
        {
            var raw = Microsoft.Web.WebView2.Core.CoreWebView2Environment.GetAvailableBrowserVersionString();
            if (Version.TryParse(raw.Split(' ')[0], out var version)) return version.ToString();
        }
        catch (Exception) { }
        return "无法确认";
    }

    private static string GameSupport(bool liteMode)
    {
        try
        {
            var guard = App.GetService<PluginGameVersionGuard>();
            var status = guard.Inspect(liteMode ? LightweightPluginService.LitePluginDir : LightweightPluginService.MainPluginDir);
            var version = Version.TryParse(status.GameVersion, out var v) && v.Major <= 999 && v.Minor <= 999 &&
                v.Build <= 99999 && v.Revision <= 99999 ? v.ToString() : "未识别";
            var support = status.Support switch
            {
                PluginGameVersionSupport.Unsupported => "不匹配，先普通启动，等插件适配",
                PluginGameVersionSupport.Malformed => "声明格式异常，先普通启动",
                PluginGameVersionSupport.Supported => "符合插件声明，未验证实际运行",
                PluginGameVersionSupport.Unspecified => "未声明",
                _ => "无法判断"
            };
            return $"游戏版本 {version}　当前模式兼容性 {support}";
        }
        catch (Exception) { return "游戏版本与兼容性未能读取"; }
    }

    private static async Task<(string Brief, string Deep, string History)> CollectReportAsync()
    {
        bool? automatic = null;
        try
        {
            var setting = await App.GetService<ILocalSettingsService>().ReadSettingAsync("IsAutoCheckinEnabled");
            automatic = bool.TryParse(setting?.ToString(), out var enabled) && enabled;
        }
        catch (Exception error) { LocalDiagnostics.Remember(error); }
        var liteMode = App.GetService<LightweightPluginService>().IsLightweightMode;
        string pluginSwitch;
        try { pluginSwitch = await App.GetService<IGameLauncherService>().GetUseInjectionAsync() ? "开" : "关"; }
        catch (Exception) { pluginSwitch = "无法确认"; }
        return await Task.Run(() =>
        {
            string mainFile = LightweightPluginService.MainPluginDllPath;
            string liteFile = LightweightPluginService.LitePluginDllPath;
            var disabledMain = LightweightPluginService.FindMainPluginDisabledPath();
            var disabledLite = LightweightPluginService.FindLitePluginDisabledPath();
            var main = CheckPlugin(mainFile, disabledMain, Path.Combine(LightweightPluginService.MainPluginDir, "config.ini"));
            var lite = CheckPlugin(liteFile, disabledLite, LightweightPluginService.LitePluginConfigPath);
            var data = AppPaths.DataDir;
            bool missingDisk = AppPaths.MissingDataDir != null;
            string brief = LocalDiagnostics.Report(ResourceReadable, automatic, LocalDiagnostics.CanWrite(data),
                missingDisk, liteMode, main, lite);
            string dir = AppContext.BaseDirectory;
            var db = missingDisk ? "原数据盘不可用，跳过" : LocalDiagnostics.ReadDatabase(AppPaths.LocalSettingsDb);
            static string VersionOf(string? path) => path == null ? "未找到" : LocalDiagnostics.FileVersion(path);
            string backups;
            try { backups = AppPaths.Snapshots.List().Count + " 份（未解密）"; }
            catch (Exception) { backups = "无法读取清单"; }
            var support = GameSupport(liteMode);
            var details = string.Join("\n", new[]
            {
                $"WinUI {VersionOf(Path.Combine(dir, "Microsoft.ui.xaml.dll"))}  WebView2 {WebViewVersion()}",
                $"启动文件名匹配={string.Equals(Path.GetFileName(Environment.ProcessPath), "FufuLauncher.exe", StringComparison.OrdinalIgnoreCase)}  对应 PRI 存在={File.Exists(Path.ChangeExtension(Environment.ProcessPath, ".pri"))}",
                $"剩余空间　程序盘 {LocalDiagnostics.Disk(dir)}，数据盘 {LocalDiagnostics.Disk(data)}",
                $"设置库　{db}　备份 {backups}",
                LocalDiagnostics.ImportDetails(dir),
                support, $"启用注入 {pluginSwitch}　启动组件存在={File.Exists(Path.Combine(dir, "Launcher.dll"))}",
                $"DLL 版本　主 {VersionOf(main.Disabled ? disabledMain : mainFile)}，轻量 {VersionOf(lite.Disabled ? disabledLite : liteFile)}",
                pluginSwitch == "关" ? "当前选择普通启动，游戏内插件不会随本次设置加载。" :
                    LocalDiagnostics.PluginAdvice(liteMode, main, lite)
            });
            var history = CheckinHistory.Read(LocalProfile.Root, DateTimeOffset.UtcNow);
            return (brief, LocalDiagnostics.Render(brief, LocalDiagnostics.Trace.Snapshot(), details,
                DiagnosticTrail.Previous(LocalProfile.Root), history: history.Report), history.View);
        });
    }

    private async void OnOpenLocalStatusClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || !button.IsEnabled) return;
        button.IsEnabled = false;
        try
        {
            while (IsLoaded)
            {
                string brief, report;
                string history = "暂时无法读取签到记录，请稍后选择「重新检测」。";
                try { (brief, report, history) = await CollectReportAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (TimeoutException)
                {
                    brief = $"芙卡洛斯启动器 V{LocalDiagnostics.Version}　部分本机检查超过 5 秒，已返回现有记录。请检查数据盘和游戏目录是否可访问。";
                    report = LocalDiagnostics.Render(brief, LocalDiagnostics.Trace.Snapshot());
                }
                catch (Exception error)
                {
                    var issue = LocalDiagnostics.Remember(error);
                    brief = LocalDiagnostics.FailureReport(issue);
                    report = LocalDiagnostics.DeepFailure(issue);
                }
                if (!IsLoaded) return;
                var feedback = new TextBlock
                {
                    Text = "复制时包含近期签到摘要、故障步骤和错误码。不含账号、路径或日志原文。",
                    TextWrapping = TextWrapping.Wrap,
                    Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                    Opacity = 0.75
                };
                var directory = new HyperlinkButton { Content = "打开数据文件夹", Padding = new Thickness(0) };
                directory.Click += async (_, _) =>
                {
                    try
                    {
                        if (await Windows.System.Launcher.LaunchFolderPathAsync(AppPaths.DataDir)) return;
                    }
                    catch (Exception) { }
                    feedback.Text = "暂时无法打开数据文件夹。请确认数据盘已连接。";
                };
                var body = new TextBlock { Text = brief, IsTextSelectionEnabled = true,
                    TextWrapping = TextWrapping.Wrap, LineHeight = 24 };
                var preview = new HyperlinkButton { Content = "预览完整报告", Padding = new Thickness(0) };
                var records = new HyperlinkButton { Content = "签到记录", Padding = new Thickness(0) };
                var links = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16,
                    Children = { preview, records, directory } };
                var viewer = new ScrollViewer
                {
                    Content = body, MaxHeight = 288,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };
                HyperlinkButton? active = null;
                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = "本地运行状态",
                    Content = new StackPanel { Spacing = 12, Children = { viewer, feedback, links } },
                    PrimaryButtonText = "复制诊断信息", SecondaryButtonText = "重新检测",
                    CloseButtonText = "关闭", DefaultButton = ContentDialogButton.Primary
                };
                void Toggle(HyperlinkButton link)
                {
                    active = active == link ? null : link;
                    dialog.Title = active == records ? "签到记录" : "本地运行状态";
                    body.Text = active == preview ? report : active == records ? history : brief;
                    viewer.ChangeView(null, 0, null, true);
                    preview.Content = active == preview ? "返回摘要" : "预览完整报告";
                    records.Content = active == records ? "返回摘要" : "签到记录";
                }
                preview.Click += (_, _) => Toggle(preview);
                records.Click += (_, _) => Toggle(records);
                dialog.PrimaryButtonClick += (_, args) =>
                {
                    args.Cancel = true;
                    feedback.Text = DiagnosticClipboard.TryCopy(report)
                        ? "已复制完整报告。反馈时请附上出错前的操作。"
                        : "剪贴板暂时不可用。打开「预览完整报告」后可手动复制。";
                };
                if (await ShowSafeDialogAsync(dialog) != ContentDialogResult.Secondary) break;
            }
        }
        finally { button.IsEnabled = true; }
    }

    private async Task ShowBackupMessageAsync(string title, string text)
    {
        if (!IsLoaded) return;
        await ShowSafeDialogAsync(new ContentDialog
        {
            XamlRoot = XamlRoot, Title = title, Content = text, CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close
        });
    }

    private async Task<bool> DataAvailableAsync()
    {
        if (AppPaths.MissingDataDir == null && Directory.Exists(AppPaths.DataDir)) return true;
        await ShowBackupMessageAsync("暂时无法访问数据目录", "请接入原来的数据盘，然后重新打开启动器再试。");
        return false;
    }

    private async void OnBackupLocalClick(object sender, RoutedEventArgs e)
    {
        if (!BackupLocalButton.IsEnabled || !await DataAvailableAsync()) return;
        BackupLocalButton.IsEnabled = RestoreLocalButton.IsEnabled = false;
        BackupLocalButton.Content = "备份中…";
        try
        {
            var item = await Task.Run(() => AppPaths.Snapshots.Create());
            if (IsLoaded)
                App.GetService<INotificationService>().Show("本地备份已保存",
                    $"已保存 {item.Created:HH:mm} 的备份，可在「从备份恢复」中查看。", Messages.NotificationType.Success, 5000);
        }
        catch (Exception error)
        {
            var tip = LocalDiagnostics.Advice(LocalDiagnostics.Remember(error, Probe.手动备份));
            await ShowBackupMessageAsync("暂时无法完成备份", $"{tip.Reason}。{tip.Action}\n\n已有备份仍然保留。");
        }
        finally
        {
            BackupLocalButton.Content = "立即备份";
            BackupLocalButton.IsEnabled = RestoreLocalButton.IsEnabled = true;
        }
    }

    private async void OnRestoreLocalClick(object sender, RoutedEventArgs e)
    {
        if (!RestoreLocalButton.IsEnabled || !await DataAvailableAsync()) return;
        BackupLocalButton.IsEnabled = RestoreLocalButton.IsEnabled = false;
        try
        {
            var snapshots = AppPaths.Snapshots;
            var choices = await Task.Run(snapshots.List);
            if (!IsLoaded) return;
            if (choices.Count == 0)
            {
                await ShowBackupMessageAsync("还没有本机备份", "点击「立即备份」即可保存当前设置和记录。下次升级时也会自动备份。");
                return;
            }
            var list = new ComboBox
            {
                Header = "备份时间与类型", HorizontalAlignment = HorizontalAlignment.Stretch,
                ItemsSource = choices.Select(item => item.Display).ToList(), SelectedIndex = 0
            };
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "从备份恢复",
                Content = new StackPanel
                {
                    Spacing = 14,
                    Children =
                    {
                        list,
                        new TextBlock { Text = "将恢复备份中已有的界面与签到偏好、插件配置和预设、背包目标，以及祈愿、游戏时长、成就与挑战记录。背包库存以当前记录为准。", TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = "请先结束正在进行的操作。启动器将重启，先备份当前数据，再覆盖同名记录。登录状态和插件信任设置会保留。", TextWrapping = TextWrapping.Wrap }
                    }
                },
                PrimaryButtonText = "恢复并重启", CloseButtonText = "取消", DefaultButton = ContentDialogButton.Close
            };
            if (await ShowSafeDialogAsync(dialog) != ContentDialogResult.Primary || list.SelectedIndex < 0 || !IsLoaded) return;
            var target = choices[list.SelectedIndex].Name;
            RestoreLocalButton.Content = "准备恢复…";
            await Task.Run(() => snapshots.Request(target));
            if (AppRestartHelper.TryRestart()) return;
            snapshots.Cancel();
            await ShowBackupMessageAsync("未能重启启动器", "本次恢复已取消。请退出后重新打开启动器，再选择备份。");
        }
        catch (Exception error)
        {
            LocalDiagnostics.Remember(error, Probe.请求恢复);
            await ShowBackupMessageAsync("暂时无法读取备份", "请确认文件未被移动，并使用创建备份时的 Windows 账户。可以尝试选择另一份备份。");
        }
        finally
        {
            RestoreLocalButton.Content = "选择备份";
            BackupLocalButton.IsEnabled = RestoreLocalButton.IsEnabled = true;
        }
    }
}
