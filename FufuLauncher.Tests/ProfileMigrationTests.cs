using System.IO.Compression;
using System.Security.Cryptography;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

[CollectionDefinition("Isolated migration", DisableParallelization = true)]
public sealed class IsolatedMigrationCollection { }

[Collection("Isolated migration")]
public sealed class ProfileMigrationTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "Focalors-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, string?> env = new();
    private string Old => Path.Combine(home, "中文下载");
    private string New => Path.Combine(LocalProfile.Root, "Data");
    private string Snapshot => Assert.Single(Directory.GetFiles(LocalProfile.Backups, "*.dpapi"));

    public ProfileMigrationTests()
    {
        foreach (var (key, value) in new[] { ("FUFU_TEST_RECT", "fixture"),
            ("FUFU_TEST_PROFILE_HOME", home), ("FUFU_PREVIEW_IMPORT", "1") })
        {
            env[key] = Environment.GetEnvironmentVariable(key);
            Environment.SetEnvironmentVariable(key, value);
        }
        Directory.CreateDirectory(Old);
        File.WriteAllText(Path.Combine(Old, "LocalSettings.db"), "fixture");
    }

    [Fact]
    public void SharedDownloadFolderOnlyImportsLauncherData()
    {
        string unrelated = Directory.CreateDirectory(Path.Combine(Old, "BaiduNetdisk")).FullName;
        using var held = File.Create(Path.Combine(unrelated, "YunUtilityService.exe"));
        string other = Directory.CreateDirectory(Path.Combine(Old, "Backgrounds", "unrelated")).FullName;
        using var unrelatedPhoto = File.Create(Path.Combine(other, "private.jpg"));
        using var large = File.Create(Path.Combine(Old, "download.iso"));
        large.SetLength((long)int.MaxValue + 4096);
        foreach (var file in new[] { "accounts.json", "cookies/1/session.json", "secrets/cookie.key",
            "archives/中文.db", "LocalSettings.db-wal", "PluginPresets/active_state.json",
            "Backgrounds/Home/1.webp", "filelist.txt", "secrets/other.key", "cookies/tool.exe" })
        {
            var path = Path.Combine(Old, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "fixture");
        }
        Assert.Null(MigrationRecovery.TryPrepare(selected: Old));
        Assert.Null(MigrationRecovery.TryPrepare(selected: Old));
        Assert.True(File.Exists(Path.Combine(Old, "filelist.txt")));
        Assert.False(Directory.Exists(Path.Combine(New, "BaiduNetdisk")));
        using var stream = new MemoryStream(ProtectedData.Unprotect(File.ReadAllBytes(Snapshot), null, DataProtectionScope.CurrentUser));
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        Assert.Equal(8, zip.Entries.Count);
        foreach (var entry in zip.Entries)
        {
            Assert.Equal("fixture", File.ReadAllText(Path.Combine(New, entry.FullName)));
            Assert.DoesNotContain("filelist", entry.FullName);
            Assert.DoesNotContain("other.key", entry.FullName);
            Assert.DoesNotContain("tool.exe", entry.FullName);
        }
    }

    [Theory]
    [InlineData("LocalSettings.db", false)]
    [InlineData("accounts.json", true)]
    public void ActualLockDoesNotLeavePartialProfileAndRetrySucceeds(string file, bool fresh)
    {
        var path = Path.Combine(Old, file);
        File.WriteAllText(path, "fixture");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var advice = MigrationRecovery.TryPrepare(selected: Old);
            Assert.NotNull(advice);
            Assert.Equal(fresh, advice.AllowFresh);
            Assert.Contains("使用", advice.Reason);
            Assert.False(Directory.Exists(LocalProfile.Root));
            Assert.Empty(Directory.GetDirectories(home, "FufuLauncher.Migration.*"));
        }
        Assert.Null(MigrationRecovery.TryPrepare(selected: Old));
        Assert.Equal("fixture", File.ReadAllText(Path.Combine(New, file)));
    }

    [Fact]
    public void LargeBackupBindsBlocksToTheirOrderAndFinalMarker()
    {
        var data = RandomNumberGenerator.GetBytes(9 * 1024 * 1024);
        File.WriteAllBytes(Path.Combine(Old, "gacha_data.json"), data);
        Assert.Null(MigrationRecovery.TryPrepare(backupOnly: true, selected: Old));
        Assert.False(Directory.Exists(LocalProfile.Root));
        using var reader = new BinaryReader(File.OpenRead(Snapshot));
        Assert.Equal("FLBK0002"u8.ToArray(), reader.ReadBytes(8));
        byte[] entropy = new byte[25];
        reader.ReadBytes(16).CopyTo(entropy, 0);
        using var stream = new MemoryStream();
        for (long i = 0; i < 2; ++i)
        {
            int length = reader.ReadInt32();
            Assert.Equal(i == 1, length < 0);
            var blob = reader.ReadBytes(Math.Abs(length));
            BitConverter.GetBytes(i).CopyTo(entropy, 16);
            entropy[24] = (byte)i;
            stream.Write(ProtectedData.Unprotect(blob, entropy, DataProtectionScope.CurrentUser));
            entropy[24] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => ProtectedData.Unprotect(blob, entropy, DataProtectionScope.CurrentUser));
        }
        Assert.Equal(reader.BaseStream.Length, reader.BaseStream.Position);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        using var payload = zip.GetEntry("gacha_data.json")!.Open();
        Assert.Equal(SHA256.HashData(data), SHA256.HashData(payload));
    }

    public void Dispose()
    {
        foreach (var (key, value) in env) Environment.SetEnvironmentVariable(key, value);
        Directory.Delete(home, true);
    }
}
