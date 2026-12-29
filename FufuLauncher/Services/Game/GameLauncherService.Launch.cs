using System.Diagnostics;
using System.Text;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;
using FufuLauncher.Services.GameServer;

namespace FufuLauncher.Services;

public partial class GameLauncherService
{
    private const string LaunchLogModule = "GameLauncherService.Launch";

    public async Task<LaunchResult> LaunchGameAsync(CancellationToken cancellationToken = default,
        Func<PluginTrustInfo, Task<bool>>? requestTrust = null)
    {
        var result = new LaunchResult
            { Success = false, ErrorMessage = "LaunchErr_UnknownError".GetLocalized(), DetailLog = "" };
        var logBuilder = new LaunchFlowLog();
        string gamePath = null;
        List<string> processNames = null;

        try
        {
            LocalDiagnostics.Mark(Probe.启动游戏);
            logBuilder.AppendLine("[LaunchFlow] Starting game");

            gamePath = GetGamePath();
            logBuilder.AppendLine($"[LaunchFlow] Game path: '{gamePath}'");

            if (string.IsNullOrEmpty(gamePath) || !Directory.Exists(gamePath))
            {
                LocalDiagnostics.Mark(Probe.游戏路径无效);
                result.ErrorMessage = "LaunchErr_InvalidGamePath".GetLocalized();
                logBuilder.AppendLine($"[LaunchFlow] Error: invalid game path '{gamePath}'");
                result.DetailLog = logBuilder.ToString();
                return result;
            }

            using var lease = await GameServerOperation.EnterAsync(gamePath, cancellationToken,
                requireClosed: false, access: GameDirectoryAccess.GameFiles);
            DisableIncompatiblePlugins(logBuilder);

            var exeNames = await GameExeManager.GetExeNamesAsync();
            processNames = exeNames.Select(Path.GetFileNameWithoutExtension).ToList();
            var foundExes = exeNames.Where(name => File.Exists(Path.Combine(gamePath, name))).ToList();

            if (foundExes.Count == 0)
            {
                LocalDiagnostics.Mark(Probe.找不到游戏程序);
                result.ErrorMessage =
                    string.Format("LaunchErr_ExeNotFound".GetLocalized(), string.Join("\n", exeNames));
                logBuilder.AppendLine(
                    $"[LaunchFlow] Error: no game executable found in '{gamePath}' (expected: {string.Join(", ", exeNames)})");
                result.DetailLog = logBuilder.ToString();
                return result;
            }

            if (foundExes.Count > 1 && exeNames.Count > 1)
            {
                LocalDiagnostics.Mark(Probe.多个游戏程序);
                result.ErrorMessage = "LaunchErr_MultipleExeFound".GetLocalized();
                logBuilder.AppendLine(
                    $"[LaunchFlow] Error: multiple game executables found: {string.Join(", ", foundExes)}");
                result.DetailLog = logBuilder.ToString();
                return result;
            }

            var gameExePath = Path.Combine(gamePath, foundExes.First());
            logBuilder.AppendLine($"[LaunchFlow] Game executable: '{gameExePath}'");

            var config = await _gameConfigService.LoadGameConfigAsync(gamePath);
            if (config == null)
            {
                LocalDiagnostics.Mark(Probe.游戏配置读取失败);
                result.ErrorMessage = "LaunchErr_CannotLoadConfig".GetLocalized();
                logBuilder.AppendLine("[LaunchFlow] Error: failed to load game config");
                result.DetailLog = logBuilder.ToString();
                return result;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return BuildCancelledResult(logBuilder);
            }

            // 本地版：检测到离线插件 DLL 与注入模块时走注入启动，否则回退为普通启动。
            var gameStarted = false;
            var injectionModule = "DLL";
            string? targetDllPath = null;
            var useInjection = false;

            if (!await GetUseInjectionAsync())
            {
                LocalDiagnostics.Mark(Probe.插件开关关闭);
                logBuilder.AppendLine("[LaunchFlow] Plugin injection disabled by user, using normal launch");
            }
            else if (File.Exists(Path.Combine(AppContext.BaseDirectory, "Launcher.dll")))
            {
                targetDllPath = PluginInjectionResolver.ResolvePrimaryDllPath(
                    LightweightPluginService.PluginsDir,
                    _lightweightPluginService.IsLightweightMode,
                    isPluginUsable: PluginGameVersionGuard.IsPluginUsable);

                if (!string.IsNullOrEmpty(targetDllPath) && File.Exists(targetDllPath))
                {
                    useInjection = true;
                    logBuilder.AppendLine($"[LaunchFlow] Plugin injection enabled, primary DLL: '{targetDllPath}'");

                    var conflictResult = BlockInjectionForPluginDllConflicts(logBuilder);
                    if (conflictResult != null)
                    {
                        LocalDiagnostics.Mark(Probe.插件冲突);
                        return conflictResult;
                    }

                    var injectionModuleObj = await _localSettingsService.ReadSettingAsync("InjectionModule");
                    injectionModule = injectionModuleObj?.ToString() ?? "DLL";
                    logBuilder.AppendLine($"[LaunchFlow] Injection module: {injectionModule}");
                }
                else
                {
                    LocalDiagnostics.Mark(Probe.未找到可用插件);
                    logBuilder.AppendLine("[LaunchFlow] No usable plugin DLL found, falling back to normal launch");
                }
            }
            else
            {
                LocalDiagnostics.Mark(Probe.缺少启动组件);
                logBuilder.AppendLine("[LaunchFlow] Launcher.dll not found, falling back to normal launch");
            }

            // Resolve the complete set before account preparation. Only the interactive
            // launcher may request consent, and no file handles are held across the dialog.
            if (useInjection)
            {
                var pending = await Task.Run(() =>
                {
                    using var review = PluginTrustService.Current.CheckActive(targetDllPath, injectionModule == "EXE");
                    return review.Reviews.ToArray();
                }, cancellationToken);
                var failed = pending.FirstOrDefault(item =>
                    item.State is PluginTrustState.Invalid or PluginTrustState.InvalidOfficial);
                if (failed != null) return BlockUnverifiedPlugin(failed, logBuilder);
                foreach (var item in pending.Where(item => !item.Allowed))
                {
                    if (requestTrust == null) return BlockUnverifiedPlugin(item, logBuilder);
                    if (cancellationToken.IsCancellationRequested || !await requestTrust(item))
                        return BuildCancelledResult(logBuilder);
                }
                cancellationToken.ThrowIfCancellationRequested();
            }

            await ApplyGenshinHDRConfigAsync(logBuilder);

            string? authTicket = null;
            bool usingHoyolabAccount = await GetUsingHoyolabAccountAsync();
            if (usingHoyolabAccount)
            {
                logBuilder.AppendLine("[LaunchFlow] Miyoushe/HoyoLAB account launch enabled");
                var activeAccountId = _accountManager.ActiveAccountId;
                if (!string.IsNullOrEmpty(activeAccountId))
                {
                    bool isOversea = activeAccountId.StartsWith("os", StringComparison.OrdinalIgnoreCase);

                    bool isBilibili = false;
                    try
                    {
                        var configIniPath = Path.Combine(gamePath, "config.ini");
                        if (File.Exists(configIniPath))
                        {
                            isBilibili = _gameServerConfigurationService.TryDetectCurrentScheme(gamePath)?.Channel
                                         == Models.GameServer.ChannelType.Bili;
                        }
                    }
                    catch
                    {
                    }

                    bool isGameOversea =
                        _gameServerConfigurationService.TryDetectCurrentScheme(gamePath)?.IsOversea == true;

                    if (isBilibili)
                    {
                        logBuilder.AppendLine("[LaunchFlow] Bilibili channel, skipping AuthTicket");
                    }
                    else if (isOversea && !isGameOversea)
                    {
                        logBuilder.AppendLine("[LaunchFlow] Overseas account with CN game, skipping AuthTicket");
                        WeakReferenceMessenger.Default.Send(new NotificationMessage(
                            "HoyolabAccount_ServerMismatch_Title".GetLocalized(),
                            "HoyolabAccount_ServerMismatch_OverseaMsg".GetLocalized(),
                            NotificationType.Warning,
                            5000));
                    }
                    else if (!isOversea && isGameOversea)
                    {
                        logBuilder.AppendLine("[LaunchFlow] CN account with overseas game, skipping AuthTicket");
                        WeakReferenceMessenger.Default.Send(new NotificationMessage(
                            "HoyolabAccount_ServerMismatch_Title".GetLocalized(),
                            "HoyolabAccount_ServerMismatch_CnMsg".GetLocalized(),
                            NotificationType.Warning,
                            5000));
                    }
                    else
                    {
                        _registrySnapshot.TakeSnapshot(isOversea);
                        logBuilder.AppendLine("[LaunchFlow] Registry snapshot saved");

                        var ticketResult = await _authTicketService.CreateAuthTicketAsync(activeAccountId);
                        if (ticketResult.Success)
                        {
                            authTicket = ticketResult.Ticket;
                            logBuilder.AppendLine($"[LaunchFlow] AuthTicket acquired (length: {authTicket.Length})");
                        }
                        else
                        {
                            logBuilder.AppendLine(
                                $"[LaunchFlow] AuthTicket creation failed: {ticketResult.ErrorMessage}");
                            WeakReferenceMessenger.Default.Send(new NotificationMessage(
                                "HoyolabAccount_EnableFailed_Title".GetLocalized(),
                                "HoyolabAccount_EnableFailed_Message".GetLocalized(),
                                NotificationType.Warning,
                                5000));
                        }
                    }
                }
                else
                {
                    logBuilder.AppendLine("[LaunchFlow] No Miyoushe/HoyoLAB account selected, skipping AuthTicket");
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return BuildCancelledResult(logBuilder);
            }

            var arguments = BuildLaunchArguments(config, authTicket).ToString();
            logBuilder.AppendLine("[Local] Launch arguments omitted from logs for privacy.");

            if (cancellationToken.IsCancellationRequested) return BuildCancelledResult(logBuilder);

            if (useInjection)
            {
                var targetDll = targetDllPath!;
                logBuilder.AppendLine($"[LaunchFlow] Preparing DLL injection: '{targetDll}'");

                try
                {
                    var fileInfo = new FileInfo(targetDll);
                    if (fileInfo.Length < 10 * 1024)
                    {
                        logBuilder.AppendLine(
                            $"[LaunchFlow] Warning: plugin DLL may be corrupted (size: {fileInfo.Length} bytes)");
                        WeakReferenceMessenger.Default.Send(new NotificationMessage(
                            "LaunchErr_PluginDamagedTitle".GetLocalized(),
                            "Plugin_Corrupted_Content".GetLocalized(),
                            NotificationType.Warning,
                            6000));
                    }
                }
                catch (Exception ex)
                {
                    logBuilder.AppendLine($"[LaunchFlow] Plugin DLL size check failed: {ex.Message}");
                }

                // Check again after any user interaction and keep verified code read-only until handoff.
                using var trust = await Task.Run(() =>
                    PluginTrustService.Current.CheckActive(targetDll, injectionModule == "EXE"), cancellationToken);
                if (trust.Blocked is { } blocked) return BlockUnverifiedPlugin(blocked, logBuilder);
                if (cancellationToken.IsCancellationRequested) return BuildCancelledResult(logBuilder);

                LocalDiagnostics.Mark(Probe.带插件启动);
                if (injectionModule == "EXE")
                {
                    gameStarted = await LaunchViaExeModuleAsync(gameExePath, arguments, logBuilder);
                }
                else
                {
                    var elevatedResult = await LaunchViaElevatedProcessAsync(gameExePath, targetDll, 0,
                        arguments, logBuilder, cancellationToken);
                    gameStarted = elevatedResult.Started;
                    if (!gameStarted && !string.IsNullOrWhiteSpace(elevatedResult.Failure))
                    {
                        result.ErrorMessage = elevatedResult.Failure!;
                    }
                }
            }
            else
            {
                LocalDiagnostics.Mark(Probe.普通启动);
                gameStarted = StartGameNormally(gameExePath, arguments, gamePath, logBuilder);
            }

            if (!gameStarted) LocalDiagnostics.Mark(Probe.启动请求失败);
            if (gameStarted)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    logBuilder.AppendLine("[LaunchFlow] Launch cancelled by user, cleaning up game processes");
                    KillGameProcesses(processNames, gamePath);
                    return BuildCancelledResult(logBuilder);
                }

                logBuilder.AppendLine("[LaunchFlow] Game process started, waiting for target PID");
                LocalDiagnostics.Mark(Probe.等待游戏进程);
                int gamePid = await WaitGenshinStartAsync(cancellationToken);

                if (cancellationToken.IsCancellationRequested)
                {
                    logBuilder.AppendLine("[LaunchFlow] Launch cancelled by user, cleaning up game processes");
                    KillGameProcesses(processNames, gamePath);
                    return BuildCancelledResult(logBuilder);
                }

                if (gamePid > 0)
                {
                    _quickFpsHotkeyService.NotifyGameStarted();
                    await CheckAndLaunchFpsOverlayAsync(logBuilder, gamePid);
                    await CheckAndLaunchScreenshotServiceAsync(logBuilder, gamePid);

                    if (_registrySnapshot.HasSnapshot)
                    {
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                var proc = Process.GetProcessById(gamePid);
                                await proc.WaitForExitAsync();
                            }
                            catch
                            {
                            }
                            finally
                            {
                                _registrySnapshot.RestoreSnapshot();
                                DebugLog.Info("GameLauncherService.Launch",
                                    "[LaunchFlow] Game exited, registry snapshot restored");
                            }
                        });
                    }

                    LocalDiagnostics.Mark(Probe.已检测到游戏进程);
                    result.BetterGIStartup = _betterGI.LaunchBetterGIAsync(gamePid, cancellationToken);
                    result.Success = true;
                    result.ErrorMessage = "";
                }
                else
                {
                    result.Success = false;
                    LocalDiagnostics.Mark(Probe.等待进程超时);
                    result.ErrorMessage = "LaunchErr_LaunchTimeout".GetLocalized();
                }
            }

            result.DetailLog = logBuilder.ToString();
            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (processNames != null && !string.IsNullOrEmpty(gamePath))
            {
                logBuilder.AppendLine("[LaunchFlow] Launch cancelled by user, cleaning up game processes");
                KillGameProcesses(processNames, gamePath);
            }

            return BuildCancelledResult(logBuilder);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Trace.Add(Probe.游戏启动异常, ex);
            result.ErrorMessage = string.Format("LaunchErr_FatalError".GetLocalized(), ex.Message);
            result.DetailLog = $"[LaunchFlow] Unhandled exception: {ex}";
            DebugLog.Error(LaunchLogModule, "[LaunchFlow] Unhandled exception", ex);
            return result;
        }
    }

    private LaunchResult BlockUnverifiedPlugin(PluginTrustInfo item, LaunchFlowLog logBuilder)
    {
        LocalDiagnostics.Mark(Probe.插件信任拦截);
        logBuilder.AppendLine($"[LaunchFlow] Local plugin trust check blocked launch ({item.State})");
        RestoreLaunchSnapshot(logBuilder);
        return new LaunchResult { Success = false, ErrorMessage = item.Message, DetailLog = logBuilder.ToString() };
    }

    private void RestoreLaunchSnapshot(LaunchFlowLog logBuilder)
    {
        if (_registrySnapshot.HasSnapshot)
        {
            try
            {
                _registrySnapshot.RestoreSnapshot();
                logBuilder.AppendLine("[LaunchFlow] Registry snapshot restored");
            }
            catch (Exception ex)
            {
                logBuilder.AppendLine($"[LaunchFlow] Registry snapshot restore failed: {ex.Message}");
            }
        }
    }

    private LaunchResult BuildCancelledResult(LaunchFlowLog logBuilder)
    {
        LocalDiagnostics.Mark(Probe.启动取消);
        logBuilder.AppendLine("[LaunchFlow] Launch cancelled by user, launch flow terminated");

        RestoreLaunchSnapshot(logBuilder);
        var result = new LaunchResult
        {
            Success = false,
            Cancelled = true,
            ErrorMessage = string.Empty,
            DetailLog = logBuilder.ToString()
        };
        return result;
    }

    private sealed class LaunchFlowLog
    {
        private readonly StringBuilder _detail = new();

        public void AppendLine(string line)
        {
            _detail.AppendLine(line);
            DebugLog.Info(LaunchLogModule, line);
        }

        public override string ToString() => _detail.ToString();
    }
}
