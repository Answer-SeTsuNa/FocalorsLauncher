using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PluginSettingLayoutTests
{
    private static string[][][] Rows(IEnumerable<string> keys, int columns) =>
        PluginSettingLayout.Rows(keys, key => key, columns).ToArray();

    [Theory]
    [InlineData(360, 1)]
    [InlineData(499.5, 1)]
    [InlineData(500, 2)]
    [InlineData(605, 2)]
    [InlineData(940, 3)]
    [InlineData(1223, 4)]
    [InlineData(1244, 5)]
    [InlineData(2400, 9)]
    public void LayoutFitsAfterAccountingForFramePaddingAndScrollbar(double width, int expected)
    {
        var (columns, slotWidth) = PluginSettingLayout.Measure(width);
        Assert.Equal(expected, columns);
        Assert.InRange(columns * slotWidth - PluginSettingLayout.Spacing, 1, width - 16);
        Assert.True(slotWidth - PluginSettingLayout.Spacing - 28 >= 204);
        if (columns == 1) Assert.Equal(Math.Floor(width - 16), slotWidth - PluginSettingLayout.Spacing);
    }

    [Fact]
    public void GroupShortcutsAheadOfIndependentActions()
    {
        var tabs = PluginPresetFile.Defaults(PluginPresetFileTests.Template()).Keys
            .Where(k => PluginSettingFilter.CategoryOf(k) == PluginSettingCategory.Shortcuts);
        var rows = Rows(tabs, 4);
        Assert.Equal(3, rows.Length);
        Assert.Equal(new[] { "RedirectCraft", "CraftKey" }, rows[0][0]);
        Assert.Equal(new[] { "AutoCook", "AutoCookKey" }, rows[0][1]);
        Assert.Equal(new[] { "AutoExpedition", "AutoExpeditionKey" }, rows[1][0]);
        Assert.All(rows.SelectMany(row => row).Skip(3), block => Assert.Single(block));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(9)]
    public void AllSettingsAppearExactlyOnceAndEachFamilyFitsOrWrapsTogether(int columns)
    {
        var source = PluginPresetFile.Defaults(PluginPresetFileTests.Template()).Keys.ToArray();
        var rows = Rows(source, columns);
        var all = rows.SelectMany(row => row).ToArray();
        Assert.Equal(source.Order(), all.SelectMany(block => block).Order());
        Assert.Equal(12, all.Count(block => block.Length > 1));
        Assert.Equal(5, all.Single(block => block[0] == "EnableCameraOffset").Length);
        Assert.Equal(6, all.Single(block => block[0] == "EnableFreeCam").Length);
        Assert.Equal(3, all.Single(block => block[0] == "EnableRainbowDamage").Length);
        Assert.All(rows, row => Assert.InRange(row.Sum(block => Math.Min(columns, block.Length)), 1, columns));
        Assert.All(all, block => Assert.Single(block.Select(PluginSettingFilter.CategoryOf).Distinct()));
    }

    [Theory]
    [InlineData(2, 5, 6)]
    [InlineData(3, 2, 3)]
    [InlineData(4, 2, 3)]
    [InlineData(5, 5, 3)]
    [InlineData(6, 5, 6)]
    public void WrapCameraParametersAsATrioOnlyWhenTheyFit(int columns, int offsetCount, int freeCamCount)
    {
        var source = PluginPresetFile.Defaults(PluginPresetFileTests.Template()).Keys.ToArray();
        var families = Rows(source, columns).SelectMany(row => row).ToArray();
        var offset = families.Single(x => x[0] == "EnableCameraOffset");
        var camera = families.Single(x => x[0] == "EnableFreeCam");
        Assert.Equal(offsetCount, PluginSettingLayout.FirstLineCount(offset, key => key, columns));
        Assert.Equal(freeCamCount, PluginSettingLayout.FirstLineCount(camera, key => key, columns));
        Assert.Equal(4, PluginSettingLayout.FirstLineCount(offset[..4], key => key, 3));
    }

    [Fact]
    public void SearchAndPinsAreIndependentAndNeverBringBackHiddenControls()
    {
        Assert.Empty(Rows([], 4));
        var pinned = Rows(["AutoCookKey"], 4);
        var regular = Rows(["AutoCook", "FutureAutoCookKey", "AutoExpeditionKey", "ToggleKey"], 4);
        Assert.Equal("AutoCookKey", Assert.Single(Assert.Single(Assert.Single(pinned))));
        Assert.All(Assert.Single(regular), block => Assert.Single(block));
        var restored = Assert.Single(Assert.Single(Rows(["AutoCookKey", "autoCook"], 1)));
        Assert.Equal(new[] { "autoCook", "AutoCookKey" }, restored);
    }

    [Fact]
    public void ASpareColumnCanHoldAnIndependentControlWithoutSplittingAPair()
    {
        var rows = Rows(["TargetFps", "AutoCook", "AutoCookKey", "FpsUnlock", "ToggleKey"], 3);
        Assert.Equal(new[] { "FpsUnlock", "TargetFps" }, rows[0][0]);
        Assert.Equal("ToggleKey", Assert.Single(rows[0][1]));
        Assert.Equal(new[] { "AutoCook", "AutoCookKey" }, Assert.Single(rows[1]));
    }
}
