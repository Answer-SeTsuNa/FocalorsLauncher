using FufuLauncher.Helpers;
using Xunit;
using Sections = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>;

namespace FufuLauncher.Tests;

public sealed class CompatibilityCheckTests
{
    private static Sections Make(params string[] enabled)
    {
        var all = new Sections(StringComparer.OrdinalIgnoreCase)
        {
            ["TargetFps"] = new() { ["Value"] = "160" },
            ["CameraOffsetY"] = new() { ["Value"] = "5" },
            ["CustomTitleText"] = new() { ["Value"] = "标题" }
        };
        foreach (string name in enabled)
            all[name] = new() { ["Type"] = "bool", ["Value"] = "1" };
        return all;
    }

    [Theory]
    [InlineData("EnableFreeCam")]
    [InlineData("RemoveTeamAnim")]
    [InlineData("FpsUnlock")]
    [InlineData("UseSystemCursor")]
    [InlineData("FovUnlock")]
    [InlineData("HideUID")]
    public void CopyChangesOneSettingAndCanBeReverted(string section)
    {
        var source = Make(section, "EnableCameraOffset", "HideProfileUID");
        var check = CompatibilityCheck.Choices.Single(c => c.Key == section);
        var result = check.Copy(source);
        Assert.False(check.AppliesTo(result));
        Assert.True(check.AppliesTo(source));
        Assert.Equal("1", source[section]["Value"]);
        Assert.Equal("0", result[section]["Value"]);
        Assert.Equal(section, Assert.Single(PluginPresetFile.ValuesForIni(result, source)).Key);
        Assert.Equal("1", Assert.Single(PluginPresetFile.ValuesForIni(source, result)).Value["Value"]);
        foreach (var (name, values) in source)
            Assert.NotSame(values, result[name]);
        Assert.Equal("160", result["TargetFps"]["Value"]);
        Assert.Equal("5", result["CameraOffsetY"]["Value"]);
        Assert.Equal("1", result["HideProfileUID"]["Value"]);
    }

    [Fact]
    public void RejectsExternalChangesAndSectionsUnavailableInTheInstalledPlugin()
    {
        var check = CompatibilityCheck.Choices.Single(c => c.Key == "FpsUnlock");
        var source = Make("FpsUnlock");
        var actual = Make("FpsUnlock");
        Assert.True(check.MatchesInstallation(source, actual));
        actual["TargetFps"]["Value"] = "90";
        Assert.False(check.MatchesInstallation(source, actual));
        Assert.False(check.MatchesInstallation(source, Make()));
        Assert.False(check.MatchesInstallation(source, Make("DEV", "FpsUnlock")));
    }

    [Fact]
    public void CameraAdviceRequiresBothSettings()
    {
        var check = CompatibilityCheck.Choices.Single(c => c.Key == "FovUnlock");
        Assert.False(check.AppliesTo(Make("FovUnlock")));
        Assert.False(check.AppliesTo(Make("EnableCameraOffset")));
        Assert.True(check.AppliesTo(Make("FovUnlock", "EnableCameraOffset")));
    }

    [Fact]
    public void NoBlindEditsWhenCauseUnknownOrOptionMissing()
    {
        var source = Make();
        foreach (var check in CompatibilityCheck.Choices)
        {
            Assert.False(check.AppliesTo(source));
            Assert.Throws<InvalidOperationException>(() => check.Copy(source));
            Assert.False(string.IsNullOrWhiteSpace(check.Guidance));
        }
    }
}
