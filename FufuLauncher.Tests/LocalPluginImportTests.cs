using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalPluginImportTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("launcher-import-");
    private string Config => Path.Combine(_dir.FullName, "config.ini");

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void LooseFileProducesLocalConfig()
    {
        PluginConfigEntry.EnsureConfigFileEntry(_dir.FullName, "example.dll");
        Assert.Equal(new[] { "[General]", $"Name = {_dir.Name}", "File = example.dll" }, File.ReadAllLines(Config));
    }

    [Fact]
    public void ExistingFileSelectionRemainsByteIdentical()
    {
        File.WriteAllText(Config, "; read me\n[gEnErAl]\n Name = Original\n file = chosen.dll\n[Options]\nX=10");
        var original = File.ReadAllBytes(Config);
        PluginConfigEntry.EnsureConfigFileEntry(_dir.FullName, "different.dll");
        Assert.Equal(original, File.ReadAllBytes(Config));
    }

    [Theory]
    [InlineData("[General]\nName=Name\n[Options]\nFile=asset", "[General]\nName=Name\nFile = selected.dll\n[Options]\nFile=asset")]
    [InlineData("[General]\nFile=  \n[Options]\nKeep=1", "[General]\nFile = selected.dll\n[Options]\nKeep=1")]
    [InlineData("[Options]\nKeep=1", "[General]\nFile = selected.dll\n\n[Options]\nKeep=1")]
    public void ArchiveFillsOnlyTheMissingEntryAndIsIdempotent(string input, string expected)
    {
        File.WriteAllText(Config, input);
        File.WriteAllText(Path.Combine(_dir.FullName, "selected.dll"), "");
        PluginConfigEntry.EnsureConfigFileEntry(_dir.FullName);
        PluginConfigEntry.EnsureConfigFileEntry(_dir.FullName);
        Assert.Equal(expected.Split('\n'), File.ReadAllLines(Config));
    }

    [Fact]
    public void NoLocalModuleLeavesConfigAlone()
    {
        File.WriteAllText(Path.Combine(_dir.FullName, "module.dll.disabled"), "");
        PluginConfigEntry.EnsureConfigFileEntry(_dir.FullName);
        Assert.False(File.Exists(Config));
    }
}
