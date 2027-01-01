using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FufuLauncher.Helpers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalSnapshotsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("local-backup-");
    private string Data => Path.Combine(_root.FullName, "数据");
    private string Plugins => Path.Combine(_root.FullName, "Plugins");
    private string Backups => Path.Combine(_root.FullName, "Backups");
    private string Ini => Path.Combine(Plugins, "FuFuPlugin", "config.ini");
    private string TimeFile => Path.Combine(Data, "game_play_time.json");
    private string Db => Path.Combine(Data, "LocalSettings.db");
    private LocalSnapshots Store => new(Data, Plugins, Backups);

    public LocalSnapshotsTests()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Path.GetDirectoryName(Ini)!);
        File.WriteAllText(Ini, "[settings]\nexample=first\n");
    }

    public void Dispose() => _root.Delete(true);

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ConnectionString);
        db.Open();
        return db;
    }

    private static object? Sql(SqliteConnection db, string query)
    {
        using var command = db.CreateCommand();
        command.CommandText = query;
        return command.ExecuteScalar();
    }

    private void Settings()
    {
        using var db = Open(Db);
        Sql(db, "CREATE TABLE Settings(Key TEXT PRIMARY KEY,Value TEXT); INSERT INTO Settings VALUES('AppLanguage','zh'),('PrivateExample','unrelated-content');");
    }

    private byte[] Plain(LocalSnapshot item)
    {
        using var memory = new MemoryStream();
        ProfileBackup.ReadArchive(Path.Combine(Backups, item.Name), memory);
        return memory.ToArray();
    }

    [Fact]
    public void InventorySnapshotRestoresOnlyRecognizedRoleFilesAndKeepsSafetyCopy()
    {
        var main = Path.Combine(Data, "inventory_cn_gf01_100000001.json");
        var other = Path.Combine(Data, "inventory_cn_qd01_100000002.json");
        var unrelated = Path.Combine(Data, "inventory_cn_gf01_login.json");
        File.WriteAllText(main, """{"Items":[{"Id":1,"TargetCount":100}]}""");
        File.WriteAllText(other, """{"Items":[{"Id":1,"TargetCount":5}]}""");
        File.WriteAllText(unrelated, "private");
        var item = Store.Create();
        File.WriteAllText(main, """{"Items":[{"Id":1,"TargetCount":1,"OwnedCount":73}],"LastUpdateTime":321}""");
        File.WriteAllText(other, "{}");
        File.WriteAllText(unrelated, "leave");
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("1", false));
        var restored = InventoryCache.Parse(File.ReadAllText(main));
        Assert.Equal(100, Assert.Single(restored.Items).TargetCount);
        Assert.Equal(73, Assert.Single(restored.Items).OwnedCount);
        Assert.Equal(321, restored.LastUpdateTime);
        Assert.Equal(5, Assert.Single(InventoryCache.Parse(File.ReadAllText(other)).Items).TargetCount);
        Assert.Equal("leave", File.ReadAllText(unrelated));
        Assert.Contains(Store.List(), snapshot => snapshot.Kind == SnapshotKind.Safety);
    }

    [Fact]
    public void CorruptInventoryCanBeRecoveredWithoutDiscardingItsOriginalBytes()
    {
        var path = Path.Combine(Data, "inventory_cn_gf01_100000001.json");
        File.WriteAllText(path, """{"Items":[{"Id":1,"TargetCount":80,"OwnedCount":44}]}""");
        var snapshot = Store.Create();
        File.WriteAllText(path, "{bad-cache");
        Store.Request(snapshot.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("1", false));
        var restored = Assert.Single(InventoryCache.Parse(File.ReadAllText(path)).Items);
        Assert.True(restored.StockUnknown);
        Assert.Equal(80, restored.TargetCount);
        Assert.Equal("{bad-cache", File.ReadAllText(Assert.Single(Directory.GetFiles(Data, "*.unreadable"))));
    }

    [Fact]
    public void CurrentWishDatabaseIsRestoredButUnrelatedDatabasesAreProtected()
    {
        var path = Path.Combine(Data, "metadata.db");
        using (var db = Open(path))
            Sql(db, """
                CREATE TABLE Metadata(Name TEXT PRIMARY KEY,ItemId TEXT);
                CREATE TABLE GachaLogs(Id TEXT,Uid TEXT,GachaType TEXT,ItemId TEXT,Count TEXT,Time TEXT,
                    Name TEXT,Lang TEXT,ItemType TEXT,RankType TEXT,PRIMARY KEY(Id,Uid));
                INSERT INTO GachaLogs(Id,Uid,GachaType) VALUES('99','10','901');
                """);
        var item = Store.Create();
        using (var db = Open(path)) Sql(db, "INSERT INTO GachaLogs(Id,Uid,GachaType) VALUES('99','11','301')");
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("1", false));
        using (var db = Open(path))
        {
            Assert.Equal(1L, Sql(db, "SELECT COUNT(*) FROM GachaLogs"));
            Assert.Equal("901", Sql(db, "SELECT GachaType FROM GachaLogs"));
            Sql(db, "CREATE TABLE OtherApp(PrivateData TEXT)");
        }
        var safe = Store.Create();
        using (var zip = new ZipArchive(new MemoryStream(Plain(safe)), ZipArchiveMode.Read))
            Assert.Null(zip.GetEntry("metadata.db"));
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.RestoreFailed, Store.Prepare("1", false));
        using var check = Open(path);
        Assert.Equal(0L, Sql(check, "SELECT COUNT(*) FROM OtherApp"));
    }

    [Fact]
    public void FirstUseDoesNotBackUpDefaultsAndEachUpgradeRunsOnce()
    {
        Assert.Equal(SnapshotResult.Unchanged, Store.Prepare("1", false));
        Settings();
        Assert.Equal(SnapshotResult.Unchanged, Store.Prepare("1", false));
        Assert.Empty(Store.List());
        Assert.Equal(SnapshotResult.BackedUp, Store.Prepare("2", false));
        Assert.Equal(SnapshotResult.Unchanged, Store.Prepare("2", false));
        Assert.Equal(SnapshotKind.Upgrade, Assert.Single(Store.List()).Kind);
        Assert.Equal(SnapshotResult.MissingDisk, Store.Prepare("3", true));
        Assert.Single(Store.List());
    }

    [Fact]
    public void OnlyNamedDataIsCapturedAndLoginRelatedSettingsRemainUntouched()
    {
        Settings();
        var presets = Directory.CreateDirectory(Path.Combine(Data, "PluginPresets")).FullName;
        var preset = Path.Combine(presets, $"{Guid.NewGuid():D}.json");
        File.WriteAllText(preset, "{\"example\":1}");
        File.WriteAllText(Path.Combine(presets, "unrelated.json"), "{}");
        File.WriteAllText(TimeFile, "{\"time\":3}");
        foreach (string name in new[] { "game_accounts.json", "test.dll", "filelist.txt", "other.json" })
            File.WriteAllText(Path.Combine(Data, name), "must not be in snapshot");
        var item = Store.Create();
        using (var zip = new ZipArchive(new MemoryStream(Plain(item))))
        {
            Assert.Equal(4, zip.Entries.Count);
            using var contents = new StreamReader(zip.GetEntry("preferences.json")!.Open());
            Assert.Equal("{\"AppLanguage\":\"zh\"}", contents.ReadToEnd());
        }
        using (var db = Open(Db))
            Sql(db, "UPDATE Settings SET Value='new'; INSERT INTO Settings VALUES('IsAutoCheckinEnabled','true');");
        File.WriteAllText(TimeFile, "{}");
        File.Delete(preset);
        File.WriteAllText(Ini, "recent");
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("1", false));
        Assert.Contains("first", File.ReadAllText(Ini));
        Assert.Equal("{\"time\":3}", File.ReadAllText(TimeFile));
        Assert.True(File.Exists(preset));
        using (var db = Open(Db))
        {
            Assert.Equal("new", Sql(db, "SELECT Value FROM Settings WHERE Key='PrivateExample'"));
            Assert.Equal("zh", Sql(db, "SELECT Value FROM Settings WHERE Key='AppLanguage'"));
            Assert.Null(Sql(db, "SELECT Value FROM Settings WHERE Key='IsAutoCheckinEnabled'"));
        }
        var safety = Assert.Single(Store.List(), x => x.Kind == SnapshotKind.Safety);
        Store.Request(safety.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("1", false));
        Assert.Equal("recent", File.ReadAllText(Ini));
        Assert.Equal("{}", File.ReadAllText(TimeFile));
    }

    [Fact]
    public void CapturesCommittedWalAndDoesNotCreateOrRestoreUnrelatedFiles()
    {
        var path = Path.Combine(Data, "achievements.db");
        LocalSnapshot item;
        using (var db = Open(path))
        {
            Sql(db, "PRAGMA journal_mode=WAL;");
            Sql(db, "CREATE TABLE A(n INTEGER); INSERT INTO A VALUES(42);");
            Assert.True(File.Exists(path + "-wal"));
            item = Store.Create();
            Sql(db, "UPDATE A SET n=1;");
        }
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("x", false));
        using var reopened = Open(path);
        Assert.Equal(42L, Sql(reopened, "SELECT n FROM A"));
        Assert.DoesNotContain(Directory.GetFiles(Data), p => p.EndsWith(".new") || p.EndsWith(".old"));
    }

    [Fact]
    public void LockedFileOrDamagedArchiveLeavesLiveConfigAndClearsRequest()
    {
        File.WriteAllText(TimeFile, "{}");
        var item = Store.Create();
        File.WriteAllText(Ini, "current");
        File.WriteAllText(TimeFile, "{\"new\":1}");
        Store.Request(item.Name);
        using (File.Open(Ini, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Equal(SnapshotResult.RestoreFailed, Store.Prepare("x", false));
        Assert.Contains("new", File.ReadAllText(TimeFile));
        Store.Request(item.Name);
        File.WriteAllText(Path.Combine(Backups, item.Name), "truncated");
        Assert.Equal(SnapshotResult.RestoreFailed, Store.Prepare("x", false));
        Assert.Equal("current", File.ReadAllText(Ini));
        Assert.False(File.Exists(Path.Combine(Backups, "restore.request")));
        Assert.False(File.Exists(Path.Combine(Backups, "restore.journal")));
    }

    [Fact]
    public void BoundedEncryptedStreamSupportsMultipleBlocksAndRejectsTruncation()
    {
        string path = Path.Combine(_root.FullName, "chunks.dpapi");
        var original = RandomNumberGenerator.GetBytes(8388608 + 129);
        ProfileBackup.CreateArchive(path, stream => stream.Write(original));
        using var actual = new MemoryStream();
        ProfileBackup.ReadArchive(path, actual);
        Assert.True(actual.ToArray().AsSpan().SequenceEqual(original));
        using (var shortFile = File.OpenWrite(path)) shortFile.SetLength(shortFile.Length - 1);
        Assert.Throws<EndOfStreamException>(() => ProfileBackup.ReadArchive(path, Stream.Null));
    }

    [Theory]
    [InlineData("../other.json")]
    [InlineData("Plugins/FuFuPlugin/test.dll")]
    [InlineData("PluginPresets/../example.json")]
    [InlineData("game_accounts.json")]
    [InlineData("current_profile.txt")]
    [InlineData("Plugins/FuFuPlugin/config.ini:alternate")]
    public void RejectsNonApplicationTargetsBeforeWriting(string key)
    {
        var item = Store.Create();
        var path = Path.Combine(Backups, item.Name);
        File.Delete(path);
        ProfileBackup.CreateArchive(path, stream =>
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Create, true);
            using var output = zip.CreateEntry(key).Open();
            output.Write("{}"u8);
        });
        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.RestoreFailed, Store.Prepare("x", false));
        Assert.Single(Store.List());
        Assert.Empty(Directory.GetFiles(Data));
    }

    [Fact]
    public void SettingsOnlySnapshotLeavesTheCurrentAchievementProfileAlone()
    {
        File.WriteAllText(Path.Combine(Data, "current_profile.txt"), "存档A");
        var item = Store.Create();
        File.WriteAllText(Path.Combine(Data, "current_profile.txt"), "存档B");

        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("x", false));
        Assert.Equal("存档B", File.ReadAllText(Path.Combine(Data, "current_profile.txt")));
    }

    [Fact]
    public void RestoringLegacySnapshotClearsCurrentProfileIdentity()
    {
        using (var db = Open(Path.Combine(Data, "achievements.db")))
            Sql(db, "CREATE TABLE Achievements(Id INTEGER); INSERT INTO Achievements VALUES(1);");
        var item = Store.Create();
        var marker = Path.Combine(Data, "current_profile.txt");
        File.WriteAllText(marker, "存档B");

        Store.Request(item.Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("x", false));
        Assert.False(File.Exists(marker));
        Store.Request(Assert.Single(Store.List(), x => x.Kind == SnapshotKind.Safety).Name);
        Assert.Equal(SnapshotResult.Restored, Store.Prepare("x", false));
        Assert.Equal("存档B", File.ReadAllText(marker));
    }

    [Fact]
    public void KeepsThreePerKindWithoutPruningOtherBackups()
    {
        for (int i = 0; i < 5; i++) Store.Create();
        Store.Create(SnapshotKind.Upgrade);
        File.WriteAllText(Path.Combine(Backups, "unrelated.dpapi"), "keep");
        Store.Create();
        var items = Store.List();
        Assert.Equal(3, items.Count(item => item.Kind == SnapshotKind.Manual));
        Assert.Single(items, item => item.Kind == SnapshotKind.Upgrade);
        Assert.True(File.Exists(Path.Combine(Backups, "unrelated.dpapi")));
    }

    [Fact]
    public void InterruptedLegacyRestoreRollsBackProfileNameAndDatabaseTogether()
    {
        var id = Guid.NewGuid();
        var database = Path.Combine(Data, "achievements.db");
        var marker = Path.Combine(Data, "current_profile.txt");
        File.WriteAllText(database + $".{id:N}.old", "database-B");
        File.WriteAllText(database, "database-A");
        File.WriteAllText(marker + $".{id:N}.old", "B");
        Directory.CreateDirectory(Backups);
        var plan = new { Id = id, Files = new[] {
            new { Key = "achievements.db", Existed = true, Remove = false },
            new { Key = "current_profile.txt", Existed = true, Remove = true }
        }, Stage = 1 };
        var binding = SHA256.HashData(Encoding.UTF8.GetBytes($"Focalors local restore v1\n{Data}\n{Plugins}\n{Backups}"));
        File.WriteAllBytes(Path.Combine(Backups, "restore.journal"),
            ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(plan), binding, DataProtectionScope.CurrentUser));
        Assert.Equal(SnapshotResult.Recovered, Store.Prepare("x", false));
        Assert.Equal("B", File.ReadAllText(marker));
        Assert.Equal("database-B", File.ReadAllText(database));
        Assert.Empty(Directory.GetFiles(Data, "*.old"));
        Assert.Empty(Directory.GetFiles(Backups));
    }

    [Fact]
    public void InterruptedRestoreIsRolledBackBeforeStartup()
    {
        string id = Guid.NewGuid().ToString("N");
        File.WriteAllText(TimeFile + "." + id + ".old", "{\"old\":1}");
        File.WriteAllText(TimeFile, "{\"new\":1}");
        Directory.CreateDirectory(Backups);
        var plan = new { Id = Guid.Parse(id), Files = new[] { new { Key = "game_play_time.json", Existed = true } }, Stage = 1 };
        var binding = SHA256.HashData(Encoding.UTF8.GetBytes($"Focalors local restore v1\n{Data}\n{Plugins}\n{Backups}"));
        File.WriteAllBytes(Path.Combine(Backups, "restore.journal"),
            ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(plan), binding, DataProtectionScope.CurrentUser));
        Assert.Equal(SnapshotResult.Recovered, Store.Prepare("x", false));
        Assert.Contains("old", File.ReadAllText(TimeFile));
        Assert.Single(Directory.GetFiles(Data));
        Assert.Empty(Directory.GetFiles(Backups));
    }
}
