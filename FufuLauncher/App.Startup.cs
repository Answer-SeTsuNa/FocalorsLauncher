/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using FufuLauncher.Services.Background;
using FufuLauncher.ViewModels;
using Microsoft.UI.Xaml;

namespace FufuLauncher;

public partial class App
{
    #region Startup

    protected async override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            base.OnLaunched(args);
            DebugLog.Info("App.Startup", "App startup begin");

            _mainDispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();


            Views.MigrationWindow? recovery = null;
            if (_migrationAdvice != null)
            {
                recovery = new Views.MigrationWindow();
                if (!await recovery.ResolveAsync(_migrationAdvice))
                {
                    Exit();
                    return;
                }
            }
            var snapshot = await Task.Run(AppPaths.PrepareForStartup);
            if (snapshot == SnapshotResult.MissingDisk)
            {
                var storage = new Views.MigrationWindow();
                var decision = storage.WaitForStorageAsync();
                recovery?.Finish();
                recovery = storage;
                if (!await decision)
                {
                    Exit();
                    return;
                }
                snapshot = storage.StorageResult;
            }
            InitializeProfileServices();

            var settings = GetService<ILocalSettingsService>();
            LocalDiagnostics.Mark(Probe.设置加载);
            settings.StartBackgroundLoad();
            if (await settings.ReadSettingAsync(LocalSettingsService.IsTelemetryEnabledKey) is not false)
                await TelemetryOptIn.SaveUserChoiceAsync(settings, false);

            LocalDiagnostics.Mark(Probe.插件初始化);
            await GetService<LightweightPluginService>().InitializeAsync();
            await GetService<ConstraintService>().InitializeAsync();
            await GetService<QuickFpsHotkeyService>().InitializeAsync();

            LocalDiagnostics.Mark(Probe.资源检查);
            await VerifyResourceFilesAsync();

            LocalDiagnostics.Mark(Probe.语言和主题);
            await ApplyLanguageSettingAsync();
            await PluginContentTranslationService.Instance.InitializeAsync();

            if (!AppPaths.IsFirstRun &&
                await LocalAgreementConsent.IsAcceptedAsync(GetService<ILocalSettingsService>()))
            {
                await SetDefaultThemeAsync();
            }
            else
            {
                WeakReferenceMessenger.Default.Register<Messages.AgreementAcceptedMessage>(this, (r, m) =>
                {
                    WeakReferenceMessenger.Default.Unregister<Messages.AgreementAcceptedMessage>(r);
                    _mainDispatcherQueue.TryEnqueue(async () =>
                    {
                        await SetDefaultThemeAsync();
                        await RefreshPluginConfigBaselineAsync();
                        StartAccountSyncIfNeeded();
                        // Imported redemption orders must not run automatically.
                    });
                });
            }

            var accountManager = GetService<AccountManager>();
            LocalDiagnostics.Mark(Probe.账号初始化);
            await accountManager.InitializeAsync();
            LocalDiagnostics.Mark(Probe.主窗口);
            MainWindow = new MainWindow();
            _cpuUsageMonitor = new ProcessCpuUsageMonitor(_mainDispatcherQueue, GetService<ILocalSettingsService>());
            _cpuUsageMonitor.Start();
            if (MainWindow is MainWindow mainWindow)
            {
                await mainWindow.InitializeWindowSizeAsync();
            }

            var activationService = GetService<IActivationService>();
            LocalDiagnostics.Mark(Probe.激活窗口);
            await activationService.ActivateAsync(args);
            // Closing the only WinUI window would end the process. Hand off to the main window first.
            recovery?.Finish();
            ReportSnapshotResult(snapshot);

            _ = GetService<PluginConfigGuardService>();

            DebugLog.Info("App.Startup", "App main window activated");

            var shouldRunBackgroundTasks = !AppPaths.IsFirstRun &&
                                           !(MainWindow is MainWindow mw && mw.IsAgreementShowing);
            if (shouldRunBackgroundTasks)
            {
                StartAccountSyncIfNeeded();

                // Imported redemption orders must not run automatically.

                _ = Task.Run(RefreshPluginConfigBaselineAsync);

                if (!LocalProfile.Preview) _ = Task.Run(PlayStartupSoundDelayedAsync);

                _ = Task.Run(async () => await GetService<ConstraintService>().RefreshAsync());

                _ = Task.Run(CheckStoragePathsAsync);

                if (accountManager.StorageWarning != null) _ = ReportAccountStorageWarningAsync();

                // Local edition: SyncStartupRegistrationAsync is not scheduled.

                ProcessStartupLaunchArguments();
            }

            if (LocalProfile.Preview)
                File.WriteAllText(Path.Combine(LocalProfile.Root, "preview.ready"), "Ready");
            LocalDiagnostics.Mark(Probe.启动完成);
            DebugLog.Info("App.Startup", "App startup complete");
        }
        catch (Exception ex)
        {
            await ReportFatalAsync(ex);
        }
    }

    private static void ReportSnapshotResult(SnapshotResult result)
    {
        var text = result switch
        {
            SnapshotResult.Restored => "已恢复选中的设置和记录。恢复前的数据也已备份。",
            SnapshotResult.Recovered => "上次恢复被中断，已处理未完成的操作。请检查当前配置。",
            SnapshotResult.RestoreFailed => "未能恢复，已保留原数据。请检查磁盘空间和文件占用，或选择另一份本机备份。",
            SnapshotResult.BackupFailed => "升级前备份未完成。请检查数据盘、文件权限和剩余空间，再到「设置 → 本地状态」手动备份。",
            _ => null
        };
        if (text == null) return;
        GetService<INotificationService>().Show("本地备份", text, result == SnapshotResult.Restored
            ? Messages.NotificationType.Success : Messages.NotificationType.Warning, 10000);
    }

    private static void StartAccountSyncIfNeeded()
    {
        if (!LocalProfile.Preview && GetService<AccountManager>().GetAllAccounts().Count > 0)
            _ = Task.Run(RegisterOrUpdateDeviceFingerprintAsync);
    }

    private static async Task RegisterOrUpdateDeviceFingerprintAsync()
    {
        try
        {
            var result = await GetService<Services.MiHoYo.Fingerprint.DeviceFpService>()
                .WaitStartupSyncAsync();

            if (result.Outcome is not Services.MiHoYo.Fingerprint.DeviceFpService.FingerprintSyncOutcome.Failed)
            {
                return;
            }

            DebugLog.Info("App.Startup",
                $"[DeviceFp] Startup sync failed (hadFingerprint={result.HadFingerprint}): {result.Error}");
            var notificationService = GetService<INotificationService>();
            if (result.HadFingerprint)
            {
                notificationService.Show(
                    "DeviceFp_UpdateFailedTitle".GetLocalized(),
                    "DeviceFp_UpdateFailedMessage".GetLocalized(),
                    Messages.NotificationType.Warning,
                    8000);
            }
            else
            {
                notificationService.Show(
                    "DeviceFp_RegisterFailedTitle".GetLocalized(),
                    "DeviceFp_RegisterFailedMessage".GetLocalized(),
                    Messages.NotificationType.Error,
                    8000);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"[DeviceFp] Startup registration/update failed: {ex.Message}");
        }
    }

    private static async Task RefreshPluginConfigBaselineAsync()
    {
        try
        {
            await GetService<PluginConfigGuardService>().RefreshBaselineAsync();
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"[PluginConfigGuard] Baseline refresh failed: {ex.Message}");
        }
    }

    private async Task ReportAccountStorageWarningAsync()
    {
        try
        {
            var warning = GetService<AccountManager>().StorageWarning;
            if (warning == null)
                return;

            DebugLog.Warn("App.Startup",
                $"[AccountManager] Account storage unavailable: {warning.Path} ({warning.Reason})");

            LocalDiagnostics.Mark(Probe.账号存储异常);
            var notification = new Messages.NotificationMessage(
                "AccountStorage_UnavailableTitle".GetLocalized(),
                "暂时无法打开账号数据。请确认数据盘已连接，并检查文件夹权限后重启。",
                Messages.NotificationType.Warning,
                0);

            await Task.Delay(1200);

            _mainDispatcherQueue.TryEnqueue(() => WeakReferenceMessenger.Default.Send(notification));
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"[AccountManager] Startup account storage report failed: {ex.Message}");
        }
    }

    private async Task SetDefaultThemeAsync()
    {
        try
        {
            var localSettings = GetService<ILocalSettingsService>();
            var isThemeInitialized = await localSettings.ReadSettingAsync("IsThemeInitialized");

            if (isThemeInitialized == null)
            {
                DebugLog.Info("App.Startup", "Initializing default theme to Dark.");
                var themeService = GetService<IThemeSelectorService>();

                await themeService.SetThemeAsync(ElementTheme.Dark);

                await localSettings.SaveSettingAsync("IsThemeInitialized", true);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"Failed to set default theme: {ex.Message}");
        }
    }

    private static async Task SyncStartupRegistrationAsync()
    {
        try
        {
            var settingsService = GetService<ILocalSettingsService>();
            var startupJson = await settingsService.ReadSettingAsync(LocalSettingsService.IsStartupEnabledKey);
            var requestedEnabled = startupJson != null && Convert.ToBoolean(startupJson);

            if (requestedEnabled || StartupManager.IsRegistered())
            {
                StartupManager.ResolveEnabledState(requestedEnabled);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"[App] Failed to sync startup registry entry: {ex.Message}");
        }
    }

    private async Task VerifyResourceFilesAsync()
    {
        try
        {
            var resourceManager = new Microsoft.Windows.ApplicationModel.Resources.ResourceManager();

            var resourceMap = resourceManager.MainResourceMap;

            var resourceCandidate = resourceMap.GetValue("Resources/AppDisplayName");

            if (resourceCandidate != null)
            {
                var test = resourceCandidate.ValueAsString;
                DebugLog.Info("App.Startup", $"Resource load succeeded: {test}");
            }
            else
            {
                DebugLog.Info("App.Startup", "Warning: resource AppDisplayName not found");
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"Resource load failed critically: {ex.Message}");
        }
    }

    private async Task ApplyLanguageSettingAsync()
    {
        try
        {
            var localSettingsService = GetService<ILocalSettingsService>();
            var languageValue = await localSettingsService.ReadSettingAsync("AppLanguage");

            DebugLog.Info("App.Startup",
                $"[App] ApplyLanguageSettingAsync: raw value='{languageValue}' (type={languageValue?.GetType().Name ?? "null"})");

            var language = languageValue != null && int.TryParse(languageValue.ToString(), out var languageCode)
                ? (AppLanguage)languageCode
                : AppLanguage.Default;
            var culture = LanguagePreferenceResolver.Resolve(
                language,
                Windows.System.UserProfile.GlobalizationPreferences.Languages);

            DebugLog.Info("App.Startup", $"[App] ApplyLanguageSettingAsync: language={language}, culture='{culture}'");
            ResourceExtensions.SetLanguage(culture);
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"[App] ApplyLanguageSettingAsync ERROR: {ex.Message}");
        }
    }

    private void ApplyLanguageSetting()
    {
        try
        {
            var localSettingsService = GetService<ILocalSettingsService>();
            var languageValue = localSettingsService.ReadSettingAsync("AppLanguage").Result;

            if (languageValue != null)
            {
                if (!int.TryParse(languageValue.ToString(), out var languageCode))
                    return;

                var culture = LanguagePreferenceResolver.Resolve(
                    (AppLanguage)languageCode,
                    Windows.System.UserProfile.GlobalizationPreferences.Languages);
                Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = culture;
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("App.Startup", $"Failed to apply language setting: {ex.Message}");
        }
    }

    #endregion
}
