using System.IO.Compression;
using System.Security.Cryptography;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class UiResourceRecoveryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), $"Focalors-{Guid.NewGuid():N}", "中文安装目录");
    private string Exe => Path.Combine(root, "FufuLauncher.exe");
    private string Pri => Path.ChangeExtension(Exe, ".pri");
    private string Backup => Path.Combine(root, "LocalFiles", "WinUI.zip");
    private static readonly byte[] Good = "example of a version-specific resource"u8.ToArray();

    public UiResourceRecoveryTests() => Directory.CreateDirectory(Path.GetDirectoryName(Backup)!);

    private void Pack(bool damaged = false)
    {
        using var zip = ZipFile.Open(Backup, ZipArchiveMode.Create);
        var hash = Convert.ToHexString(SHA256.HashData(Good));
        using var stream = zip.CreateEntry($"1.1.5/{hash}.pri").Open();
        stream.Write(damaged ? "bad data"u8 : Good);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(37)]
    public void RepairsMissingEmptyAndCorruptResources(int length)
    {
        Pack();
        if (length >= 0) File.WriteAllBytes(Pri, new byte[length]);
        UiResourceRecovery.Ensure(Exe, "1.1.5");
        Assert.Equal(Good, File.ReadAllBytes(Pri));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));
    }

    [Fact]
    public void HealthyFileRemainsUntouched()
    {
        Pack();
        File.WriteAllBytes(Pri, Good);
        var timestamp = new DateTime(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Pri, timestamp);
        UiResourceRecovery.Ensure(Exe, "1.1.5");
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(Pri));
    }

    [Fact]
    public void RenamedHostGetsItsOwnPriAndNeverReplacesUnrelatedResources()
    {
        Pack();
        string renamed = Path.Combine(root, "芙卡洛斯启动器.exe");
        var alias = Path.ChangeExtension(renamed, ".pri");
        UiResourceRecovery.Ensure(renamed, "1.1.5");
        Assert.Equal(Good, File.ReadAllBytes(alias));
        File.WriteAllText(alias, "unrelated");
        UiResourceRecovery.Ensure(renamed, "1.1.5");
        Assert.Equal("unrelated", File.ReadAllText(alias));
    }

    [Theory]
    [InlineData(true, "1.1.5")]
    [InlineData(false, "1.1.6")]
    public void CorruptOrStaleBackupsCannotReplaceInstalledFiles(bool damaged, string version)
    {
        Pack(damaged);
        File.WriteAllText(Pri, "preserve");
        UiResourceRecovery.Ensure(Exe, version);
        Assert.Equal("preserve", File.ReadAllText(Pri));
    }

    [Fact]
    public void NoBackupOrUnreadableZipStillAllowsNormalStartup()
    {
        File.WriteAllBytes(Pri, Good);
        UiResourceRecovery.Ensure(Exe, "1.1.5");
        File.WriteAllText(Backup, "broken zip");
        UiResourceRecovery.Ensure(Exe, "1.1.5");
        Assert.Equal(Good, File.ReadAllBytes(Pri));
    }

    public void Dispose() => Directory.Delete(Directory.GetParent(root)!.FullName, true);
}
