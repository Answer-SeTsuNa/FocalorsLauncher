using FufuLauncher.Data.Repositories;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalSettingsTableTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("launcher-kv-");
    private string Db => Path.Combine(_root.FullName, "配置库.db");
    public void Dispose()
    {
        using var db = new SqliteConnection(Helpers.SqlitePaths.BuildConnectionString(Db));
        SqliteConnection.ClearPool(db);
        _root.Delete(true);
    }

    [Fact]
    public void PreservesExistingValuesAndMigrationRows()
    {
        using var db = new SqliteConnection(Helpers.SqlitePaths.BuildConnectionString(Db));
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE Settings (Key TEXT NOT NULL PRIMARY KEY, Value TEXT);
            INSERT INTO Settings VALUES ('Empty',NULL),('Current','["existing"]');
            CREATE TABLE __EFMigrationsHistory(MigrationId TEXT PRIMARY KEY, ProductVersion TEXT);
            INSERT INTO __EFMigrationsHistory VALUES ('20240716000000_InitialCreate','8.0.4');
            """;
        cmd.ExecuteNonQuery();
        var store = new LocalSettingsTable(Db);
        Assert.Equal("", store.Read("Empty"));
        Assert.Null(store.Read("empty"));
        Assert.Equal("[\"existing\"]", store.ReadAll()["Current"]);
        store.Write("Current", "example");
        store.Write("quoted'key", "new");
        store.Remove("Empty");
        Assert.Null(store.Read("Empty"));
        Assert.Equal("new", store.Read("quoted'key"));
        cmd.CommandText = "SELECT ProductVersion FROM __EFMigrationsHistory";
        Assert.Equal("8.0.4", cmd.ExecuteScalar());
    }

    [Fact]
    public void ConcurrentFirstUsePreservesAllDistinctKeys()
    {
        var table = new LocalSettingsTable(Db);
        Parallel.For(0, 12, i => table.Write("Name" + i, i.ToString()));
        Assert.Equal(12, table.ReadAll().Count);
        Assert.Equal("7", table.Read("Name7"));
    }

    [Fact]
    public void WritingTheSameValueDoesNotInvalidateAReader()
    {
        var table = new LocalSettingsTable(Db);
        table.Write("Name", "value");
        using var db = new SqliteConnection(Helpers.SqlitePaths.BuildConnectionString(Db));
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA data_version";
        var initial = cmd.ExecuteScalar();
        table.Write("Name", "value");
        Assert.Equal(initial, cmd.ExecuteScalar());
        table.Write("Name", "changed");
        Assert.NotEqual(initial, cmd.ExecuteScalar());
    }
}
