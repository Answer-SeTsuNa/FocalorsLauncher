using Microsoft.Data.Sqlite;

namespace FufuLauncher.Helpers;

internal sealed partial class LocalSnapshots
{
    // Stage a consistent SQLite backup, including committed WAL records. An unrelated
    // database or an empty catalog must never replace a working achievement profile.
    private static void PrepareAchievementCopy(string from, string to)
    {
        RejectLink(from);
        CopyDatabase(from, to);
        using var db = Connect(to, SqliteOpenMode.ReadOnly);
        using var check = db.CreateCommand();
        check.CommandText = "SELECT EXISTS(SELECT 1 FROM Categories) AND EXISTS(SELECT 1 FROM Achievements)";
        if (check.ExecuteScalar() is not 1L) throw new InvalidDataException();
    }

    private static void CheckDestination(string path)
    {
        RejectLink(path);
        foreach (string suffix in Sidecars)
        {
            RejectLink(path + suffix);
            if (File.Exists(path + suffix)) throw new IOException("Database is still in use.");
        }
    }

    private static void CleanStagedDatabase(string file)
    {
        try { CleanupTemporary(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void PublishProfile(string marker, string archive)
    {
        RejectLink(marker);
        string name = Path.GetFileNameWithoutExtension(archive);
        string temporary = Sibling(marker, Guid.NewGuid(), "new");
        try
        {
            File.WriteAllText(temporary, name);
            File.Move(temporary, marker, true);
        }
        finally { CleanStagedDatabase(temporary); }
    }

    internal static void SaveAchievementArchive(string work, string archive, string? newProfileMarker = null)
    {
        // Do not let a concurrent backup read a new database with an old name.
        lock (Gate) SaveAchievementArchiveCore(work, archive, newProfileMarker);
    }

    private static void SaveAchievementArchiveCore(string work, string archive, string? newProfileMarker)
    {
        RejectLink(Path.GetDirectoryName(archive)!);
        string copy = Sibling(archive, Guid.NewGuid(), "new");
        try
        {
            PrepareAchievementCopy(work, copy);
            CheckDestination(archive);
            File.Move(copy, archive, overwrite: newProfileMarker == null);
            if (newProfileMarker == null) return;
            try { PublishProfile(newProfileMarker, archive); }
            catch
            {
                File.Move(archive, copy);
                throw;
            }
        }
        finally { CleanStagedDatabase(copy); }
    }

    internal static void SwitchAchievementArchive(string work, string archive, string marker,
        Action<string>? initialize, Action load)
    {
        lock (Gate) SwitchAchievementArchiveCore(work, archive, marker, initialize, load);
    }

    private static void SwitchAchievementArchiveCore(string work, string archive, string marker,
        Action<string>? initialize, Action load)
    {
        RejectLink(Path.GetDirectoryName(archive)!);
        Guid id = Guid.NewGuid();
        string copy = Sibling(work, id, "new");
        string previous = Sibling(work, id, "old");
        string fresh = Sibling(archive, id, "new");
        bool created = false;
        try
        {
            if (initialize != null)
            {
                if (File.Exists(archive)) throw new IOException("Archive already exists.");
                initialize(fresh);
            }
            PrepareAchievementCopy(initialize == null ? archive : fresh, copy);
            CheckDestination(work);
            File.Replace(copy, work, previous);
            try
            {
                load();
                if (initialize != null)
                {
                    CheckDestination(archive);
                    CheckDestination(fresh);
                    File.Move(fresh, archive);
                    created = true;
                }
                PublishProfile(marker, archive);
            }
            catch
            {
                // If even rollback fails, keep the prior database alongside the working file.
                CheckDestination(work);
                File.Move(previous, work, overwrite: true);
                if (created) File.Move(archive, fresh);
                throw;
            }
            CleanStagedDatabase(previous);
        }
        finally
        {
            CleanStagedDatabase(copy);
            if (initialize != null) CleanStagedDatabase(fresh);
        }
    }
}
