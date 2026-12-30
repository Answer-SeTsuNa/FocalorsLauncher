using System.Text;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PresetEncodingTests
{
    [Theory]
    [InlineData("utf8", "\r\n", "")]
    [InlineData("utf8", "\n", "\n")]
    [InlineData("utf8bom", "\r\n", "\r\n")]
    [InlineData("utf8bom", "\n", "")]
    [InlineData("unicode", "\r", "\r")]
    [InlineData("unicode", "\r\n", "\n")]
    public void RoundTripPreservesFormat(string charset, string separator, string ending)
    {
        var encoding = charset switch
        {
            "unicode" => Encoding.Unicode,
            "utf8bom" => Encoding.UTF8,
            _ => new UTF8Encoding(false)
        };
        const string value = "\tValue=  1  ";
        string[] lines = ["; 说明", "[Option]", value];
        byte[] original = [.. encoding.GetPreamble(), .. encoding.GetBytes(string.Join(separator, lines) + ending)];
        lines[2] = PluginPresetFile.ReplaceIniValue(value, "0");
        Assert.Equal("\tValue=  0  ", lines[2]);
        var other = PluginPresetFile.EncodeIni(original, lines);
        Assert.NotEqual(original, other);
        lines[2] = PluginPresetFile.ReplaceIniValue(lines[2], "1");
        Assert.Equal(original, PluginPresetFile.EncodeIni(other, lines));
    }

    [Fact]
    public void ValueCanContainEqualsAndTrailingBlankLinesArePreserved()
    {
        byte[] original = "Value = a=b\n\n"u8.ToArray();
        Assert.Equal(original, PluginPresetFile.EncodeIni(original,
            [PluginPresetFile.ReplaceIniValue("Value = ", "a=b"), ""]));
    }
}
