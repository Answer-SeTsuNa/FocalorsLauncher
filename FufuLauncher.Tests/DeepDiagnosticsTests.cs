using System.Net;
using System.Runtime.CompilerServices;
using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class DeepDiagnosticsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("depth-");
    public void Dispose() => _root.Delete(true);
    private const string Private = @"C:\Users\private-name\session\cookie=nonpublic uid=990000001";
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowSecret() => throw new IOException(Private, unchecked((int)0x80070020));

    [Fact]
    public void FailureSurvivesRestartWithoutFreeText()
    {
        var trail = new DiagnosticTrail();
        trail.Add(Probe.插件初始化);
        try { ThrowSecret(); }
        catch (IOException ex)
        {
            trail.SaveCrash(_root.FullName, Probe.界面异常, ex);
            trail.Add(Probe.界面异常, ex);
        }
        var last = DiagnosticTrail.Previous(_root.FullName);
        var report = LocalDiagnostics.Render("摘要", trail.Snapshot(), previous: last);
        Assert.Contains("IO02", last);
        Assert.Contains("插件初始化", last);
        Assert.Contains("ThrowSecret", last);
        Assert.Contains("HRESULT=0x80070020", report);
        Assert.DoesNotContain("private-name", report);
        Assert.DoesNotContain("cookie=", report);
        var file = Assert.Single(_root.GetFiles());
        Assert.DoesNotContain("private-name", File.ReadAllText(file.FullName));
        File.WriteAllText(file.FullName, Private);
        Assert.Null(DiagnosticTrail.Previous(_root.FullName));
        File.WriteAllBytes(file.FullName, new byte[4097]);
        Assert.Null(DiagnosticTrail.Previous(_root.FullName));
    }

    [Fact]
    public void NoProfileCreatedByEarlyCrash()
    {
        string root = Path.Combine(_root.FullName, "profile");
        new DiagnosticTrail().SaveCrash(root, Probe.进程异常, new IOException(Private));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void TraceHasBoundedHistoryAndNoServerMessages()
    {
        var t = new DiagnosticTrail();
        t.Add(Probe.启动完成);
        Parallel.For(0, 200, _ => t.Add(Probe.游戏状态, ret: 123456789));
        t.Add(Probe.社区提交, new HttpRequestException(Private, null, HttpStatusCode.TooManyRequests), 429);
        var events = t.Snapshot();
        Assert.Equal(1 + DiagnosticTrail.Limit, events.Length);
        var report = LocalDiagnostics.Render("摘要", events);
        Assert.Contains("启动完成", report);
        Assert.Contains("HTTP=429", report);
        Assert.Contains("限流", report);
        Assert.DoesNotContain("990000001", report);
        Assert.DoesNotContain("123456789", report);
        Assert.DoesNotContain("private-name", report);
    }

    [Theory]
    [InlineData(0,"无需重复提交")]
    [InlineData(1,"避免重复提交")]
    [InlineData(2,"仍为未签")]
    public void ReconcileIsSeparateFromInitialRejection(int outcome, string advice)
    {
        var t = new DiagnosticTrail();
        t.Add(Probe.签到开始);
        t.Add(Probe.社区提交, http: 200, ret: -100);
        t.Add(outcome == 0 ? Probe.社区复查已签 : outcome == 1 ? Probe.社区复查未知 : Probe.社区复查未签);
        string report = LocalDiagnostics.Render("摘要", t.Snapshot());
        Assert.Contains("HTTP=200 retcode=-100", report);
        Assert.Contains(advice, report);
        Assert.DoesNotContain("未获授权", report);
        t.Add(Probe.签到开始);
        t.Add(Probe.社区已签);
        Assert.Empty(LocalDiagnostics.Suggestions(t.Snapshot()));
    }

    [Fact]
    public void DetectsFolderConflictAndUnknownCheckin()
    {
        var trail = new DiagnosticTrail();
        trail.Add(Probe.签到开始);
        trail.Add(Probe.签到项, ordinal: 2);
        trail.Add(Probe.社区状态未知);
        trail.Add(Probe.配置保存, new IOException(Private, unchecked((int)0x800700B7)));
        var report = LocalDiagnostics.Render("测试", trail.Snapshot());
        Assert.Contains("签到项 #2", report);
        Assert.Contains("尚未提交", report);
        Assert.Contains("IO05", report);
        Assert.DoesNotContain("private-name", report);
    }

    [Fact]
    public void ProcessPresenceDoesNotProvePluginWorks()
    {
        var t = new DiagnosticTrail();
        t.Add(Probe.启动游戏);
        t.Add(Probe.插件信任拦截);
        Assert.Contains("关闭", Assert.Single(LocalDiagnostics.Suggestions(t.Snapshot())));
        t.Add(Probe.启动游戏);
        t.Add(Probe.已检测到游戏进程);
        Assert.Contains("不代表", Assert.Single(LocalDiagnostics.Suggestions(t.Snapshot())));
        Assert.Contains("停用", LocalDiagnostics.PluginAdvice(false, new(PluginTrustState.InvalidOfficial,false,true),default));
        Assert.Contains("轻量插件", LocalDiagnostics.PluginAdvice(true, default,default));
    }

    [Fact]
    public void DatabaseProbeReadOnlyAndNoSecrets()
    {
        string path = Path.Combine(_root.FullName, "example.db");
        Assert.Contains("未找到", LocalDiagnostics.ReadDatabase(path));
        Assert.False(File.Exists(path));
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "CREATE TABLE Settings(Key TEXT,Value TEXT); INSERT INTO Settings VALUES('Token',$v)";
            cmd.Parameters.AddWithValue("$v", Private);
            cmd.ExecuteNonQuery();
        }
        var before = File.ReadAllBytes(path);
        Assert.Equal("表结构可读取", LocalDiagnostics.ReadDatabase(path));
        Assert.Equal(before, File.ReadAllBytes(path));
        File.WriteAllText(path, Private);
        var message = LocalDiagnostics.ReadDatabase(path);
        Assert.Contains("DB01", message);
        Assert.DoesNotContain("private-name", message);
    }

    [Theory]
    [InlineData(5, "IO02")]
    [InlineData(8, "IO03")]
    [InlineData(13, "IO01")]
    [InlineData(26, "DB01")]
    public void SqliteCodes(int code, string expected)
    {
        var t = new DiagnosticTrail();
        t.Add(Probe.设置加载, new SqliteException(Private, code));
        var report = LocalDiagnostics.Render("摘要", t.Snapshot());
        Assert.Contains(expected, report);
        Assert.DoesNotContain("private-name", report);
    }
}
