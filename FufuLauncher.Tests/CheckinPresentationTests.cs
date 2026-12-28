using FufuLauncher.Messages;
using FufuLauncher.Models;
using Xunit;

namespace FufuLauncher.Tests;

public class CheckinPresentationTests
{
    [Fact]
    public void LostSubmissionAndUnavailableStatusDoNotCountAsFailureOrSuccess()
    {
        var result = new UnifiedCheckinResult();
        result.GameResult.Executed = result.GameResult.Success = true;
        result.CommunityResult.Executed = true;
        result.CommunityResult.PendingCount = 1;
        result.AccountResults.Add(new AccountCheckinDetail
        {
            Items = { new("游戏签到", true, ""), new("社区签到", null, "Checkin_SignNotConfirmed", true) }
        });
        result.SummaryMessage = result.BuildSummary();
        Assert.True(result.HasNewCheckinResults);
        Assert.False(result.OverallSuccess);
        Assert.Equal(NotificationType.Warning, result.NotificationType);
        Assert.Equal("Checkin_PendingTitle", result.Title);
        Assert.Equal("Checkin_SignNotConfirmed", result.SummaryMessage);
        Assert.Contains("社区签到 Checkin_Pending", result.CardSummary);
        Assert.DoesNotContain("Status_Failure", result.GetDetailedSummary());
    }

    [Fact]
    public void GameCompletedAndCommunityRejectedAreShownSeparately()
    {
        var result = new UnifiedCheckinResult();
        result.GameResult.Executed = result.GameResult.Success = true;
        result.CommunityResult.Executed = true;
        result.CommunityResult.FailCount = 1;
        result.AccountResults.Add(new AccountCheckinDetail
        {
            Items = { new("游戏签到", true, ""), new("社区签到", false, "CheckinCommunity_LoginRequired") }
        });

        Assert.False(result.OverallSuccess);
        Assert.Equal(NotificationType.Warning, result.NotificationType);
        Assert.Equal("Checkin_PartialFailed", result.Title);
        Assert.Equal("Checkin_SuccessFailCount", result.BuildSummary());
        Assert.Equal($"游戏签到 Status_Completed{Environment.NewLine}社区签到 Status_Failure", result.CardSummary);
        Assert.Contains("CheckinCommunity_LoginRequired", result.GetDetailedSummary());
    }

    [Fact]
    public void TwoAccountsWithDifferentOutcomesInOneCategoryArePartial()
    {
        var result = new UnifiedCheckinResult();
        result.CommunityResult.Executed = true;
        result.CommunityResult.FailCount = 1;
        result.CommunityResult.SkippedCount = 1;
        result.AccountResults.Add(new AccountCheckinDetail { Items = { new("社区签到", true, "") } });
        result.AccountResults.Add(new AccountCheckinDetail { Items = { new("社区签到", false, "") } });
        result.SummaryMessage = result.BuildSummary();

        Assert.Equal(NotificationType.Warning, result.NotificationType);
        Assert.Equal("Checkin_PartialSuccess", result.CardSummary);
        Assert.True(result.HasNewCheckinResults);
    }

    [Fact]
    public void ConfirmedAlreadySignedIsCompleteWithoutAnotherAutoNotification()
    {
        var result = new UnifiedCheckinResult();
        result.CommunityResult.Executed = result.CommunityResult.Success = true;
        result.CommunityResult.SkippedCount = 1;
        result.AccountResults.Add(new AccountCheckinDetail { Items = { new("社区签到", true, "") } });

        Assert.True(result.OverallSuccess);
        Assert.False(result.HasNewCheckinResults);
        Assert.Equal("Checkin_Complete", result.Title);
        Assert.Equal("社区签到 Status_Completed", result.CardSummary);
        Assert.Equal("Checkin_AllAccountsSuccess", result.BuildSummary());
    }

    [Fact]
    public void SkippedRegionDoesNotCountAsSuccessOrHideAnotherFailure()
    {
        var result = new UnifiedCheckinResult();
        Assert.Equal("Checkin_NotEnabled", result.BuildSummary());
        result.CommunityResult.Executed = result.CommunityResult.Success = true;
        result.AccountResults.Add(new AccountCheckinDetail { Items = { new("社区签到", null, "") } });
        Assert.Equal(NotificationType.Information, result.NotificationType);
        Assert.Equal("Status_Skipped", result.BuildSummary());
        Assert.False(result.OverallSuccess);
        result.GameResult.Executed = true;
        result.GameResult.FailCount = 1;
        result.AccountResults[0].Items.Add(new("游戏签到", false, ""));
        Assert.Equal(NotificationType.Error, result.NotificationType);
        Assert.Equal("Account_CheckinFailed", result.Title);
        Assert.Equal("Checkin_AllFailed", result.BuildSummary());
    }
}
