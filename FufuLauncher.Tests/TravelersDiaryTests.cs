using FufuLauncher.Models.Genshin;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class TravelersDiaryTests
{
    [Theory]
    [InlineData("cn_gf01", 1)]
    [InlineData("cn_qd01", 1)]
    [InlineData("os_usa", 12)]
    [InlineData("os_euro", 12)]
    [InlineData("os_asia", 1)]
    [InlineData("os_cht", 1)]
    public void UsesRoleMonthRatherThanComputerMonth(string region, int expected)
    {
        var instant = new DateTimeOffset(2026, 12, 31, 16, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, TravelersDiarySummary.RequestMonth(region, instant));
        Assert.Equal(expected, TravelersDiarySummary.RequestMonth(region, instant.ToOffset(TimeSpan.FromHours(12))));
    }

    [Fact]
    public void LeapDayChangesAtLocalMidnight()
    {
        var instant = new DateTimeOffset(2028, 2, 29, 23, 0, 0, TimeSpan.Zero);
        Assert.Equal(2, TravelersDiarySummary.RequestMonth("os_euro", instant.AddSeconds(-1)));
        Assert.Equal(3, TravelersDiarySummary.RequestMonth("os_euro", instant));
    }
}
