using FufuLauncher.Helpers;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FufuLauncher.Views;

public sealed partial class MigrationWindow : Window
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? _selected;
    private bool _busy;
    private bool _fresh;
    private string? _diagnostics;
    private bool _waitingForStorage;
    internal SnapshotResult StorageResult { get; private set; } = SnapshotResult.MissingDisk;

    public MigrationWindow()
    {
        InitializeComponent();
        Root.Loaded += (_, _) => Retry.Focus(FocusState.Programmatic);
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new DesktopAcrylicBackdrop();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico"));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsResizable = false;
        }
        AppWindow.Closing += (_, args) =>
        {
            if (_busy) args.Cancel = true;
            else _completion.TrySetResult(false);
        };
        Closed += (_, _) => _completion.TrySetResult(false);
    }

    internal Task<bool> ResolveAsync(MigrationAdvice advice)
    {
        Apply(advice);
        WindowManagerHelper.ResizeWithDpi(AppWindow, this, 552, 396);
        WindowManagerHelper.CenterWindowOnScreen(AppWindow, 552, 396);
        Activate();
        return _completion.Task;
    }

    internal Task<bool> WaitForStorageAsync()
    {
        _waitingForStorage = true;
        Title = "芙卡洛斯启动器 · 数据目录";
        SafetyTitle.Text = "已保留原来的数据位置";
        CopyImport.Visibility = Visibility.Collapsed;
        return ResolveAsync(StorageAdvice(retry: false));
    }

    private static MigrationAdvice StorageAdvice(bool retry) => AppPaths.StorageConfigUnavailable
        ? new("暂时无法读取数据位置", "请关闭占用配置文件的程序，或恢复原来的路径配置，再点「重试」。", false)
        : new(retry ? "仍然无法访问数据目录" : "暂时无法访问数据目录",
            retry ? "请检查磁盘连接、盘符和文件夹的读写权限，再点「重试」。"
                : "请接回数据盘，确认原文件夹可以读写，再点「重试」。", false);

    internal Task<bool> ShowProblemAsync(LocalIssue issue)
    {
        var tip = LocalDiagnostics.Advice(issue);
        Title = "芙卡洛斯启动器 · 运行提示";
        Reason.Text = tip.Reason;
        Guide.Text = tip.Action;
        SafetyTitle.Text = $"诊断编号　{tip.Code}";
        Consequence.Text = "复制内容含故障步骤和调用位置，不含账号、路径和日志原文。";
        Fresh.Visibility = Locate.Visibility = CopyImport.Visibility = Visibility.Collapsed;
        _diagnostics = LocalDiagnostics.DeepFailure(issue);
        Retry.Content = "复制诊断信息";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Retry, "复制诊断信息");
        WindowManagerHelper.ResizeWithDpi(AppWindow, this, 552, 396);
        WindowManagerHelper.CenterWindowOnScreen(AppWindow, 552, 396);
        Activate();
        return _completion.Task;
    }

    private void Apply(MigrationAdvice advice)
    {
        _busy = false;
        CopyImport.Content = "复制诊断信息";
        Reason.Text = advice.Reason;
        Guide.Text = advice.Action;
        Consequence.Text = _waitingForStorage
            ? "为避免用旧账号签到，启动器会等到数据目录恢复后再读取账号。"
            : advice.AllowFresh
            ? "使用新配置后，需要重新登录，启动器也不会再自动导入旧数据。"
            : "可以先退出，处理好后再打开启动器。";
        Fresh.Visibility = advice.AllowFresh ? Visibility.Visible : Visibility.Collapsed;
        Locate.Visibility = advice.AllowLocation ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = Visibility.Visible;
        Progress.Visibility = Visibility.Collapsed;
        if (Root.IsLoaded) Retry.Focus(FocusState.Programmatic);
    }

    private async Task ContinueAsync()
    {
        if (_busy) return;
        _busy = true;
        Actions.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        if (_waitingForStorage)
        {
            ProgressText.Text = "正在检查数据目录…";
            try
            {
                StorageResult = await Task.Run(AppPaths.PrepareForStartup);
                if (StorageResult == SnapshotResult.MissingDisk)
                {
                    Apply(StorageAdvice(retry: true));
                    return;
                }
                ProgressText.Text = "正在打开启动器…";
                _completion.TrySetResult(true);
            }
            catch (Exception error)
            {
                LocalDiagnostics.Remember(error);
                Apply(new("暂时无法打开数据目录", "请确认文件未被占用，磁盘空间充足，再点「重试」。", false));
            }
            return;
        }
        ProgressText.Text = _fresh ? "正在创建新配置…" : "正在导入旧数据…";
        var advice = await Task.Run(() => MigrationRecovery.TryPrepare(selected: _selected, fresh: _fresh));
        if (advice != null) { Apply(advice); return; }
        ProgressText.Text = "正在打开启动器…";
        _completion.TrySetResult(true);
    }

    internal void Finish()
    {
        _busy = false;
        Close();
    }

    private void CopyImport_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _diagnostics != null) return;
        var report = LocalDiagnostics.Render(
            $"芙卡洛斯启动器 V{LocalDiagnostics.Version}　旧数据导入未完成。请先保留旧数据，按当前窗口提示操作。",
            LocalDiagnostics.Trace.Snapshot());
        CopyImport.Content = DiagnosticClipboard.TryCopy(report) ? "已复制诊断信息" : "复制失败，点此重试";
    }

    private async void Retry_Click(object sender, RoutedEventArgs e)
    {
        if (_diagnostics == null) { await ContinueAsync(); return; }
        Consequence.IsTextSelectionEnabled = true;
        Consequence.Text = DiagnosticClipboard.TryCopy(_diagnostics)
            ? "已复制诊断信息。反馈时请附上出错前的操作。"
            : _diagnostics + "\n剪贴板不可用，可选中文字手动复制。";
    }
    private async void Fresh_Click(object sender, RoutedEventArgs e)
    {
        _fresh = true;
        await ContinueAsync();
    }
    private void Quit_Click(object sender, RoutedEventArgs e) => Close();

    private async void Locate_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        try
        {
            var picker = new FolderPicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null || _completion.Task.IsCompleted) return;
            _selected = folder.Path;
        }
        catch (Exception)
        {
            Guide.Text = "暂时无法打开文件夹选择窗口。请确认旧数据所在的磁盘已连接，再试一次。";
            return;
        }
        await ContinueAsync();
    }
}
