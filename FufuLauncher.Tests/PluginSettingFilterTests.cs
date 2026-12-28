using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PluginSettingFilterTests
{
    [Fact]
    public void GroupEveryPublicSettingInTheInstalledTemplate()
    {
        var sections = PluginPresetFile.Defaults(PluginPresetFileTests.Template());
        Assert.All(sections.Keys, key => Assert.NotEqual(PluginSettingCategory.Other, PluginSettingFilter.CategoryOf(key)));
        Assert.Equal(PluginSettingCategory.Other, PluginSettingFilter.CategoryOf("FutureSetting"));
        foreach (var (name, section) in sections)
        {
            var matched = Enum.GetValues<PluginSettingCategory>().Where(c => c != PluginSettingCategory.All)
                .Where(c => new PluginSettingFilter(c, "", false)
                    .Matches(name, section["Name"], "", section["Type"], true));
            Assert.Equal(PluginSettingFilter.CategoryOf(name), Assert.Single(matched));
        }
    }

    [Theory]
    [InlineData(" fPs   目标  ", true)]
    [InlineData("帧数", true)]
    [InlineData("targetfps", true)]
    [InlineData("上限", true)]
    [InlineData("帧率 镜头", false)]
    public void SearchMatchesSectionAliasAndTranslatedNames(string query, bool expected)
    {
        var filter = new PluginSettingFilter(PluginSettingCategory.FrameRate, query, false);
        Assert.Equal(expected, filter.Matches("TargetFps", "目标帧率", "帧率上限", "int", false));
    }

    [Fact]
    public void EnabledOnlyExcludesNonSwitchesEvenWhenTheirNumericValueIsOne()
    {
        var filter = new PluginSettingFilter(PluginSettingCategory.Interface, "UID", true);
        Assert.True(filter.Matches("HideUID", "隐藏UID", "", "bool", true));
        Assert.False(filter.Matches("HideUID", "隐藏UID", "", "bool", false));
        Assert.False(filter.Matches("HideUID", "隐藏UID", "", "int", true));
        Assert.False(filter.Matches("CustomTitleText", "隐藏UID", "", "string", true));
        Assert.False(filter.Matches("FovUnlock", "隐藏UID", "", "bool", true));
        Assert.False(filter.Matches("DisableDamageText", "伤害", "", "bool", true));
    }
}
