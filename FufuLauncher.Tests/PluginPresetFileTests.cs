using System.Text;
using System.Text.Json;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

using Sections = Dictionary<string, Dictionary<string, string>>;

public sealed class PluginPresetFileTests
{
    internal static Sections Template()
    {
        var sections = new Sections(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "PluginDefaults.ini")))
        {
            if (line.StartsWith('[')) sections[line.Trim('[', ']')] = current = new(StringComparer.OrdinalIgnoreCase);
            else if (line.Contains('='))
            {
                var fields = line.Split('=', 2, StringSplitOptions.TrimEntries);
                current![fields[0]] = fields[1];
            }
        }
        return sections;
    }

    [Fact]
    public void EditOfInactivePluginSurvivesPresetReloadWithoutReplacingUnrelatedValues()
    {
        var before = Template();
        var after = Template();
        var preset = Template();
        after["TargetFps"]["Value"] = "153";
        preset["TargetFps"]["Name"] = "Saved label";
        preset["FpsUnlock"]["Value"] = "0";
        Assert.True(PluginPresetFile.MergeEditedValues(preset, before, after));
        Assert.Equal("153", preset["TargetFps"]["Value"]);
        Assert.Equal("Saved label", preset["TargetFps"]["Name"]);
        Assert.Equal("0", preset["FpsUnlock"]["Value"]);
        Assert.DoesNotContain("TargetFps", PluginPresetFile.ValuesForIni(preset, after).Keys);
        Assert.False(PluginPresetFile.MergeEditedValues(preset, before, after));
    }

    private static byte[] Payload(string fields) => Encoding.UTF8.GetBytes(
        """{"format":"FocalorsLauncher.Preset","version":1,"plugin":"FuFuPlugin","name":"A","settings":{""" +
        fields + "}}");

    [Fact]
    public void RoundTripIncludesAllVisibleValuesWithoutPluginMetadataOrDevelopmentOptions()
    {
        var template = Template();
        var data = Template();
        data["TargetFps"]["Value"] = "137";
        data["CustomTitleText"]["Value"] = "云与水";
        data["FpsUnlock"]["help"] = "private path";
        data["Unexpected"] = new() { ["Value"] = "secret" };
        var bytes = PluginPresetFile.Export("测试预设", data, template);
        var text = Encoding.UTF8.GetString(bytes);
        foreach (var key in new[] { "General", "DEV", "DebugConsole", "DumpOffsets", ".dll", "private path",
                     "help", "secret", "DllHash", "ActiveId", "FilePath" })
            Assert.DoesNotContain(key, text);
        var result = PluginPresetFile.Parse(bytes, template);
        Assert.Equal("测试预设", result.Name);
        Assert.Equal(PluginPresetFile.Defaults(template).Count, result.ImportedCount);
        foreach (var (section, values) in result.Settings) Assert.Equal(data[section]["Value"], values["Value"]);
        Assert.NotEqual("137", template["TargetFps"]["Value"]);
        Assert.False(template["FpsUnlock"].ContainsKey("help"));
    }

    [Fact]
    public void PartialImportUsesInstalledLocalDefaultsOnly()
    {
        var bytes = Payload("\"HideUID\":\"true\"");
        var result = PluginPresetFile.Parse(Encoding.UTF8.Preamble.ToArray().Concat(bytes).ToArray(), Template());
        Assert.Equal(1, result.ImportedCount);
        Assert.Equal("1", result.Settings["HideUID"]["Value"]);
        Assert.Equal(Template()["TargetFps"]["Value"], result.Settings["TargetFps"]["Value"]);
        Assert.True(result.Settings.ContainsKey("UseSystemCursor"));
        Assert.False(result.Settings.ContainsKey("DEV"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"General\":\"1\"")]
    [InlineData("\"DebugConsole\":\"1\"")]
    [InlineData("\"DumpOffsets\":\"1\"")]
    [InlineData("\"DEV\":\"1\"")]
    [InlineData("\"FilePath\":\"D:/test.ini\"")]
    [InlineData("\"HideUID\":\"1\",\"hideuid\":\"0\"")]
    [InlineData("\"HideUID\":true")]
    [InlineData("\"HideUID\":\"on\"")]
    [InlineData("\"HideUID\":{\"Value\":\"1\",\"help\":\"new\"}")]
    [InlineData("\"CustomTitleText\":\"a\\r\\n[DEV]\"")]
    [InlineData("\"CustomTitleText\":\"a\\u0000b\"")]
    [InlineData("\"TargetFps\":\"-1\"")]
    [InlineData("\"TargetFps\":\"1.5\"")]
    [InlineData("\"TargetFps\":\"100001\"")]
    [InlineData("\"RenderScaleValue\":\"NaN\"")]
    [InlineData("\"CameraOffsetX\":\"Infinity\"")]
    [InlineData("\"CameraOffsetY\":\"8\"")]
    [InlineData("\"AutoCookKey\":\"256\"")]
    [InlineData("\"RainbowFixedColorIdx\":\"9\"")]
    public void RejectsInvalidImportsWithoutChangingTheTemplate(string settings)
    {
        var template = Template();
        var before = JsonSerializer.Serialize(template);
        Assert.Throws<InvalidDataException>(() => PluginPresetFile.Parse(Payload(settings), template));
        Assert.Equal(before, JsonSerializer.Serialize(template));
    }

    [Fact]
    public void RejectsForeignFormatsAndOversizedFiles()
    {
        var text = Encoding.UTF8.GetString(Payload("\"HideUID\":\"1\""));
        foreach (var edited in new[] { text.Replace("FuFuPlugin", "FPS"), text.Replace(":1,", ":2,"),
                     text.Replace("\"name\":\"A\"", "\"name\":null"), text.Replace(":1,", ":\"1\","),
                     text.Replace("\"FuFuPlugin\"", "false"), text.Replace("\"FocalorsLauncher.Preset\"", "1"),
                     text.Replace("\"name\":", "\"id\":\"xyz\",\"name\":"), text.Replace("Preset", "Config"),
                     text.Replace("\"name\":\"A\"", "\"name\":\" \"") })
            Assert.Throws<InvalidDataException>(() => PluginPresetFile.Parse(Encoding.UTF8.GetBytes(edited), Template()));
        Assert.Throws<InvalidDataException>(() => PluginPresetFile.Parse(new byte[PluginPresetFile.MaxBytes + 1], Template()));
        Assert.ThrowsAny<JsonException>(() => PluginPresetFile.Parse("{"u8.ToArray(), Template()));
    }

    [Fact]
    public void DuplicateNamesAreDistinguishedAndBounded()
    {
        Assert.Equal("默认预设 (3)", PluginPresetFile.UniqueName(" 默认预设 ", ["默认预设", "默认预设 (2)"]));
        Assert.Equal("Work (2)", PluginPresetFile.UniqueName("Work", ["work"]));
        var name = new string('长', PluginPresetFile.MaxNameLength);
        Assert.Equal(PluginPresetFile.MaxNameLength, PluginPresetFile.UniqueName(name, [name]).Length);
        Assert.False(PluginPresetFile.IsValidName("abc\n"));
    }

    [Fact]
    public void SwitchOnlyWritesChangedPublicValues()
    {
        var preset = Template();
        preset["General"]["File"] = "different.dll";
        preset["HideUID"]["Value"] = "1";
        preset["HideUID"]["Name"] = "other name";
        preset["DebugConsole"]["Value"] = "1";
        var updates = PluginPresetFile.ValuesForIni(preset, Template());
        Assert.Equal("HideUID", Assert.Single(updates).Key);
        Assert.Equal("Value", Assert.Single(updates["HideUID"]).Key);
    }

    [Fact]
    public void FailedMarkerWriteRollsBackIniAndCleansTemporaryFiles()
    {
        var folder = Directory.CreateTempSubdirectory("FocalorsPreset-");
        var ini = Path.Combine(folder.FullName, "test.ini");
        var marker = Path.Combine(folder.FullName, "active_state.json");
        try
        {
            File.WriteAllText(ini, "previous");
            Directory.CreateDirectory(marker);
            var error = Record.Exception(() => PluginPresetFile.ApplyAndRecord(ini, folder.FullName, "A",
                () => PluginPresetFile.WriteAtomic(ini, "changed"u8.ToArray())));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Equal("previous", File.ReadAllText(ini));
            Assert.Empty(Directory.GetFiles(folder.FullName, "*.tmp"));
            Directory.Delete(marker);
            PluginPresetFile.ApplyAndRecord(ini, folder.FullName, "B",
                () => PluginPresetFile.WriteAtomic(ini, "active"u8.ToArray()));
            Assert.Equal("active", File.ReadAllText(ini));
            Assert.Equal("B", JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(marker))!["ActiveId"]);
            Assert.Throws<IOException>(() => PluginPresetFile.ApplyAndRecord(ini, folder.FullName, "C",
                () =>
                {
                    PluginPresetFile.WriteAtomic(ini, "partial"u8.ToArray());
                    throw new IOException("busy");
                }));
            Assert.Equal("active", File.ReadAllText(ini));
            Assert.Equal("B", JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(marker))!["ActiveId"]);
        }
        finally { folder.Delete(true); }
    }
}
