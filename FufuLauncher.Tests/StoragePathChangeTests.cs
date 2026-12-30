using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class StoragePathChangeTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("Focalors-Storage-");
    private string Data => Path.Combine(_root.FullName, "data");
    private string Cache => Path.Combine(_root.FullName, "cache");
    private string Target => Path.Combine(_root.FullName, "自定义 数据");
    private string Temp => Path.Combine(_root.FullName, "自定义 缓存");

    public StoragePathChangeTests()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Cache);
        Write(Data, "LocalSettings.db", "old");
        Write(Data, "PluginPresets/main.json", "preset");
        Write(Data, "download/git/pack.idx", "unrelated");
        Write(Cache, "ServerCache/assets/file", "cached");
        Write(Cache, "unrelated/file", "leave");
    }

    private static void Write(string root, string name, string content)
    {
        var file = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }

    [Fact]
    public void BothPathsPublishOnceAndOnlyCopyLauncherFiles()
    {
        int published = 0;
        StoragePathChange.Apply(Data, Cache, Target, Temp, () =>
        {
            published++;
            Assert.Equal("preset", File.ReadAllText(Path.Combine(Target, "PluginPresets/main.json")));
            Assert.Equal("cached", File.ReadAllText(Path.Combine(Temp, "ServerCache/assets/file")));
        });

        Assert.Equal(1, published);
        Assert.Equal("old", File.ReadAllText(Path.Combine(Data, "LocalSettings.db")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Target, "LocalSettings.db")));
        Assert.False(Directory.Exists(Path.Combine(Target, "download")));
        Assert.False(Directory.Exists(Path.Combine(Temp, "unrelated")));
        Assert.Equal("unrelated", File.ReadAllText(Path.Combine(Data, "download/git/pack.idx")));
        Assert.Equal("leave", File.ReadAllText(Path.Combine(Cache, "unrelated/file")));
    }

    [Fact]
    public void LegacyAchievementsMigrateWithCompletionAndProgress()
    {
        const string legacy = """
            [{"title":"天地万象","achievements":[
                {"id":80101,"title":"已完成","is_completed":true,"completion_timestamp":1700000000,"current":1,"total":1},
                {"id":80102,"title":"进行中","is_completed":false,"current":3,"total":10}]}]
            """;
        Write(Data, "achievements.json", legacy);
        StoragePathChange.Apply(Data, Cache, Target, Cache, () => { });
        var copied = File.ReadAllText(Path.Combine(Target, "achievements.json"));
        Assert.Equal(legacy, copied);
        Assert.Equal(legacy, File.ReadAllText(Path.Combine(Data, "achievements.json")));
        Assert.False(File.Exists(Path.Combine(Target, "achievements.db")));
        using var json = System.Text.Json.JsonDocument.Parse(copied);
        var entries = json.RootElement[0].GetProperty("achievements");
        Assert.True(entries[0].GetProperty("is_completed").GetBoolean());
        Assert.Equal(3, entries[1].GetProperty("current").GetInt32());
    }

    [Fact]
    public void LegacyAchievementFileBlocksConflictingDestination()
    {
        Write(Target, "achievements.json", "other");
        Assert.Throws<IOException>(() => StoragePathChange.Apply(Data, Cache, Target, Cache, () => Assert.Fail()));
        Assert.Equal("other", File.ReadAllText(Path.Combine(Target, "achievements.json")));
        Assert.False(File.Exists(Path.Combine(Target, "LocalSettings.db")));
    }

    [Fact]
    public void RejectsAConflictWithoutChangingEitherProfile()
    {
        Write(Target, "LocalSettings.db", "other");
        Assert.Throws<IOException>(() => StoragePathChange.Apply(Data, Cache, Target, Temp, () => Assert.Fail("Should not publish")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Data, "LocalSettings.db")));
        Assert.Equal("other", File.ReadAllText(Path.Combine(Target, "LocalSettings.db")));
    }

    [Fact]
    public void ConfigWriteFailureRollsBackBothDestinations()
    {
        Write(Target, "notes.txt", "preserve");
        Assert.Throws<IOException>(() => StoragePathChange.Apply(Data, Cache, Target, Temp, () => throw new IOException()));
        Assert.Equal("preserve", File.ReadAllText(Assert.Single(Directory.GetFiles(Target))));
        Assert.Empty(Directory.GetDirectories(Target));
        Assert.Empty(Directory.GetFileSystemEntries(Temp));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Data, "LocalSettings.db")));
    }

    [Fact]
    public void LockedDataDoesNotLeaveAnIncompleteCopy()
    {
        using var held = File.Open(Path.Combine(Data, "LocalSettings.db"), FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.ThrowsAny<IOException>(() => StoragePathChange.Apply(Data, Cache, Target, Temp, () => Assert.Fail("Should not publish")));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Empty(Directory.GetFileSystemEntries(Temp));
    }

    [Fact]
    public void RejectsCrossedOrNestedDirectories()
    {
        Assert.Throws<InvalidDataException>(() => StoragePathChange.Validate(Data, Cache, Cache, Data));
        Assert.Throws<InvalidDataException>(() => StoragePathChange.Validate(Data, Cache, Path.Combine(Data, "sub"), Temp));
        Assert.Throws<InvalidDataException>(() => StoragePathChange.Validate(Data, Cache, Target, Path.Combine(Target, "sub")));
        Assert.Throws<InvalidDataException>(() => StoragePathChange.Validate(Data, Cache, Target, _root.FullName));
    }

    [Fact]
    public void TestingAPathNeverRecreatesAMissingDriveOrOverwritesFiles()
    {
        Assert.ThrowsAny<IOException>(() => StoragePathChange.ProbeWriteAccess(Target));
        Assert.False(Directory.Exists(Target));
        Write(Data, $".write_test_{Environment.ProcessId}.tmp", "mine");
        StoragePathChange.ProbeWriteAccess(Data);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(Data, $".write_test_{Environment.ProcessId}.tmp")));
        Assert.Empty(Directory.GetFiles(Data, ".fufu-write-*"));
    }

    [Fact]
    public void ChangingOnlyCacheDoesNotOpenDatabase()
    {
        using var held = File.Open(Path.Combine(Data, "LocalSettings.db"), FileMode.Open, FileAccess.Read, FileShare.None);
        StoragePathChange.Apply(Data, Cache, Data, Temp, () => { });
        Assert.Equal("cached", File.ReadAllText(Path.Combine(Temp, "ServerCache/assets/file")));
    }

    public void Dispose()
    {
        if (_root.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                StringComparison.OrdinalIgnoreCase) == true &&
            _root.Name.StartsWith("Focalors-Storage-", StringComparison.Ordinal) &&
            !_root.Attributes.HasFlag(FileAttributes.ReparsePoint))
            _root.Delete(recursive: true);
    }
}
