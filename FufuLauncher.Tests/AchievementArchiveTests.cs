using FufuLauncher.Helpers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class AchievementArchiveTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("Focalors-Archive-");
    private string Work => Path.Combine(_dir.FullName, "achievements.db");
    private string Marker => Path.Combine(_dir.FullName, "current_profile.txt");
    private string Other => Path.Combine(_dir.FullName, "archives", "另一个存档.db");

    public AchievementArchiveTests()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Other)!);
        Create(Work, 1);
        File.WriteAllText(Marker, "当前存档");
    }

    private static SqliteConnection Open(string path)
    {
        var db = new SqliteConnection(SqlitePaths.BuildConnectionString(path) + ";Pooling=False");
        db.Open();
        return db;
    }

    private static void Create(string path, int value)
    {
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE Categories(Id INTEGER); CREATE TABLE Achievements(Id INTEGER);" +
            "INSERT INTO Categories VALUES (1); INSERT INTO Achievements VALUES ($v);";
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    private static int Read(string path)
    {
        using var db = Open(path);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id FROM Achievements";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private void OriginalIntact()
    {
        Assert.Equal(1, Read(Work));
        Assert.Equal("当前存档", File.ReadAllText(Marker));
        Assert.Empty(_dir.EnumerateFiles("*.new", SearchOption.AllDirectories));
        Assert.Empty(_dir.EnumerateFiles("*.old", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwitchPublishesOnlyAfterLoad(bool create)
    {
        if (!create) Create(Other, 2);
        LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker, create ? p => Create(p, 2) : null,
            () =>
            {
                Assert.Equal(2, Read(Work));
                Assert.Equal("当前存档", File.ReadAllText(Marker));
            });
        Assert.Equal("另一个存档", File.ReadAllText(Marker));
        Assert.Equal(2, Read(Other));
        Assert.Equal(2, Read(Work));
    }

    [Fact]
    public void RestoreThenAutoSaveKeepsOtherArchiveIntact()
    {
        Create(Other, 2);
        var store = new LocalSnapshots(_dir.FullName, Path.Combine(_dir.FullName, "Plugins"),
            Path.Combine(_dir.FullName, "Backups"));
        var snapshot = store.Create();
        LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker, null, () => Assert.Equal(2, Read(Work)));
        store.Request(snapshot.Name);
        Assert.Equal(SnapshotResult.Restored, store.Prepare("1", false));
        OriginalIntact();
        var current = Path.Combine(_dir.FullName, "archives", File.ReadAllText(Marker) + ".db");
        LocalSnapshots.SaveAchievementArchive(Work, current);
        Assert.Equal(1, Read(current));
        Assert.Equal(2, Read(Other));
    }

    [Fact]
    public void BadArchiveCannotReplaceTheWorkingFile()
    {
        File.WriteAllText(Other, "broken");
        Assert.ThrowsAny<Exception>(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
            null, () => { }));
        Assert.Equal("broken", File.ReadAllText(Other));
        OriginalIntact();
    }

    [Fact]
    public void NewArchiveFailureKeepsTheWorkingFile()
    {
        Assert.Throws<IOException>(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
            p => { Create(p, 2); throw new IOException(); }, () => { }));
        Assert.False(File.Exists(Other));
        OriginalIntact();
    }

    [Fact]
    public void MissingCatalogRejectedBeforeLoading()
    {
        using (Open(Other)) { }
        bool loaded = false;
        Assert.ThrowsAny<Exception>(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
            null, () => loaded = true));
        Assert.False(loaded);
        OriginalIntact();
    }

    [Fact]
    public void LateFailureRestoresPreviousDatabase()
    {
        Create(Other, 2);
        var bytes = File.ReadAllBytes(Work);
        Assert.Throws<InvalidDataException>(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
            null, () => throw new InvalidDataException()));
        Assert.Equal(bytes, File.ReadAllBytes(Work));
        Assert.Equal(2, Read(Other));
        OriginalIntact();
    }

    [Fact]
    public void LockedMarkerRollsBackBothNewAndCurrentFiles()
    {
        var bytes = File.ReadAllBytes(Work);
        using (File.Open(Marker, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var error = Record.Exception(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
                p => Create(p, 3), () => { }));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.Equal(bytes, File.ReadAllBytes(Work));
        Assert.False(File.Exists(Other));
        OriginalIntact();
    }

    [Fact]
    public void DuplicateNameDoesNotOverwriteOtherArchive()
    {
        Create(Other, 2);
        Assert.ThrowsAny<IOException>(() => LocalSnapshots.SaveAchievementArchive(Work, Other, Marker));
        Assert.ThrowsAny<IOException>(() => LocalSnapshots.SwitchAchievementArchive(Work, Other, Marker,
            p => Create(p, 3), () => { }));
        Assert.Equal(2, Read(Other));
        OriginalIntact();
    }

    [Fact]
    public void SavesCommittedWalContentWhileSourceIsOpen()
    {
        using var db = Open(Work);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; UPDATE Achievements SET Id=4;";
        cmd.ExecuteNonQuery();
        Assert.True(File.Exists(Work + "-wal"));
        LocalSnapshots.SaveAchievementArchive(Work, Other, Marker);
        Assert.Equal(4, Read(Other));
        Assert.Equal("另一个存档", File.ReadAllText(Marker));
    }

    public void Dispose()
    {
        if (_dir.Name.StartsWith("Focalors-Archive-", StringComparison.Ordinal) &&
            _dir.Parent?.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),
                StringComparison.OrdinalIgnoreCase) == true && !_dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
            _dir.Delete(recursive: true);
    }
}
