using System.Text;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class AchievementImportTests
{
    private const long Now = 1_800_000_000;
    private static AchievementImportBatch Parse(string text)
    {
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(text));
        var batch = new AchievementImportBatch(new Dictionary<int, AchievementProgress>
        {
            [1] = new(6, 10, false, 0),
            [2] = new(10, 10, true, 1_670_000_000)
        }, Now);
        batch.ReadDelimited(input);
        return batch;
    }

    [Theory]
    [InlineData(0L, 0L)]
    [InlineData(-1L, 0L)]
    [InlineData(1_670_000_000L, 1_670_000_000L)]
    [InlineData(1_670_000_000_992L, 1_670_000_000L)]
    [InlineData(253_402_300_800L, 0L)]
    [InlineData(long.MaxValue, 0L)]
    public void InvalidOrMillisecondDatesAreSafeToDisplay(long raw, long expected)
    {
        var timestamp = AchievementProgress.NormalizeTimestamp(raw);
        Assert.Equal(expected, timestamp);
        Assert.Equal(timestamp, DateTimeOffset.FromUnixTimeSeconds(timestamp).ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n\t\r\n")]
    [InlineData("\uFEFF")]
    public void EmptyInputMakesNoChanges(string text)
    {
        var result = Parse(text);
        Assert.False(result.HasContent);
        Assert.Empty(result.Changes);
    }

    [Fact]
    public void QuotedCsvAndRepeatedRowsKeepHighestProgressAndExistingCompletion()
    {
        var batch = Parse("ID,状态,名称,分类,奖励,进度,目标\n" +
            "1,未完成,\"字,段\",组,5,9,10\n1,已完成,名,组,5,2,10\n2,未完成,名,组,5,2,20");
        Assert.Equal(3, batch.Scanned);
        var change = Assert.Single(batch.Changes);
        Assert.Equal(1, change.Key);
        Assert.Equal(new AchievementProgress(9, 10, true, Now), change.Value);
        Assert.Equal(2, batch.Existing);
    }

    [Fact]
    public void TabDelimitedRecordsAndUnknownId()
    {
        var result = Parse("1\t已完成\t演示\t组\t5\t10\t10\n99\t已完成\t举例\t组\t5\t1\t1");
        Assert.Equal(99, Assert.Single(result.UnknownIds));
        Assert.Equal(1, result.Failed);
        Assert.Equal(10, Assert.Single(result.Changes).Value.Current);
    }

    [Fact]
    public void CorruptAndNegativeRowsDoNotChangeProgress()
    {
        var batch = Parse("bad\n1,已完成,x,y,z,-3,9\n1,已完成,x,y,z,100,garbage\n1,已完成,x,y,z,44000000000,9");
        Assert.Equal(4, batch.Failed);
        Assert.Empty(batch.Changes);
    }

    [Fact]
    public void UiafCompletingAnItemDoesNotDecreaseItsProgress()
    {
        var old = new AchievementProgress(9, 10, false, 0);
        var result = old.Merge(new(0, 0, true, 1_700_000_000_000), Now);
        Assert.Equal(new AchievementProgress(9, 10, true, 1_700_000_000), result);
        Assert.Equal(result, result.Merge(new(3, 5, false, 0), Now));
        Assert.Equal(result, result.Merge(new(1, 0, true, 1_750_000_000), Now));
    }

    [Fact]
    public void LargeInputStoresOnlyDistinctChanges()
    {
        var result = Parse(string.Concat(Enumerable.Repeat("1,已完成,x,y,z,10,10\n", 20000)));
        Assert.Equal(20000, result.Scanned);
        Assert.Single(result.Changes);
        Assert.Equal(19999, result.Existing);
    }
}
