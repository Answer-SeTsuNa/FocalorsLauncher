/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using FufuLauncher.Helpers;
using FufuLauncher.Services.Background;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;

namespace FufuLauncher;

public partial class App : Application
{
    #region Core

    public IHost Host { get; private set; } = null!;
    private readonly MigrationAdvice? _migrationAdvice;

    public static T GetService<T>()
        where T : class
    {
        if ((App.Current as App)!.Host.Services.GetService(typeof(T)) is not T service)
        {
            throw new ArgumentException($"{typeof(T)} needs to be registered in ConfigureServices within App.xaml.cs.");
        }

        return service;
    }

    public static WindowEx MainWindow
    {
        get;
        private set;
    }


    public static ViewModels.AppLanguage? FirstRunSelectedLanguage
    {
        get;
        set;
    }

    public static UIElement? AppTitlebar
    {
        get;
        set;
    }

    private static Microsoft.UI.Dispatching.DispatcherQueue _mainDispatcherQueue = null!;
    private ProcessCpuUsageMonitor? _cpuUsageMonitor;

    public App()
    {
        LocalDiagnostics.Mark(Probe.旧数据导入);
        _migrationAdvice = MigrationRecovery.TryPrepare();
        AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
        UnhandledException += App_UnhandledException;

        TaskScheduler.UnobservedTaskException += TaskScheduler_UnobservedTaskException;

        LocalDiagnostics.Mark(Probe.界面初始化);
        InitializeComponent();
    }

    // Do not create the destination folder or open databases until the user decides.
    private async Task<SnapshotResult> InitializeProfileAsync()
    {
        LocalDiagnostics.Mark(Probe.数据目录);
        Helpers.AppPaths.EnsureDirectories();
        LocalDiagnostics.Mark(Probe.数据备份恢复);
        var snapshot = await Task.Run(() =>
            AppPaths.Snapshots.Prepare(LocalDiagnostics.Version, AppPaths.MissingDataDir != null));

        string userDataFolder = Path.Combine(Helpers.AppPaths.CacheDir, "WebView2Data");
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", userDataFolder);

        try
        {
            string oldPri = Path.Combine(AppContext.BaseDirectory, "resources.pri");
            if (File.Exists(oldPri))
            {
                File.Delete(oldPri);
                DebugLog.Info("App", "[App] Removed leftover resources.pri");
            }
        }
        catch
        {
        }

        var appInstance = AppInstance.GetCurrent();
        appInstance.Activated += App_Activated!;

        LocalDiagnostics.Mark(Probe.服务初始化);
        Host = CreateHost();
        CleanupOldSettings();
        Services.GameServer.GameServerCacheMaintenance.CleanLegacyCaches();
        return snapshot;
    }

    private void App_Activated(object sender, AppActivationArguments e)
    {
        var trigger = ParseRedirectedTrigger(e);
        _mainDispatcherQueue?.TryEnqueue(() =>
        {
            MainWindow?.Activate();
            if (trigger != LaunchTriggerAction.None)
            {
                _ = TriggerGameUpdateOperationAsync(trigger);
            }
        });
    }

    private void CleanupOldSettings()
    {
        try
        {
            var filePath = Path.Combine(
                LocalProfile.Root, "ApplicationData", "LocalSettings.json"
            );

            if (File.Exists(filePath))
            {
                var content = File.ReadAllText(filePath);
                if (content.Contains("System.Private.CoreLib") || content.Contains("True") || content.Contains("False"))
                {
                    File.Delete(filePath);
                    DebugLog.Info("App", "Cleaned up old invalid settings file");
                }
            }
        }
        catch
        {
        }
    }

    #endregion
}