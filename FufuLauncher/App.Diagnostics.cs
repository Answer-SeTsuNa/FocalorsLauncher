/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Net.Sockets;
using System.Runtime.InteropServices;
using FufuLauncher.Helpers;

namespace FufuLauncher;

public partial class App
{
    #region Crash Handling

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    public static extern int MessageBox(IntPtr hWnd, string text, string caption, uint type);

    private const uint MB_OK = 0x00000000;
    private const uint MB_ICONERROR = 0x00000010;

    private int _showingFatal;
    private long _lastBackgroundNotice;

    // The dispatcher is unavailable on process termination or before XAML loads.
    internal static void ReportWithoutWindow(Exception? error, bool capture = true)
    {
        try
        {
            if (capture) LocalDiagnostics.Fatal(Probe.进程异常, error);
            var issue = capture ? LocalDiagnostics.Remember(error, Probe.进程异常) : LocalDiagnostics.Identify(error);
            var tip = LocalDiagnostics.Advice(issue);
            var message = $"{tip.Reason}\n\n{tip.Action}\n\n{LocalDiagnostics.CompactFailure(issue)}\n按 Ctrl+C 复制此提示。";
            if (!LocalProfile.Preview) MessageBox(IntPtr.Zero, message, "芙卡洛斯启动器 · 运行提示", MB_OK | MB_ICONERROR);
        }
        catch (Exception) { }
    }

    private async Task ReportFatalAsync(Exception? error)
    {
        if (Interlocked.Exchange(ref _showingFatal, 1) != 0) return;
        try
        {
            LocalDiagnostics.Fatal(Probe.界面异常, error);
            var issue = LocalDiagnostics.Remember(error, Probe.界面异常);
            LogException(issue, "Startup/UI");
            var window = new Views.MigrationWindow();
            await window.ShowProblemAsync(issue);
        }
        catch (Exception) { ReportWithoutWindow(error, capture: false); }
        finally { Environment.Exit(-1); }
    }

    private void TaskScheduler_UnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        var error = e.Exception.GetBaseException();
        if (error is SocketException or ObjectDisposedException or OperationCanceledException) return;
        var issue = LocalDiagnostics.Remember(error, Probe.后台任务);
        LogException(issue, "Background");
        if (LocalProfile.Preview || MainWindow == null || Host == null || _mainDispatcherQueue == null) return;
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastBackgroundNotice);
        if ((last != 0 && now - last < 60000) || Interlocked.CompareExchange(ref _lastBackgroundNotice, now, last) != last) return;
        _mainDispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                var tip = LocalDiagnostics.Advice(issue);
                GetService<Contracts.Services.INotificationService>().Show("后台任务未完成",
                    $"{tip.Reason}。{tip.Action}", Messages.NotificationType.Warning, 8000);
            }
            catch (Exception) { }
        });
    }

    private async void App_UnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (e.Exception is InvalidCastException ||
            (e.Exception is COMException comEx && comEx.HResult == unchecked((int)0x80000019))) return;
        await ReportFatalAsync(e.Exception);
    }

    private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var error = e.ExceptionObject as Exception;
        LogException(LocalDiagnostics.Identify(error), "Process");
        if (Interlocked.Exchange(ref _showingFatal, 1) == 0) ReportWithoutWindow(error);
        Environment.Exit(-1);
    }

    private static void LogException(LocalIssue issue, string source)
    {
        try
        {
            // A failed first run must not create a profile and suppress import on the next launch.
            if (!Directory.Exists(LocalProfile.Root)) return;
            var path = Path.Combine(LocalProfile.Root, "CrashLog.txt");
            var code = LocalDiagnostics.Advice(issue).Code;
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source} {code}\n");
        }
        catch (Exception) { }
    }

    #endregion
}
