using System.Diagnostics;
using FufuLauncher.Helpers;
using Microsoft.Win32;

namespace FufuLauncher.Services;

// Only the fixed BetterGI operation is supported. Never execute a path or a
// command supplied by a setting, a game or a protocol registration ourselves.
internal sealed class BetterGIStartup(Func<string, Task<object?>> read, Action<Probe> report)
{
    private readonly object _gate = new();
    private int _pendingPid;
    private Task _pending = Task.CompletedTask;

    internal Func<bool> AlreadyRunning { get; init; } = () => GameProcessHelper.HasRunningProcess("BetterGI");
    internal Func<bool> Registered { get; init; } = HasProtocol;
    internal Action<ProcessStartInfo> Open { get; init; } = info => Process.Start(info)?.Dispose();
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    internal static bool HasProtocol()
    {
        using var scheme = Registry.ClassesRoot.OpenSubKey("bettergi");
        if (scheme?.GetValue("URL Protocol") == null) return false;
        using var command = scheme.OpenSubKey(@"shell\open\command");
        return !string.IsNullOrWhiteSpace(command?.GetValue(null) as string) ||
               !string.IsNullOrWhiteSpace(command?.GetValue("DelegateExecute") as string);
    }

    internal Task LaunchBetterGIAsync(int gamePid, CancellationToken cancellationToken)
    {
        if (gamePid <= 0 || cancellationToken.IsCancellationRequested) return Task.CompletedTask;
        lock (_gate)
        {
            if (_pendingPid == gamePid && !_pending.IsCompleted) return _pending;
            _pendingPid = gamePid;
            // The shell can block while opening another application. Keep both
            // that and the optional delay outside the game launch / UI path.
            return _pending = Task.Run(() => RunAsync(gamePid, cancellationToken));
        }
    }

    private async Task<bool> EnabledAsync() =>
        Convert.ToBoolean(await read("IsBetterGIIntegrationEnabled").ConfigureAwait(false));

    private async Task RunAsync(int gamePid, CancellationToken token)
    {
        Probe outcome;
        try
        {
            outcome = await TryStartAsync(gamePid, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            outcome = Probe.BetterGI启动取消;
        }
        catch (Exception error)
        {
            // The game has already started. Never turn a companion failure
            // into a game launch error or show raw shell error messages.
            DebugLog.Info(nameof(BetterGIStartup), $"BetterGI start failed ({error.GetType().Name})");
            outcome = Probe.BetterGI启动失败;
        }
        Report(outcome);
    }

    private void Report(Probe outcome)
    {
        try { report(outcome); }
        catch (Exception error)
        {
            DebugLog.Info(nameof(BetterGIStartup), $"BetterGI notification failed ({error.GetType().Name})");
        }
    }

    private async Task<Probe> TryStartAsync(int gamePid, CancellationToken token)
    {
        if (!await EnabledAsync().ConfigureAwait(false)) return Probe.BetterGI未启用;
        Process game;
        try { game = Process.GetProcessById(gamePid); }
        catch (ArgumentException) { return Probe.BetterGI启动取消; }
        using (game)
        {
            bool Stopped() => token.IsCancellationRequested || !GameProcessHelper.IsProcessAlive(() => game.HasExited);
            if (Stopped()) return Probe.BetterGI启动取消;
            if (AlreadyRunning()) return Probe.BetterGI已运行;

            double seconds = Convert.ToDouble(await read("BetterGIStartupDelaySeconds").ConfigureAwait(false));
            if (double.IsFinite(seconds) && seconds > 0)
            {
                Report(Probe.BetterGI等待启动);
                await Delay(TimeSpan.FromSeconds(Math.Min(60, seconds)), token).ConfigureAwait(false);
                if (Stopped() || !await EnabledAsync().ConfigureAwait(false)) return Probe.BetterGI启动取消;
                if (AlreadyRunning()) return Probe.BetterGI已运行;
            }
            if (!Registered()) return Probe.BetterGI协议未注册;
            if (Stopped()) return Probe.BetterGI启动取消;
            Open(new ProcessStartInfo("bettergi://start") { UseShellExecute = true });
            return Probe.BetterGI启动请求已发送;
        }
    }
}
