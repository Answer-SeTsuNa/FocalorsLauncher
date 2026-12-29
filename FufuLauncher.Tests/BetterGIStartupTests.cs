using System.Diagnostics;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class BetterGIStartupTests
{
    private readonly List<Probe> _trace = [];
    private readonly List<ProcessStartInfo> _opens = [];
    private bool _enabled = true;
    private bool _running;
    private bool _registered = true;
    private object? _seconds;
    private TimeSpan? _waited;

    private BetterGIStartup Create(Func<CancellationToken, Task>? wait = null,
        Action<ProcessStartInfo>? open = null) => new(key => Task.FromResult<object?>(key switch
        {
            "IsBetterGIIntegrationEnabled" => _enabled,
            "BetterGIStartupDelaySeconds" => _seconds,
            _ => throw new InvalidOperationException("Unexpected setting")
        }), _trace.Add)
    {
        AlreadyRunning = () => _running,
        Registered = () => _registered,
        Open = open ?? _opens.Add,
        Delay = (delay, token) =>
        {
            _waited = delay;
            return wait?.Invoke(token) ?? Task.CompletedTask;
        }
    };

    [Theory]
    [InlineData(null, 0)]
    [InlineData(0, 0)]
    [InlineData(-3, 0)]
    [InlineData(double.NaN, 0)]
    [InlineData(0.5, 0.5)]
    [InlineData(6, 6)]
    [InlineData(60, 60)]
    [InlineData(90, 60)]
    public async Task LaunchesOnlyTheFixedProtocolWithConfiguredDelay(object? seconds, double expected)
    {
        _seconds = seconds;
        await Create().LaunchBetterGIAsync(Environment.ProcessId, default);
        var request = Assert.Single(_opens);
        Assert.Equal("bettergi://start", request.FileName);
        Assert.True(request.UseShellExecute);
        Assert.Empty(request.Arguments);
        Assert.Empty(request.Verb);
        Assert.Equal(expected, _waited?.TotalSeconds ?? 0);
        Assert.Equal(expected > 0, _trace.Contains(Probe.BetterGI等待启动));
        Assert.Equal(Probe.BetterGI启动请求已发送, _trace.Last());
    }

    [Fact]
    public async Task OnlyConfirmedGameAndExplicitOptInCanLaunch()
    {
        var startup = Create();
        await startup.LaunchBetterGIAsync(0, default);
        await startup.LaunchBetterGIAsync(-1, default);
        await startup.LaunchBetterGIAsync(Environment.ProcessId, new CancellationToken(true));
        Assert.Empty(_trace);
        await startup.LaunchBetterGIAsync(int.MaxValue, default);
        Assert.Equal(Probe.BetterGI启动取消, _trace.Last());
        _enabled = false;
        await startup.LaunchBetterGIAsync(Environment.ProcessId, default);
        Assert.Equal(Probe.BetterGI未启用, _trace.Last());
        Assert.Empty(_opens);
    }

    [Fact]
    public async Task AlreadyOpenSkipsDelayAndDoesNotLaunchAnotherInstance()
    {
        _seconds = 60;
        _running = true;
        await Create().LaunchBetterGIAsync(Environment.ProcessId, default);
        Assert.Equal(Probe.BetterGI已运行, Assert.Single(_trace));
        Assert.Null(_waited);
        Assert.Empty(_opens);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("manual")]
    [InlineData("cancel")]
    public async Task RechecksBeforeDispatch(string change)
    {
        using var cancellation = new CancellationTokenSource();
        _seconds = 2;
        await Create(token =>
        {
            _enabled = change != "off";
            _running = change == "manual";
            if (change == "cancel") cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }).LaunchBetterGIAsync(Environment.ProcessId, cancellation.Token);
        Assert.Empty(_opens);
        Assert.Equal(change == "manual" ? Probe.BetterGI已运行 : Probe.BetterGI启动取消, _trace.Last());
    }

    [Fact]
    public async Task WaitingDoesNotBlockLaunchAndConcurrentRequestsShareTheSameTask()
    {
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _seconds = 1;
        var startup = Create(_ => { waiting.TrySetResult(); return release.Task; });
        var pending = startup.LaunchBetterGIAsync(Environment.ProcessId, default);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5));
        try
        {
            Assert.False(pending.IsCompleted);
            Assert.Same(pending, startup.LaunchBetterGIAsync(Environment.ProcessId, default));
            Assert.Empty(_opens);
        }
        finally { release.TrySetResult(); }
        await pending.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(_opens);
    }

    [Fact]
    public async Task GameClosingDuringDelaySuppressesDispatch()
    {
        // A short-lived, windowless fixture exercises the actual process lifetime.
        using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "/d /q /c pause") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
            RedirectStandardOutput = true })!;
        try
        {
            _seconds = 1;
            await Create(async _ =>
            {
                await child.StandardInput.WriteLineAsync("x");
                child.StandardInput.Close();
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }).LaunchBetterGIAsync(child.Id, default);
            Assert.NotNull(_waited);
            Assert.Equal(Probe.BetterGI启动取消, _trace.Last());
            Assert.Empty(_opens);
        }
        finally
        {
            if (!child.HasExited) child.StandardInput.Close();
        }
    }

    [Fact]
    public async Task ProtocolErrorsAreNotGameFailuresAndDoNotLeakMessages()
    {
        _registered = false;
        await Create().LaunchBetterGIAsync(Environment.ProcessId, default);
        Assert.Equal(Probe.BetterGI协议未注册, _trace.Last());
        Assert.Empty(_opens);
        _registered = true;
        await Create(open: _ => throw new InvalidOperationException("private-path"))
            .LaunchBetterGIAsync(Environment.ProcessId, default);
        Assert.Equal(Probe.BetterGI启动失败, _trace.Last());
        var events = new DiagnosticTrail();
        foreach (var item in _trace) events.Add(item);
        var report = LocalDiagnostics.Render("摘要", events.Snapshot());
        Assert.DoesNotContain("private-path", report);
        Assert.Contains("手动打开 BetterGI", report);
        events.Add(Probe.启动游戏);
        events.Add(Probe.已检测到游戏进程);
        events.Add(Probe.BetterGI启动请求已发送);
        Assert.DoesNotContain("手动打开 BetterGI", LocalDiagnostics.Render("摘要", events.Snapshot()));
    }
}
