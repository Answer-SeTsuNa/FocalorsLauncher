using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalDiagnosticsTests
{
    [Fact]
    public void ConfirmedCommunitySignInIsNotReportedAsSkipped()
    {
        var result = new CheckinTypeResult { Executed = true, Success = true, SkippedCount = 1 };
        Assert.Equal("已签到", LocalDiagnostics.Summary(result, community: true));
        Assert.Equal("已跳过", LocalDiagnostics.Summary(result));
        result.PendingCount = 1;
        Assert.Equal("待确认", LocalDiagnostics.Summary(result, community: true));
        result.FailCount = 1;
        Assert.Contains("失败", LocalDiagnostics.Summary(result, community: true));
    }

    [Fact]
    public void DiagnosticsNeverEchoAccountFileOrServerStrings()
    {
        const string privateText = "example-personal-99";
        var issue = LocalDiagnostics.Remember(new Exception(privateText, new UnauthorizedAccessException(privateText)));
        Assert.Equal(LocalIssue.Permission, issue);
        LocalDiagnostics.RecordCheckin(new UnifiedCheckinResult
        {
            GameResult = new CheckinTypeResult { Executed = true, Success = true, Message = privateText },
            CommunityResult = new CheckinTypeResult { Executed = true, PendingCount = 1, Details = { privateText } },
            SummaryMessage = privateText
        });
        var report = LocalDiagnostics.Report(_ => true, true, true, false, false,
            new(PluginTrustState.Official, false, true), default);
        Assert.Contains("游戏完成 · 社区待确认 · 云游戏未执行", report);
        Assert.Contains("验签通过", report);
        Assert.Contains("轻量插件　未安装", report);
        Assert.DoesNotContain(privateText, report);
        Assert.DoesNotContain(privateText, LocalDiagnostics.FailureReport(issue));
        Assert.DoesNotContain(Path.GetTempPath(), report);
        Assert.DoesNotContain(Environment.MachineName, report);
    }

    [Fact]
    public void DistinguishesMissingResourcesDisabledPluginsAndDisk()
    {
        var report = LocalDiagnostics.Report(x => !x.StartsWith("Help/"), null, false, true, true,
            new(PluginTrustState.Official, true, true), new(PluginTrustState.Untrusted, false, true));
        Assert.Contains("无法读取帮助文档", report);
        Assert.Contains("原数据盘不可用", report);
        Assert.Contains("已停用", report);
        Assert.Contains("未确认信任", report);
        Assert.Contains("自动签到　无法读取", report);
    }

    [Theory]
    [InlineData(5, "IO03")]
    [InlineData(32, "IO02")]
    [InlineData(112, "IO01")]
    public void OffersSpecificFixedAdvice(int number, string expected)
    {
        var error = new IOException("irrelevant private input", unchecked((int)0x80070000) | number);
        Assert.Equal(expected, LocalDiagnostics.Advice(LocalDiagnostics.Identify(error)).Code);
        Assert.Equal(LocalIssue.Ui, LocalDiagnostics.Identify(new Exception("themeresources.xaml")));
    }

    [Fact]
    public void ProbeLeavesNoFilesAndDoesNotCreateAnUnavailableDirectory()
    {
        var tmp = Directory.CreateTempSubdirectory();
        try
        {
            Assert.True(LocalDiagnostics.CanWrite(tmp.FullName));
            Assert.False(LocalDiagnostics.CanWrite(Path.Combine(tmp.FullName, "missing")));
            Assert.Empty(tmp.EnumerateFileSystemInfos());
        }
        finally { tmp.Delete(true); }
    }
}
