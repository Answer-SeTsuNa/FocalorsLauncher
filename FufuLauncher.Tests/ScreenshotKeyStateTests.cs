using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class ScreenshotKeyStateTests
{
    [Fact]
    public void RequiresANewPressAfterAltTab()
    {
        var key = new ScreenshotKeyState();
        Assert.False(key.Update(true, true, true, false));
        Assert.False(key.Update(true, false, true, false));
        Assert.False(key.Update(false, false, false, false));
        Assert.False(key.Update(true, true, true, false));
        Assert.False(key.Update(true, false, true, false));
        Assert.True(key.Update(true, true, true, false));
        Assert.False(key.Update(true, true, true, false));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ReleasingModifierDoesNotTurnAnIgnoredPressIntoAScreenshot(bool modifiers, bool system)
    {
        var key = new ScreenshotKeyState();
        key.Update(true, false, false, false);
        Assert.False(key.Update(true, true, modifiers, system));
        Assert.False(key.Update(true, true, true, false));
        key.Update(true, false, false, false);
        Assert.True(key.Update(true, true, true, false));
    }

    [Theory]
    [InlineData(0x09, false, true, true)]
    [InlineData(0x1B, false, true, true)]
    [InlineData(0x1B, true, false, true)]
    [InlineData(0x73, false, true, true)]
    [InlineData(0x5B, false, false, true)]
    [InlineData(0x5C, false, false, true)]
    [InlineData(0x7B, false, false, false)]
    [InlineData(0x2C, false, false, false)]
    public void RespectsSystemChords(int key, bool ctrl, bool alt, bool reserved) =>
        Assert.Equal(reserved, ScreenshotKeyState.IsSystemShortcut(key, ctrl, alt));
}
