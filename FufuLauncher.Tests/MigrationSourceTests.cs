using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class MigrationSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "FocalorsMigration-" + Guid.NewGuid().ToString("N"));
    public MigrationSourceTests() => Directory.CreateDirectory(Path.Combine(_root, "Settings"));
    private void Config(string text) => File.WriteAllText(Path.Combine(_root, "Settings/paths.json"), text);

    [Fact] public void NewUserWithoutLegacyDataCanContinue() =>
        Assert.Equal(Path.Combine(_root, "Data"), MigrationSource.Resolve(_root));

    [Theory]
    [InlineData("{}")]
    [InlineData("broken json")]
    [InlineData("{\"DataDir\":null}")]
    [InlineData("{\"DataDir\":\"\"}")]
    [InlineData("{\"DataDir\":123}")]
    [InlineData("{\"DataDir\":\"relative/path\"}")]
    public void InvalidLegacyConfigOffersRecoverableError(string config)
    {
        Config(config);
        Assert.Throws<MigrationSourceException>(() => MigrationSource.Resolve(_root));
        Assert.Equal(config, File.ReadAllText(Path.Combine(_root, "Settings/paths.json")));
    }

    [Fact] public void DisconnectedLegacyDirectoryOffersRecovery()
    {
        Config(System.Text.Json.JsonSerializer.Serialize(new { DataDir = Path.Combine(_root, "missing-drive") }));
        Assert.Throws<MigrationSourceException>(() => MigrationSource.Resolve(_root));
    }

    [Fact] public void SelectedDirectoryOverridesBrokenLegacyConfig()
    {
        Config("broken json");
        var selected = Path.Combine(_root, "selected");
        Directory.CreateDirectory(selected);
        File.WriteAllText(Path.Combine(selected, "LocalSettings.db"), "fixture");
        Assert.Equal(selected, MigrationSource.Resolve(_root, selected));
        Assert.Equal("broken json", File.ReadAllText(Path.Combine(_root, "Settings/paths.json")));
    }

    [Fact] public void EmptySelectedFolderDoesNotSilentlyImport()
    {
        Assert.Throws<MigrationSourceException>(() => MigrationSource.Resolve(_root, _root));
    }

    [Fact] public void ValidLegacyPathRemainsUsable()
    {
        var data = Directory.CreateDirectory(Path.Combine(_root, "Data")).FullName;
        File.WriteAllText(Path.Combine(data, "LocalSettings.db"), "fixture");
        Config(System.Text.Json.JsonSerializer.Serialize(new { DataDir = data }));
        Assert.Equal(data, MigrationSource.Resolve(_root));
    }

    [Theory]
    [InlineData(32, "正在使用", true)]
    [InlineData(33, "正在使用", true)]
    [InlineData(112, "磁盘空间", false)]
    [InlineData(5, "权限", true)]
    public void RecoveryUsesCauseWithoutLeakingPrivatePath(int code, string reason, bool canStartFresh)
    {
        var error = new IOException(@"C:\private\filelist.txt", unchecked((int)0x80070000) | code);
        var advice = MigrationAdvice.Describe(error);
        Assert.Contains(reason, advice.Reason);
        Assert.DoesNotContain("private", advice.ToString());
        Assert.DoesNotContain("filelist.txt", advice.ToString());
        Assert.Equal(canStartFresh, advice.AllowFresh);
        Assert.False(advice.AllowLocation);
    }

    [Fact] public void MissingDriveSuggestsReconnectingBeforeManualSelection()
    {
        Config(System.Text.Json.JsonSerializer.Serialize(new { DataDir = Path.Combine(_root, "offline") }));
        var ex = Assert.Throws<MigrationSourceException>(() => MigrationSource.Resolve(_root));
        var advice = MigrationAdvice.Describe(ex);
        Assert.Contains("接好硬盘", advice.Action);
        Assert.True(advice.AllowLocation);
        Assert.True(advice.AllowFresh);
    }

    [Fact] public void RunningInstanceMustNotBeBypassedByCreatingAnotherProfile()
    {
        var advice = MigrationAdvice.Describe(new MigrationBusyException());
        Assert.False(advice.AllowFresh);
        Assert.Contains("托盘", advice.Action);
    }

    [Fact] public void MissingDatabaseDoesNotExposeDatabaseException()
    {
        var ex = Assert.Throws<MigrationSourceException>(() => MigrationSource.Resolve(_root, _root));
        var advice = MigrationAdvice.Describe(ex);
        Assert.Contains("缺少", advice.Reason);
        Assert.DoesNotContain("LocalSettings.db", advice.ToString());
    }

    public void Dispose() => Directory.Delete(_root, true);
}
