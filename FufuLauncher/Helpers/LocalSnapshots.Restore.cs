using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace FufuLauncher.Helpers;

internal sealed partial class LocalSnapshots
{
    private static readonly string[] Sidecars = { "-wal", "-shm", "-journal" };
    private sealed record Replacement(string Key, bool Existed, bool Remove = false);
    private enum Stage { Writing, Swapping, Committed }
    private sealed record Plan(Guid Id, Replacement[] Files, Stage Stage);
    private static bool Database(string path) => path.EndsWith(".db", StringComparison.OrdinalIgnoreCase);

    private static string Sibling(string path, Guid id, string suffix)
    {
        string other = $"{path}.{id:N}.{suffix}";
        RejectLink(other);
        return other;
    }

    private static void CleanupTemporary(string path)
    {
        File.Delete(path);
        foreach (var suffix in Sidecars) File.Delete(path + suffix);
    }

    private void Restore(string path)
    {
        var name = Under(_folder, Guid.NewGuid().ToString("N") + ".tmp");
        using var zip = new FileStream(name, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
        ProfileBackup.ReadArchive(path, zip);
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read, true);
        if (archive.Entries.Count == 0) throw new InvalidDataException();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<Replacement>();
        foreach (var entry in archive.Entries)
        {
            if (!names.Add(entry.FullName)) throw new InvalidDataException();
            var target = Target(entry.FullName);
            if (Directory.Exists(target)) throw new InvalidDataException();
            if (entry.FullName == WishDatabase && File.Exists(target) && !IsWishDatabase(target))
                throw new InvalidDataException();
            if (entry.FullName is MainIni or LiteIni && !Directory.Exists(Path.GetDirectoryName(target)))
                throw new DirectoryNotFoundException();
            files.Add(new(entry.FullName, File.Exists(target)));
        }

        // Old and unnamed databases have no identity. Detach the former name in
        // the same transaction. Unrelated backups must leave both files alone.
        if (names.Contains(AchievementProfile) && !names.Contains(AchievementDatabase))
            throw new InvalidDataException();
        if (names.Contains(AchievementDatabase) && !names.Contains(AchievementProfile))
        {
            var marker = Target(AchievementProfile);
            if (Directory.Exists(marker)) throw new InvalidDataException();
            if (File.Exists(marker)) files.Add(new(AchievementProfile, true, Remove: true));
        }

        // No change is made to live files until the complete replacement set is ready.
        var preservedInventories = new HashSet<string>(StringComparer.Ordinal);
        Create(SnapshotKind.Safety, preservedInventories);
        var plan = new Plan(Guid.NewGuid(), files.ToArray(), Stage.Writing);
        WriteBound(Journal, plan);
        try
        {
            foreach (var entry in archive.Entries)
            {
                var target = Target(entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temp = Sibling(target, plan.Id, "new");
                using var input = entry.Open();
                if (entry.FullName == Preferences)
                {
                    ApplyPreferences(target, temp, input);
                }
                else if (InventoryFile.IsMatch(entry.FullName))
                {
                    using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    InventoryCache.RestoreTargets(target, input, output, preservedInventories.Contains(entry.FullName));
                    output.Flush(true);
                }
                else
                {
                    using var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    input.CopyTo(output);
                    if (output.Length != entry.Length) throw new InvalidDataException();
                    output.Flush(true);
                }
                if (Database(target))
                {
                    if (entry.FullName == WishDatabase && !IsWishDatabase(temp))
                        throw new InvalidDataException();
                    using var db = Connect(temp, SqliteOpenMode.ReadOnly);
                    CheckDatabase(db);
                }
                else if (target.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = File.OpenText(temp);
                    using var json = JsonDocument.Parse(reader.ReadToEnd());
                    if (json.RootElement.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                        throw new InvalidDataException();
                }
            }
            foreach (var item in plan.Files)
            {
                var target = Target(item.Key);
                if (item.Existed != File.Exists(target)) throw new IOException();
                if (item.Existed) CheckExclusive(target);
                if (Database(target))
                    foreach (var suffix in Sidecars)
                    {
                        RejectLink(target + suffix);
                        if (File.Exists(target + suffix)) CheckExclusive(target + suffix);
                    }
            }
            WriteBound(Journal, plan with { Stage = Stage.Swapping });
            foreach (var item in plan.Files)
            {
                var target = Target(item.Key);
                var temp = Sibling(target, plan.Id, "new");
                if (item.Remove)
                {
                    File.Move(target, Sibling(target, plan.Id, "old"));
                    continue;
                }
                if (Database(target))
                    foreach (var suffix in Sidecars)
                    {
                        var sidecar = target + suffix;
                        RejectLink(sidecar);
                        if (File.Exists(sidecar)) File.Move(sidecar, Sibling(sidecar, plan.Id, "old"));
                    }
                if (item.Existed) File.Replace(temp, target, Sibling(target, plan.Id, "old"));
                else File.Move(temp, target);
            }
            WriteBound(Journal, plan with { Stage = Stage.Committed });
        }
        finally { Recover(); }
    }

    private static void CheckExclusive(string path)
    {
        using var handle = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    // Rebuild targets from known keys. Even a failed launch leaves enough
    // information to roll back an interrupted set of file replacements.
    private void Recover()
    {
        var plan = ReadBound<Plan>(Journal);
        if (plan.Id == Guid.Empty || !Enum.IsDefined(plan.Stage)) throw new InvalidDataException();
        foreach (var item in plan.Files.AsEnumerable().Reverse())
        {
            var target = Target(item.Key);
            var temp = Sibling(target, plan.Id, "new");
            var old = Sibling(target, plan.Id, "old");
            if (plan.Stage == Stage.Swapping)
            {
                if (item.Existed && File.Exists(old)) File.Move(old, target, true);
                if (!item.Existed && !File.Exists(temp) && File.Exists(target)) File.Move(target, temp);
            }
            if (Database(target))
                foreach (var suffix in Sidecars)
                {
                    var previous = Sibling(target + suffix, plan.Id, "old");
                    RejectLink(target + suffix);
                    if (plan.Stage == Stage.Swapping && File.Exists(previous)) File.Move(previous, target + suffix, true);
                    else if (plan.Stage == Stage.Committed) File.Delete(previous);
                }
            if (plan.Stage == Stage.Committed) File.Delete(old);
        }
        // Mark rollback complete before cleaning new files, so retrying cleanup is idempotent.
        if (plan.Stage == Stage.Swapping) WriteBound(Journal, plan with { Stage = Stage.Writing });
        foreach (var item in plan.Files) CleanupTemporary(Sibling(Target(item.Key), plan.Id, "new"));
        File.Delete(Journal);
    }
}
