using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PluginConfigCatalogTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("plugin-targets-");

    public void Dispose() => _root.Delete(true);

    private string Add(string folder, string name, string contents = "")
    {
        var path = Path.Combine(_root.CreateSubdirectory(folder).FullName, name);
        File.WriteAllText(path, contents);
        return path;
    }

    [Fact]
    public void ScanningDoesNotCreateOrModifyPlugins()
    {
        var missing = Path.Combine(_root.FullName, "Plugins");
        Assert.Empty(PluginConfigCatalog.Scan(missing));
        Assert.False(Directory.Exists(missing));

        Add("NoConfig", "test.dll");
        Add("NoBinary", "config.ini");
        var ini = Add("Off", "options.ini", "[General]\nName = Custom\nDeveloper = Sample\n[Settings]\nName = Wrong");
        var disabled = Add("Off", "test.dll.disabled");
        var before = File.GetLastWriteTimeUtc(ini);
        var target = Assert.Single(PluginConfigCatalog.Scan(_root.FullName));
        Assert.Equal("Custom", target.Name);
        Assert.Equal("Sample", target.Developer);
        Assert.Equal(ini, target.ConfigPath);
        Assert.Equal(disabled, target.BinaryPath);
        Assert.Equal(before, File.GetLastWriteTimeUtc(ini));
        Assert.False(File.Exists(Path.Combine(_root.FullName, "NoConfig", "config.ini")));
        Assert.True(PluginConfigCatalog.IsAvailable(target));
        File.Delete(ini);
        Assert.False(PluginConfigCatalog.IsAvailable(target));
    }

    [Fact]
    public void DifferentFoldersWithTheSameNameRemainDistinctAndPreferConfigIni()
    {
        Add("A", "other.ini", "[General]\nName=Other");
        Add("A", "config.ini", "[general]\nname=FPS");
        Add("A", "a.dll");
        Add("B", "Config.ini", "[General]\nName=FPS");
        var disabled = Add("B", "b.disabled");
        var targets = PluginConfigCatalog.Scan(_root.FullName);
        Assert.Equal(2, targets.Count);
        Assert.All(targets, t => Assert.Equal("FPS", t.Name));
        Assert.Equal(2, targets.Select(t => t.ConfigPath).Distinct().Count());
        var second = targets.Single(t => t.Folder == "B");
        File.Move(disabled, Path.ChangeExtension(disabled, ".dll"));
        Assert.False(PluginConfigCatalog.IsAvailable(second));
        Assert.True(PluginConfigCatalog.IsAvailable(targets.Single(t => t.Folder == "A")));
    }
}
