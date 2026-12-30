using System.Security.Cryptography;
using System.Text.Json;
using FufuLauncher.Helpers;

namespace FufuLauncher;

internal static class LocalProfile
{
    internal static bool Preview => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_RECT"));
    internal static string Home => Preview && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME"))
        ? Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME")!
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Root => Path.Combine(Home, Preview ? "FufuLauncher.Local.Preview" : "FufuLauncher.Local");
    internal static string Backups => Path.Combine(Home, "FufuLauncher.Backups");
    internal static string Original => Path.Combine(Home, "FufuLauncher");
    static string CurrentData()
    {
        return MigrationSource.Resolve(Original);
    }

    // The custom data location may also be a download directory. Never walk it recursively.
    private static readonly HashSet<string> RootFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "accounts.json", "game_accounts.json", "game_play_time.json", "gacha_data.json",
        "gacha_config.json", "FufuConfig.cfg", "inventory_cache.json", "mihoyo_device.json",
        "browser_config.json", "user.config.json", "config.json", "config.lab.json",
        "player_roles.json", "current_profile.txt", "miyoushe_library.json", "achievements.json"
    };

    private static readonly HashSet<string> Databases = new(StringComparer.OrdinalIgnoreCase)
        { "LocalSettings.db", "metadata.db", "achievements.db", "cycle_challenge.db" };

    private static readonly HashSet<string> Folders = new(StringComparer.OrdinalIgnoreCase)
    {
        "PluginPresets", "PluginConfigBaseline", "cookies", "secrets", "archives",
        "Backgrounds", "RandomBackgroundPinned", "PersistentBackups"
    };

    internal static bool IsProfileFile(string folder, string file)
    {
        var name = file.ToLowerInvariant();
        if (name.EndsWith(".bak", StringComparison.Ordinal)) name = name[..^4];
        var db = name.EndsWith("-wal") || name.EndsWith("-shm") || name.EndsWith("-journal")
            ? name[..name.LastIndexOf('-')] : name;
        return folder.ToLowerInvariant() switch
        {
            "" => RootFiles.Contains(name) || Databases.Contains(db) ||
                (name.EndsWith(".json") && (name.StartsWith("inventory_") ||
                    name.StartsWith("config_") || name.StartsWith("display_"))),
            "archives" => db.EndsWith(".db"),
            "cookies" or "pluginpresets" => name.EndsWith(".json"),
            "pluginconfigbaseline" => name.EndsWith(".config.bin"),
            "secrets" => name == "cookie.key",
            "randombackgroundpinned" => name == "pinned.img",
            "backgrounds" => Path.GetExtension(name) is ".jpg" or ".jpeg" or ".png" or ".webp",
            "persistentbackups" => name is ".snapshot-v1" or "base_revision" or "res_revision"
                or "silence_revision" or "data_revision" or "data_versions_remote" or "data_versions_persist"
                or "res_versions_remote" or "res_versions_persist" or "silence_data_versions_remote"
                or "silence_data_versions_persist" || name.StartsWith("cache_versions_"),
            _ => false
        };
    }

    static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("数据中含有链接，已停止迁移以保护原始数据。");
    }

    internal static bool IsProfileFolder(string folder, string child, int depth) => folder.ToLowerInvariant() switch
    {
        "" => Folders.Contains(child),
        "cookies" => true, // AccountManager also searches legacy nested cookies.
        "pluginpresets" => depth == 1,
        "backgrounds" => depth == 1 && child.ToLowerInvariant() is "home" or "cg",
        "persistentbackups" => depth == 1 && child.Length == 15 &&
            (child.StartsWith("cn_", StringComparison.OrdinalIgnoreCase) || child.StartsWith("os_", StringComparison.OrdinalIgnoreCase))
            && child[3..].All(Uri.IsHexDigit),
        _ => false
    };

    internal static void CopyTree(string from, string to, string folder = "", int depth = 0)
    {
        RejectLink(from);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            var name = Path.GetFileName(file);
            if (!IsProfileFile(folder, name)) continue;
            RejectLink(file);
            Directory.CreateDirectory(to);
            var dest = Path.Combine(to, name);
            using var source = File.OpenRead(file);
            using (var output = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(output);
            source.Position = 0;
            using (var copy = File.OpenRead(dest))
                if (!SHA256.HashData(source).SequenceEqual(SHA256.HashData(copy)))
                    throw new InvalidDataException("复制校验失败。");
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
        }
        foreach (var sub in Directory.EnumerateDirectories(from))
        {
            var name = Path.GetFileName(sub);
            if (!IsProfileFolder(folder, name, depth)) continue;
            CopyTree(sub, Path.Combine(to, name), folder.Length == 0 ? name : folder, depth + 1);
        }
    }

    // Hold the actual database open against writes during the snapshot. Other installations
    // and a second click on this launcher can legitimately have the same process name.
    static FileStream GuardDatabase(string data)
    {
        RejectLink(data);
        var db = Path.Combine(data, "LocalSettings.db");
        RejectLink(db);
        try { return File.OpenRead(db); }
        catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
        {
            throw new MigrationBusyException();
        }
    }

    internal static void CreateFreshProfile()
    {
        // An empty independent root prevents retrying the broken legacy path on restart.
        // Normal onboarding creates data/settings; legacy files are never changed here.
        Directory.CreateDirectory(Root);
    }

    internal static void Prepare(bool backupOnly, string? selectedDirectory = null)
    {
        if (Preview && !backupOnly && Environment.GetEnvironmentVariable("FUFU_PREVIEW_IMPORT") != "1") return;
        if (!backupOnly && Directory.Exists(Root)) return;
        var data = selectedDirectory == null ? CurrentData() : MigrationSource.Resolve(Original, selectedDirectory);
        if (!Directory.Exists(data))
        {
            if (backupOnly || selectedDirectory != null) throw new DirectoryNotFoundException();
            return;
        }
        if (!File.Exists(Path.Combine(data,"LocalSettings.db")))
            throw new FileNotFoundException();
        var stage = Path.Combine(Home,"FufuLauncher.Migration." + Guid.NewGuid().ToString("N"));
        if (Path.GetFullPath(stage).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(data)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("数据目录指向父级目录，不能安全迁移。");
        var staged = Path.Combine(stage,"Data");
        Exception? failure = null;
        try
        {
            using (GuardDatabase(data)) CopyTree(data, staged);
            if (!File.Exists(Path.Combine(staged, "LocalSettings.db"))) throw new FileNotFoundException();
            ProfileBackup.Create(staged, Backups);
            if (backupOnly) return;
            var settings = Directory.CreateDirectory(Path.Combine(stage,"Settings"));
            File.WriteAllText(Path.Combine(settings.FullName,"paths.json"), JsonSerializer.Serialize(new {
                DataDir=Path.Combine(Root,"Data"), CacheDir=Path.Combine(Root,"Cache")
            }));
            File.WriteAllText(Path.Combine(stage,"migration.txt"), DateTimeOffset.Now.ToString("O"));
            Directory.Move(stage,Root);
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stage)) Directory.Delete(stage,true);
            }
            catch (Exception cleanup) when (failure != null && cleanup is IOException or UnauthorizedAccessException)
            {
                // Preserve the original issue so the user gets the correct recovery action.
                failure.Data["CleanupPending"] = true;
            }
        }
    }
}
