using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace FufuLauncher.Helpers;

internal sealed partial class LocalSnapshots
{
    // The database also contains account-specific state. Select only settings
    // controlled by these local preferences and never copy the whole database into a snapshot.
    private static readonly string[] PreferenceKeys =
    {
        "AppLanguage", "AppThemeColor", "WindowBackdrop", "MinimizeToTray", "IsSaveWindowSizeEnabled",
        "IsHamburgerButtonEnabled", "IsMinWindowSizeLimitEnabled", "IsStartupSoundEnabled",
        "IsHideCheckinCardEnabled", "IsHideDailyNoteCardEnabled", "IsHideGameNewsCardEnabled",
        "IsShowPresetCardEnabled", "IsShowWidgetCardEnabled", "ShowWidgetVideo", "UserPreferVideoBackground",
        "IsAutoCheckinEnabled", "IsBatchCheckinEnabled", "IsCaptchaNoticeEnabled", "IsCaptchaPopupDisabled",
        "GameCheckinTextColor", "GameCheckinTextOpacity", "GameNewsCardTextColor", "GameNewsCardTextOpacity",
        "GlobalBackgroundImageOpacity", "GlobalBackgroundOverlayOpacity", "ContentFrameBackgroundOpacity",
        "IsAcrylicOverlayEnabled", "IsPageOverlaySemiTransparentEnabled", "PageOverlayTargetOpacity",
        "IsRandomBackgroundEnabled", "IsBackgroundSlideshowEnabled", "BackgroundSlideshowInterval",
        "LaunchButtonTextOpacity", "LaunchButtonOverlayColor", "LaunchButtonTextColor",
        "NotificationPosition", "AnnouncementRegion", "AnnouncementViewMode", "IsScreenshotEnabled"
    };

    // These are constants from source, never strings supplied by the snapshot.
    private static readonly string Selected = string.Join(",", PreferenceKeys.Select(k => $"'{k}'"));

    private static SqliteConnection Connect(string path, SqliteOpenMode mode)
    {
        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Cache = SqliteCacheMode.Private, Pooling = false, DefaultTimeout = 3
        };
        var connection = new SqliteConnection(settings.ToString());
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA trusted_schema=OFF;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static void SavePreferences(string path, Stream output)
    {
        using var db = Connect(path, SqliteOpenMode.ReadOnly);
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT Key,Value FROM Settings WHERE Key IN ({Selected})";
        var values = new Dictionary<string, string?>();
        using var reader = command.ExecuteReader();
        while (reader.Read()) values.Add(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1));
        JsonSerializer.Serialize(output, values);
    }

    private static void ApplyPreferences(string path, string temporary, Stream input)
    {
        var values = JsonSerializer.Deserialize<Dictionary<string, string?>>(input) ?? throw new InvalidDataException();
        if (values.Keys.Any(key => !PreferenceKeys.Contains(key))) throw new InvalidDataException();
        CopyDatabase(path, temporary);
        using var db = Connect(temporary, SqliteOpenMode.ReadWrite);
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"DELETE FROM Settings WHERE Key IN ({Selected})";
        command.ExecuteNonQuery();
        command.CommandText = "INSERT INTO Settings(Key,Value) VALUES ($key,$value)";
        var key = command.Parameters.Add("$key", SqliteType.Text);
        var value = command.Parameters.Add("$value", SqliteType.Text);
        foreach (var pair in values)
        {
            key.Value = pair.Key;
            value.Value = (object?)pair.Value ?? DBNull.Value;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    private static void CheckDatabase(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA quick_check(1)";
        if (command.ExecuteScalar() as string != "ok") throw new InvalidDataException();
    }

    // Current wish history lives in metadata.db. Only accept the launcher schema,
    // never an arbitrary database with this generic filename.
    private static bool IsWishDatabase(string file)
    {
        try { return HasWishSchema(file); }
        catch (SqliteException e) when (e.SqliteErrorCode == 26) { return false; }
    }

    private static bool HasWishSchema(string file)
    {
        foreach (var suffix in Sidecars) RejectLink(file + suffix);
        using var db = Connect(file, SqliteOpenMode.ReadOnly);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT EXISTS (SELECT 1 FROM sqlite_master WHERE type='table' AND name='GachaLogs')
              AND EXISTS (SELECT 1 FROM sqlite_master WHERE type='table' AND name='Metadata')
              AND NOT EXISTS (
                SELECT 1 FROM sqlite_master WHERE type IN ('table','trigger','view')
                  AND name NOT IN ('Metadata','GachaLogs','GachaPoolMetadata','__EFMigrationsHistory','sqlite_sequence','sqlite_stat1','sqlite_stat4'))
              AND (SELECT count(*) FROM pragma_table_info('GachaLogs')
                   WHERE name IN ('Id','Uid','GachaType','ItemId','Count','Time','Name','Lang','ItemType','RankType'))=10
              AND (SELECT count(*) FROM pragma_table_info('GachaLogs'))=10
              AND NOT EXISTS (SELECT 1 FROM pragma_table_info('Metadata')
                              WHERE name NOT IN ('Name','ImgSrc','ElementSrc','Type','Rank','ItemId'))
              AND NOT EXISTS (SELECT 1 FROM pragma_table_info('GachaPoolMetadata')
                              WHERE name NOT IN ('Version','PoolType','PoolName','BannerImageUrl','StartTime','EndTime','UpItems','UpItemNames'))
              AND NOT EXISTS (SELECT 1 FROM pragma_table_info('__EFMigrationsHistory')
                              WHERE name NOT IN ('MigrationId','ProductVersion'))
            """;
        return cmd.ExecuteScalar() is 1L;
    }

    private static void CopyDatabase(string path, string temporary)
    {
        foreach (var suffix in Sidecars) RejectLink(path + suffix);
        using var db = Connect(path, SqliteOpenMode.ReadOnly);
        using var destination = Connect(temporary, SqliteOpenMode.ReadWriteCreate);
        // Includes committed records in WAL even while the launcher keeps a connection open.
        db.BackupDatabase(destination);
        using var command = destination.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=DELETE";
        if (command.ExecuteScalar() as string != "delete") throw new InvalidDataException();
        CheckDatabase(destination);
    }

    private void SaveDatabase(string source, Stream output)
    {
        var temporary = Under(_folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            CopyDatabase(source, temporary);
            if (Path.GetFileName(source) == WishDatabase && !IsWishDatabase(temporary))
                throw new InvalidDataException();
            using var input = File.OpenRead(temporary);
            input.CopyTo(output);
        }
        finally { CleanupTemporary(temporary); }
    }
}
