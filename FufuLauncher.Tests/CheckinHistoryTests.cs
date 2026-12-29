using System.Text.Json;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class CheckinHistoryTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("checkin-history-");
    private readonly Guid _series = Guid.NewGuid();
    private readonly DateTimeOffset _now = new(2026, 12, 29, 15, 59, 0, TimeSpan.Zero);
    private string FilePath => Path.Combine(_folder.FullName, CheckinHistory.FileName);
    public void Dispose() => _folder.Delete(true);

    private CheckinObservation Signed => new(_series, _now, true,
        CheckinOutcome.Submitted, CheckinOutcome.Submitted, CheckinRefresh.None, CheckinRefresh.None, 0, 0);

    [Theory]
    [InlineData("null")]
    [InlineData("\"invalid\"")]
    [InlineData("{\"bad\":true}")]
    [InlineData("1234")]
    public void BrokenOptionalObservationKeyDoesNotBreakAccountDeserialization(string bad)
    {
        var options = new JsonSerializerOptions { Converters = { new CheckinSeriesConverter() } };
        var result = JsonSerializer.Deserialize<Guid[]>($"[{bad},\"{_series}\"]", options);
        Assert.Equal(new[] { Guid.Empty, _series }, result);
        Assert.Equal(_series, JsonSerializer.Deserialize<Guid>(JsonSerializer.Serialize(_series, options), options));
    }

    [Fact]
    public void CountsOnlySeparateSuccessfulDaysAndUsesChinaMidnight()
    {
        var end = _now.AddDays(3);
        foreach (var item in new[]
        {
            Signed,
            Signed with { Utc = _now.AddSeconds(10), Automatic = false },
            Signed with { Utc = _now.AddMinutes(1), Automatic = false },
            Signed with { Utc = _now.AddDays(2), Community = CheckinOutcome.Already, SubmitCode = null },
            Signed with { Utc = end, Community = CheckinOutcome.Reconciled, SubmitCode = -100 }
        })
            Assert.True(CheckinHistory.TryAppend(_folder.FullName, item, end));

        var snapshot = CheckinHistory.Read(_folder.FullName, end);
        Assert.Contains("游戏 4 天 · 社区 2 天（自动 1 天）", snapshot.View);
        Assert.Contains("最近社区提交成功 12-30 00:00", snapshot.View);
        Assert.Contains("距首条记录 1 天", snapshot.View);
        Assert.DoesNotContain("-100", snapshot.View);
        Assert.Contains("提交 -100", snapshot.Report);
        Assert.Contains("复查已签", snapshot.Report);
        Assert.Contains("此前已签", snapshot.Report);
        Assert.Contains("本次未重复提交", snapshot.View);
        Assert.DoesNotContain("本次未重复提交", snapshot.Report);
        Assert.DoesNotContain("首次社区提交需登录", snapshot.View);
    }

    [Fact]
    public void MultipleSessionsRemainSeparateAndTheCopiedSummaryIsBounded()
    {
        var other = Guid.NewGuid();
        for (var i = 0; i < 12; i++)
            Assert.True(CheckinHistory.TryAppend(_folder.FullName, Signed with
            {
                Utc = _now.AddMinutes(-60 + i), Series = i < 5 ? other : _series,
                Community = i < 5 ? CheckinOutcome.SubmitLogin : CheckinOutcome.Submitted, SubmitCode = i < 5 ? -100 : 0
            }, _now));
        var (view, report) = CheckinHistory.Read(_folder.FullName, _now);
        Assert.Contains("第1组", view);
        Assert.Contains("第2组", view);
        Assert.Contains("首次社区提交需登录 12-29 22:59", view);
        Assert.Equal(12, view.Split("自动 · 游戏").Length - 1);
        Assert.Equal(8, report.Split("自动 · 游戏").Length - 1);
        Assert.DoesNotContain(_series.ToString(), view + report);
        Assert.DoesNotContain(other.ToString(), view + report);
    }

    [Fact]
    public void TypedEvidenceExcludesUntrustedMessagesPrivateFieldsAndUnrecognizedCodes()
    {
        const string text = @"C:\private\user-654321\server-body";
        var outcome = new UnifiedCheckinResult { SummaryMessage = text };
        outcome.CommunityResult.Message = text;
        outcome.CommunityResult.Details.Add(text);
        outcome.CommunityResult.Executed = true;
        outcome.CommunityResult.PendingCount = 1;
        outcome.CommunityResult.QueryCode = 654321;
        outcome.CommunityResult.SubmitCode = 123456789;
        outcome.CommunityResult.Refresh = CheckinRefresh.Restored;
        outcome.GameResult.Executed = true;
        outcome.GameResult.Success = true;
        outcome.GameResult.SkippedCount = 1;
        var item = CheckinHistory.Capture(_series, false, outcome, _now);
        Assert.True(CheckinHistory.TryAppend(_folder.FullName, item, _now));
        var report = CheckinHistory.Read(_folder.FullName, _now).Report;
        Assert.Contains("游戏已跳过", report);
        Assert.Contains("社区待确认（刷新后查询成功）", report);
        var evidence = File.ReadAllText(FilePath) + report;
        foreach (var forbidden in new[] { "private", "server-body", "654321", "123456789" })
            Assert.DoesNotContain(forbidden, evidence);
        Assert.DoesNotContain("账户", evidence);
    }

    [Fact]
    public void RetentionAndValidationProtectTheReportAndTheExistingFile()
    {
        var records = new[]
        {
            Signed with { Utc = _now.AddDays(-90) }, Signed with { Utc = _now.AddDays(-89) },
            Signed with { Utc = _now.AddMinutes(1) }, Signed with { Game = (CheckinOutcome)99 },
            Signed with { SubmitCode = 987654321 }, Signed with { Series = Guid.Empty }
        };
        File.WriteAllText(FilePath, JsonSerializer.Serialize(records));
        Assert.True(CheckinHistory.TryAppend(_folder.FullName, Signed, _now));
        var kept = JsonSerializer.Deserialize<CheckinObservation[]>(File.ReadAllText(FilePath))!;
        Assert.Equal(new[] { records[1], Signed }, kept);
        Assert.False(CheckinHistory.TryAppend(_folder.FullName, records[3], _now));
        Assert.False(CheckinHistory.TryAppend(Path.Combine(_folder.FullName, "missing"), Signed, _now));
        Assert.Single(_folder.GetFiles());
    }

    [Fact]
    public void CapsRecordsAndPreservesTheMostRecentAttempt()
    {
        var rows = Enumerable.Range(1, CheckinHistory.Limit).Select(i => Signed with { Utc = _now.AddSeconds(-i) });
        File.WriteAllText(FilePath, JsonSerializer.Serialize(rows));
        Assert.True(CheckinHistory.TryAppend(_folder.FullName, Signed, _now));
        var kept = JsonSerializer.Deserialize<CheckinObservation[]>(File.ReadAllText(FilePath))!;
        Assert.Equal(CheckinHistory.Limit, kept.Length);
        Assert.Equal(Signed, kept[^1]);
        Assert.Equal(_now.AddSeconds(1 - CheckinHistory.Limit), kept[0].Utc);
    }

    [Fact]
    public void MissingCorruptOrLockedFilesDoNotCauseFalseCheckinFailures()
    {
        Assert.Contains("还没有", CheckinHistory.Read(_folder.FullName, _now).View);
        File.WriteAllText(FilePath, "malformed-private-data");
        Assert.Contains("暂时无法读取", CheckinHistory.Read(_folder.FullName, _now).View);
        Assert.True(CheckinHistory.TryAppend(_folder.FullName, Signed, _now));
        Assert.DoesNotContain("private", CheckinHistory.Read(_folder.FullName, _now).Report);
        Assert.Equal("malformed-private-data", File.ReadAllText(FilePath + ".damaged"));
        using (File.Open(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.False(CheckinHistory.TryAppend(_folder.FullName, Signed, _now));
        Assert.Single(JsonSerializer.Deserialize<CheckinObservation[]>(File.ReadAllText(FilePath))!);
    }
}
