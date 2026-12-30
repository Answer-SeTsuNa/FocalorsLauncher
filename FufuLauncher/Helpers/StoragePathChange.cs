using System.Security.Cryptography;

namespace FufuLauncher.Helpers;

// A path change is applied at the next normal startup, before SQLite and WebView2 open.
// Never remove source files or merge one user's profile into another.
internal static class StoragePathChange
{
    private static readonly HashSet<string> CacheFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "ServerCache", "VerifyCache", "WebView2Data", "AccountPendants", "Yae", "RandomBackground",
        "BingBackground", "CutsceneCatalog", "BackgroundCache", "CutscenePreview"
    };

    private static bool Same(string a, string b) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)).Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    private static bool Overlaps(string a, string b)
    {
        string first = Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)) + Path.DirectorySeparatorChar;
        string second = Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)) + Path.DirectorySeparatorChar;
        return first.StartsWith(second, StringComparison.OrdinalIgnoreCase) ||
               second.StartsWith(first, StringComparison.OrdinalIgnoreCase);
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("Linked storage path.");
    }

    private static bool Known(string name, bool directory, bool data) =>
        data ? directory ? LocalProfile.IsProfileFolder("", name, 0) : LocalProfile.IsProfileFile("", name)
             : directory ? CacheFolders.Contains(name) : name.Equals("PluginContentTranslations.json",
                 StringComparison.OrdinalIgnoreCase);

    internal static void Validate(string data, string cache, string nextData, string nextCache)
    {
        if (Overlaps(nextData, nextCache) || Overlaps(data, nextCache) || Overlaps(cache, nextData))
            throw new InvalidDataException("Overlapping storage paths.");
        ValidateChange(data, nextData, true);
        ValidateChange(cache, nextCache, false);
    }

    private static void ValidateChange(string source, string target, bool data)
    {
        if (Same(source, target)) return;
        if (!Path.IsPathFullyQualified(target) || Same(target, Path.GetPathRoot(target)!) || Overlaps(source, target))
            throw new InvalidDataException("Invalid storage destination.");
        RejectLink(source);
        Directory.CreateDirectory(target);
        RejectLink(target);
        foreach (var entry in Directory.EnumerateFileSystemEntries(target))
        {
            if (Known(Path.GetFileName(entry), Directory.Exists(entry), data))
                throw new IOException("Existing launcher files in storage destination.");
        }

        ProbeWriteAccess(target);
    }

    internal static void ProbeWriteAccess(string target)
    {
        // Test access without truncating an existing file or creating a missing folder.
        using var probe = new FileStream(Path.Combine(target, $".fufu-write-{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
    }

    internal static void Apply(string data, string cache, string nextData, string nextCache, Action publish)
    {
        Validate(data, cache, nextData, nextCache);
        var staged = new List<(string Stage, string Target)>();
        var installed = new Stack<(string From, string To, bool Directory)>();
        try
        {
            void Prepare(string source, string target, bool profile)
            {
                if (Same(source, target)) return;
                string temp = Directory.CreateDirectory(Path.Combine(target, $".fufu-stage-{Guid.NewGuid():N}")).FullName;
                staged.Add((temp, target));
                if (profile) LocalProfile.CopyTree(source, temp);
                else CopyCache(source, temp, top: true);
            }

            Prepare(data, nextData, true);
            Prepare(cache, nextCache, false);
            foreach (var (stage, target) in staged)
            {
                RejectLink(target);
                foreach (string entry in Directory.GetFileSystemEntries(stage))
                {
                    string destination = Path.Combine(target, Path.GetFileName(entry));
                    bool directory = Directory.Exists(entry);
                    if (directory) Directory.Move(entry, destination);
                    else File.Move(entry, destination);
                    installed.Push((entry, destination, directory));
                }
            }
            publish();
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            while (installed.TryPop(out var item))
            {
                try
                {
                    if (item.Directory) Directory.Move(item.To, item.From);
                    else File.Move(item.To, item.From);
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 1) throw new AggregateException(errors);
            throw;
        }
        finally
        {
            foreach (var (stage, target) in staged)
            {
                try
                {
                    if (!Same(Path.GetDirectoryName(stage)!, target) ||
                        !Path.GetFileName(stage).StartsWith(".fufu-stage-", StringComparison.Ordinal)) continue;
                    RejectLink(target);
                    RejectLink(stage);
                    Directory.Delete(stage, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
            }
        }
    }

    private static void CopyCache(string from, string to, bool top)
    {
        foreach (string entry in Directory.EnumerateFileSystemEntries(from))
        {
            string name = Path.GetFileName(entry);
            bool directory = Directory.Exists(entry);
            if (top && !Known(name, directory, false)) continue;
            RejectLink(entry);
            string next = Path.Combine(to, name);
            if (directory)
            {
                Directory.CreateDirectory(next);
                CopyCache(entry, next, top: false);
            }
            else
            {
                using var source = File.OpenRead(entry);
                using (var output = new FileStream(next, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(output);
                source.Position = 0;
                using (var copy = File.OpenRead(next))
                    if (!SHA256.HashData(source).SequenceEqual(SHA256.HashData(copy)))
                        throw new InvalidDataException("Cache copy failed verification.");
                File.SetLastWriteTimeUtc(next, File.GetLastWriteTimeUtc(entry));
            }
        }
    }
}
