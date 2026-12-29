using FufuLauncher.Helpers;
using Microsoft.Data.Sqlite;

namespace FufuLauncher.Data.Repositories;

// The startup path only needs this key/value table. Keep EF's schema and
// migration marker compatible with existing profiles and bulk import/export.
internal sealed class LocalSettingsTable(string path)
{
    private readonly object _gate = new();
    private volatile bool _ready;

    internal void EnsureReady()
    {
        if (_ready && File.Exists(path)) return;
        lock (_gate)
        {
            if (_ready && File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var db = Open();
            using var transaction = db.BeginTransaction();
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS "Settings" ("Key" TEXT NOT NULL PRIMARY KEY, "Value" TEXT);
                CREATE TABLE IF NOT EXISTS __EFMigrationsHistory (MigrationId TEXT PRIMARY KEY, ProductVersion TEXT);
                INSERT OR IGNORE INTO __EFMigrationsHistory VALUES ('20240716000000_InitialCreate', '8.0.28');
                """;
            command.ExecuteNonQuery();
            transaction.Commit();
            _ready = true;
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(SqlitePaths.BuildConnectionString(path));
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    internal Dictionary<string, string> ReadAll()
    {
        EnsureReady();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Key, Value FROM Settings";
        using var rows = command.ExecuteReader();
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        while (rows.Read()) result.Add(rows.GetString(0), rows.IsDBNull(1) ? "" : rows.GetString(1));
        return result;
    }

    internal string? Read(string key)
    {
        EnsureReady();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT COALESCE(Value, '') FROM Settings WHERE Key=$key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    internal void Write(string key, string? value)
    {
        EnsureReady();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO Settings(Key,Value) VALUES($key,$value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value WHERE Value IS NOT excluded.Value
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", (object?)value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    internal void Remove(string key)
    {
        EnsureReady();
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM Settings WHERE Key=$key";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
    }
}
