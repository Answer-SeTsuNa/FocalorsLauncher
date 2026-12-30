using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

[Collection("Isolated migration")]
public sealed class ProfileStartupTests
{
    // Exercise the actual startup sequence in one private profile across restarts.
    [Fact]
    public void RestoreBeforeMovingAndRetryAfterReconnectNeverReadTheStaleProfile()
    {
        var home = Directory.CreateTempSubdirectory("Focalors-Startup-");
        var rect = Environment.GetEnvironmentVariable("FUFU_TEST_RECT");
        var previousHome = Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME");
        try
        {
            Environment.SetEnvironmentVariable("FUFU_TEST_RECT", "fixture");
            Environment.SetEnvironmentVariable("FUFU_TEST_PROFILE_HOME", home.FullName);
            Assert.True(LocalProfile.Preview);
            Assert.Equal(Path.Combine(home.FullName, "FufuLauncher.Local.Preview"), AppPaths.RootDir);
            Assert.Equal(SnapshotResult.Unchanged, AppPaths.PrepareForStartup());
            var original = AppPaths.DataDir;
            var originalCache = AppPaths.CacheDir;
            var drive = Path.Combine(home.FullName, "外置数据");
            var cache = Path.Combine(home.FullName, "外置缓存");
            var config = Path.Combine(AppPaths.SettingsDir, "paths.json");
            const string accounts = "accounts.json";
            File.WriteAllText(Path.Combine(original, accounts), "synthetic-A");
            File.WriteAllText(AppPaths.GamePlayTimeFile, """{"play":1}""");
            var backup = AppPaths.Snapshots.Create();
            File.WriteAllText(AppPaths.GamePlayTimeFile, """{"play":2}""");
            AppPaths.SaveCustomPaths(drive, cache);
            AppPaths.Snapshots.Request(backup.Name);
            Assert.Equal(SnapshotResult.Restored, AppPaths.PrepareForStartup());
            Assert.Equal(drive, AppPaths.DataDir);
            Assert.Equal(cache, AppPaths.CacheDir);
            Assert.Equal("""{"play":1}""", File.ReadAllText(AppPaths.GamePlayTimeFile));
            var safety = Assert.Single(AppPaths.Snapshots.List(), x => x.Kind == SnapshotKind.Safety);
            File.WriteAllText(Path.Combine(drive, accounts), "synthetic-B");
            AppPaths.Snapshots.Request(safety.Name);
            var paths = File.ReadAllBytes(config);
            Directory.Move(drive, drive + ".offline");
            for (int i = 0; i < 2; i++)
            {
                Assert.Equal(SnapshotResult.MissingDisk, AppPaths.PrepareForStartup());
                Assert.Equal(drive, AppPaths.MissingDataDir);
                Assert.NotEqual(original, AppPaths.DataDir);
                Assert.False(Directory.Exists(drive));
                Assert.Equal(paths, File.ReadAllBytes(config));
                Assert.Equal("synthetic-A", File.ReadAllText(Path.Combine(original, accounts)));
            }
            Directory.Move(drive + ".offline", drive);
            Assert.Equal(SnapshotResult.Restored, AppPaths.PrepareForStartup());
            Assert.Equal("""{"play":2}""", File.ReadAllText(AppPaths.GamePlayTimeFile));
            Assert.Equal("synthetic-B", File.ReadAllText(Path.Combine(AppPaths.DataDir, accounts)));
            Directory.Move(cache, cache + ".offline");
            Assert.Equal(SnapshotResult.Unchanged, AppPaths.PrepareForStartup());
            Assert.Null(AppPaths.MissingDataDir);
            Assert.Equal(cache, AppPaths.MissingCacheDir);
            Assert.Equal(originalCache, AppPaths.CacheDir);
            Assert.Equal(drive, AppPaths.DataDir);
            Assert.Equal(paths, File.ReadAllBytes(config));
            Directory.Move(cache + ".offline", cache);
            using (File.Open(config, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(SnapshotResult.MissingDisk, AppPaths.PrepareForStartup());
            File.WriteAllText(config, "{");
            Assert.Equal(SnapshotResult.MissingDisk, AppPaths.PrepareForStartup());
            Assert.True(AppPaths.StorageConfigUnavailable);
            Assert.Equal("{", File.ReadAllText(config));
            File.WriteAllBytes(config, paths);
            Assert.Equal(SnapshotResult.Unchanged, AppPaths.PrepareForStartup());
            Assert.False(AppPaths.HasMissingPaths);
            Assert.Equal(drive, AppPaths.DataDir);
            Assert.Equal(cache, AppPaths.CacheDir);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FUFU_TEST_RECT", rect);
            Environment.SetEnvironmentVariable("FUFU_TEST_PROFILE_HOME", previousHome);
            if (home.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                    StringComparison.OrdinalIgnoreCase) == true &&
                home.Name.StartsWith("Focalors-Startup-", StringComparison.Ordinal) &&
                !home.Attributes.HasFlag(FileAttributes.ReparsePoint))
                home.Delete(true);
        }
    }
}
