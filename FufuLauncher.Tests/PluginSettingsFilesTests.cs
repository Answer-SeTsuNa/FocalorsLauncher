using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class PluginSettingsFilesTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("settings-resume-");
    private string Ini => Path.Combine(_directory.FullName, "config.ini");
    private string Dll => Path.Combine(_directory.FullName, "plugin.dll");
    private string Preset => Path.Combine(_directory.FullName, "one.json");

    public PluginSettingsFilesTests()
    {
        File.WriteAllText(Ini, "[Example]");
        File.WriteAllText(Preset, "{}");
    }

    public void Dispose() => _directory.Delete(true);

    private PluginSettingsFiles Read() =>
        PluginSettingsFiles.Capture(Ini, Dll, _directory.FullName, "legacy")!;

    [Fact]
    public void LocalWritesPreserveCacheButDoNotMaskOtherChanges()
    {
        var loaded = Read();
        Assert.True(loaded.Matches(Read()));
        File.AppendAllText(Ini, "\nValue=1");
        File.AppendAllText(Preset, " ");
        Assert.False(loaded.Matches(Read()));
        loaded.RecordSave(Ini);
        loaded.RecordSave(Preset);
        Assert.True(loaded.Matches(Read()));
        File.WriteAllText(Path.Combine(_directory.FullName, "active_state.json"), "{}");
        loaded.RecordSave(Preset);
        Assert.False(loaded.Matches(Read()));
    }

    [Fact]
    public void SameSizeExternalEditInvalidatesCache()
    {
        var loaded = Read();
        File.SetLastWriteTimeUtc(Preset, File.GetLastWriteTimeUtc(Preset).AddMinutes(2));
        Assert.False(loaded.Matches(Read()));
    }

    [Fact]
    public void RemovedOrRenamedPresetInvalidatesCache()
    {
        var loaded = Read();
        File.Move(Preset, Path.Combine(_directory.FullName, "two.json"));
        Assert.False(loaded.Matches(Read()));
    }

    [Fact]
    public void OnlyRelevantSubdirectoriesCount()
    {
        var loaded = Read();
        File.WriteAllText(Path.Combine(_directory.CreateSubdirectory("Backups").FullName, "backup.json"), "{}");
        Assert.True(loaded.Matches(Read()));
        File.WriteAllText(Path.Combine(_directory.CreateSubdirectory("legacy").FullName, "saved.json"), "{}");
        Assert.False(loaded.Matches(Read()));
    }

    [Fact]
    public void PluginAvailabilityAndPathArePartOfCacheKey()
    {
        var loaded = Read();
        Assert.False(loaded.Matches(PluginSettingsFiles.Capture(Ini, Dll + ".disabled", _directory.FullName, null)));
        File.WriteAllText(Dll, "test marker");
        Assert.False(loaded.Matches(Read()));
        var installed = Read();
        File.Delete(Dll);
        Assert.False(installed.Matches(Read()));
    }

    [Fact]
    public void MissingConfigurationOrDirectoryCannotBeReused()
    {
        var loaded = Read();
        Assert.False(loaded.Matches(PluginSettingsFiles.Capture(Ini, Dll, Ini + ".missing", null)));
        File.Delete(Ini);
        Assert.Null(PluginSettingsFiles.Capture(Ini, Dll, _directory.FullName, null));
        Assert.False(loaded.Matches(null));
    }
}
