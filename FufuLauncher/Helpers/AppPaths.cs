/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Text.Json;

namespace FufuLauncher.Helpers;

public static class AppPaths
{
    public static string RootDir
    {
        get;
    } = LocalProfile.Root;

    public static string SettingsDir => Path.Combine(RootDir, "Settings");

    private static string _dataDir;
    private static string _cacheDir;

    public static string DataDir => _dataDir;
    public static string CacheDir => _cacheDir;

    private static string PathsConfigFile => Path.Combine(SettingsDir, "paths.json");

    public static string LocalSettingsDb => Path.Combine(DataDir, "LocalSettings.db");
    internal static LocalSnapshots Snapshots => new(DataDir, Path.Combine(AppContext.BaseDirectory, "Plugins"),
        Path.Combine(RootDir, "LocalBackups"));

    public static string GameAccountsFile => Path.Combine(DataDir, "game_accounts.json");
    public static string GachaDataFile => Path.Combine(DataDir, "gacha_data.json");
    public static string MetadataDb => Path.Combine(DataDir, "metadata.db");

    public static string GamePlayTimeFile => Path.Combine(DataDir, "game_play_time.json");

    public static string LegacyFufuConfigFile => Path.Combine(DataDir, "FufuConfig.cfg");


    public static string InventoryCacheFile => Path.Combine(DataDir, "inventory_cache.json");
    public static string MiHoYoDeviceFile => Path.Combine(DataDir, "mihoyo_device.json");
    public static string ServerCacheDir => Path.Combine(CacheDir, "ServerCache");
    public static string VerifyCacheDir => Path.Combine(CacheDir, "VerifyCache");
    public static string PluginPresetsDir => Path.Combine(DataDir, "PluginPresets");
    public static string PluginConfigBaselineDir => Path.Combine(DataDir, "PluginConfigBaseline");

    public static string MainPluginConfigBaselineFile =>
        Path.Combine(PluginConfigBaselineDir, "FuFuPlugin.config.bin");

    static AppPaths()
    {
        _dataDir = Path.Combine(RootDir, "Data");
        _cacheDir = Path.Combine(RootDir, "Cache");
    }

    public static bool IsFirstRun
    {
        get;
        private set;
    }

    public static string? MissingDataDir
    {
        get;
        private set;
    }

    public static string? MissingCacheDir
    {
        get;
        private set;
    }

    internal static bool StorageConfigUnavailable { get; private set; }
    public static bool HasMissingPaths => StorageConfigUnavailable || MissingDataDir != null || MissingCacheDir != null;

    private static string? _nextData;
    private static string? _nextCache;
    public static string SelectedDataDir => _nextData ?? DataDir;
    public static string SelectedCacheDir => _nextCache ?? CacheDir;
    public static bool StorageChangeFailed { get; private set; }

    public static void EnsureDirectories()
    {
        Directory.CreateDirectory(SettingsDir);
        MissingDataDir = MissingCacheDir = _nextData = _nextCache = null;
        StorageChangeFailed = false;
        StorageConfigUnavailable = !LoadCustomPaths();
        if (StorageConfigUnavailable) return;
        _dataDir = ResolveStorage(_dataDir, "Data", out var missingData);
        MissingDataDir = missingData;
        // The default directory may still hold accounts from before a migration.
        // Leave both locations untouched and let startup offer a retry.
        if (missingData != null) return;
        _cacheDir = ResolveStorage(_cacheDir, "Cache", out var missingCache);
        MissingCacheDir = missingCache;

        IsFirstRun = !File.Exists(PathsConfigFile) && !File.Exists(LocalSettingsDb);

        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(CacheDir);

        if (IsFirstRun)
        {
            try
            {
                WritePathsConfig(_dataDir, _cacheDir);
            }
            catch (Exception ex)
            {
                DebugLog.Info("AppPaths", $"[AppPaths] Failed to create paths.json: {ex.Message}");
            }
        }
    }

    internal static SnapshotResult PrepareForStartup()
    {
        LocalDiagnostics.Mark(Probe.数据目录);
        EnsureDirectories();
        if (StorageConfigUnavailable || MissingDataDir != null) return SnapshotResult.MissingDisk;

        // Restore requests and interrupted transactions are bound to the old
        // directory. Finish them before copying files or starting any services.
        LocalDiagnostics.Mark(Probe.数据备份恢复);
        var result = Snapshots.Prepare(LocalDiagnostics.Version, missingDisk: false);
        if (result is SnapshotResult.RestoreFailed or SnapshotResult.Recovered)
        {
            StorageChangeFailed = _nextData != null && !HasMissingPaths;
            return result;
        }
        ApplyPendingStorage();
        if (!IsFirstRun && !LocalProfile.Preview && !HasMissingPaths) MigrateOldFiles();
        return result;
    }

    public static void FinalizeFirstRun()
    {
        IsFirstRun = false;
    }

    public static void SaveCustomPaths(string newDataDir, string newCacheDir)
    {
        if (HasMissingPaths || ValidateCustomPaths(newDataDir, newCacheDir) != null)
            throw new InvalidDataException("StoragePath_Error_CannotChange".GetLocalized());

        string data = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newDataDir));
        string cache = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newCacheDir));
        bool unchanged = data.Equals(Path.TrimEndingDirectorySeparator(DataDir), StringComparison.OrdinalIgnoreCase)
                         && cache.Equals(Path.TrimEndingDirectorySeparator(CacheDir), StringComparison.OrdinalIgnoreCase);
        if (!unchanged) StoragePathChange.Validate(DataDir, CacheDir, data, cache);
        WritePathsConfig(DataDir, CacheDir, unchanged ? null : data, unchanged ? null : cache);
        _nextData = unchanged ? null : data;
        _nextCache = unchanged ? null : cache;
    }

    private static void ApplyPendingStorage()
    {
        if (_nextData is not { } data || _nextCache is not { } cache || HasMissingPaths) return;
        try
        {
            if (ValidateCustomPaths(data, cache) != null)
                throw new InvalidDataException("StoragePath_Error_CannotChange".GetLocalized());

            StoragePathChange.Apply(DataDir, CacheDir, data, cache, () => WritePathsConfig(data, cache));
            _dataDir = data;
            _cacheDir = cache;
        }
        catch (Exception ex)
        {
            StorageChangeFailed = true;
            DebugLog.Info("AppPaths", $"Pending location not applied: {ex.GetType().Name}");
            // Drop just the rejected request. The previously published paths are still usable.
            try { WritePathsConfig(DataDir, CacheDir); }
            catch (Exception writeError)
            {
                DebugLog.Info("AppPaths", $"Pending location not cleared: {writeError.GetType().Name}");
            }
        }
        finally
        {
            _nextData = null;
            _nextCache = null;
        }
    }

    private static void WritePathsConfig(string dataDir, string cacheDir,
        string? nextData = null, string? nextCache = null)
    {
        Directory.CreateDirectory(SettingsDir);
        var config = new Dictionary<string, string>
        {
            ["DataDir"] = dataDir,
            ["CacheDir"] = cacheDir
        };
        if (nextData != null && nextCache != null)
        {
            config["NextDataDir"] = nextData;
            config["NextCacheDir"] = nextCache;
        }
        string temp = PathsConfigFile + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(output, config);
                output.Flush(flushToDisk: true);
            }
            File.Move(temp, PathsConfigFile, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public static string? ValidateCustomPaths(string dataPath, string cachePath)
    {
        var dataLabel = "AgreementPage_UserDataDir".GetLocalized();
        var cacheLabel = "AgreementPage_CacheDir".GetLocalized();

        if (string.IsNullOrWhiteSpace(dataPath))
            return string.Format("StoragePath_Error_Empty".GetLocalized(), dataLabel);

        if (string.IsNullOrWhiteSpace(cachePath))
            return string.Format("StoragePath_Error_Empty".GetLocalized(), cacheLabel);

        var dataError = TryNormalizeDirectory(dataPath, dataLabel, out var fullData);
        if (dataError != null)
            return dataError;

        var cacheError = TryNormalizeDirectory(cachePath, cacheLabel, out var fullCache);
        if (cacheError != null)
            return cacheError;

        if (string.Equals(fullData, fullCache, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_Same".GetLocalized(), dataLabel, cacheLabel);

        if (fullData.StartsWith(fullCache, StringComparison.OrdinalIgnoreCase)
            || fullCache.StartsWith(fullData, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_Nested".GetLocalized(), dataLabel, cacheLabel);

        var appDir = NormalizeDirectory(AppContext.BaseDirectory);

        if (fullData.StartsWith(appDir, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_UnderAppDir".GetLocalized(), dataLabel);

        if (fullCache.StartsWith(appDir, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_UnderAppDir".GetLocalized(), cacheLabel);

        if (appDir.StartsWith(fullData, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_ParentOfAppDir".GetLocalized(), dataLabel);

        if (appDir.StartsWith(fullCache, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_ParentOfAppDir".GetLocalized(), cacheLabel);

        if (string.Equals(Path.GetPathRoot(dataPath), fullData, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_DriveRoot".GetLocalized(), dataLabel);

        if (string.Equals(Path.GetPathRoot(cachePath), fullCache, StringComparison.OrdinalIgnoreCase))
            return string.Format("StoragePath_Error_DriveRoot".GetLocalized(), cacheLabel);

        return null;
    }

    private static string? TryNormalizeDirectory(string path, string label, out string normalized)
    {
        try
        {
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException();
            normalized = NormalizeDirectory(path);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            normalized = string.Empty;
            return string.Format("StoragePath_Error_Invalid".GetLocalized(), label);
        }
    }

    private static string NormalizeDirectory(string path)
    {
        return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
               + Path.DirectorySeparatorChar;
    }


    private static bool LoadCustomPaths()
    {
        try
        {
            var json = File.ReadAllText(PathsConfigFile);
            var config = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            if (config == null || !config.TryGetValue("DataDir", out var d) || string.IsNullOrWhiteSpace(d))
                throw new InvalidDataException();
            _dataDir = d;
            if (config.TryGetValue("CacheDir", out var c) && !string.IsNullOrWhiteSpace(c))
                _cacheDir = c;
            if (config.TryGetValue("NextDataDir", out var nextData) &&
                config.TryGetValue("NextCacheDir", out var nextCache))
            {
                _nextData = nextData;
                _nextCache = nextCache;
            }
            return true;
        }
        catch (FileNotFoundException)
        {
            // New installs and older profiles without custom paths use the defaults.
            return true;
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            LocalDiagnostics.Remember(ex, Probe.数据目录);
            return false;
        }
    }


    private static string ResolveStorage(string selected, string folder, out string? missing)
    {
        var fallback = Path.Combine(RootDir, folder);
        missing = null;
        if (string.IsNullOrWhiteSpace(selected) || selected.Equals(fallback, StringComparison.OrdinalIgnoreCase))
            return fallback;

        try
        {
            // Never recreate a missing custom source. Otherwise a second launch may publish
            // an empty copy while the user's actual drive is still disconnected.
            if (!Path.IsPathFullyQualified(selected) || !Directory.Exists(selected))
                throw new DirectoryNotFoundException();
            StoragePathChange.ProbeWriteAccess(selected);
            return selected;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException
                                   or UnauthorizedAccessException)
        {
            missing = selected;
            DebugLog.Info("AppPaths", $"{folder} temporarily unavailable: {ex.GetType().Name}");
            return folder == "Data" ? selected : fallback;
        }
    }

    private static void MigrateOldFiles()
    {
        string oldAppDataDir = Path.Combine(RootDir, "ApplicationData");
        MoveFileIfExists(Path.Combine(oldAppDataDir, "LocalSettings.db"), LocalSettingsDb);

        MoveFileIfExists(Path.Combine(RootDir, "game_accounts.json"), GameAccountsFile);

        string docsFufu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "fufu");
        if (Directory.Exists(docsFufu))
        {
            MoveFileIfExists(Path.Combine(docsFufu, "gacha_data.json"), GachaDataFile);
            MoveFileIfExists(Path.Combine(docsFufu, "metadata.db"), MetadataDb);
            if (!File.Exists(GamePlayTimeFile))
            {
                MoveFileIfExists(Path.Combine(docsFufu, "FufuConfig.cfg"), LegacyFufuConfigFile);
            }
        }

        string exeDir = AppContext.BaseDirectory;


        MoveFileIfExists(Path.Combine(exeDir, "Data", "inventory_cache.json"), InventoryCacheFile);
        MoveFileIfExists(Path.Combine(exeDir, "browser_config.json"), Path.Combine(DataDir, "browser_config.json"));
        MoveFileIfExists(Path.Combine(exeDir, "user.config.json"), Path.Combine(DataDir, "user.config.json"));

        try
        {
            foreach (var file in Directory.GetFiles(exeDir, "config_*.json"))
            {
                string dest = Path.Combine(DataDir, Path.GetFileName(file));
                MoveFileIfExists(file, dest);
            }

            foreach (var file in Directory.GetFiles(exeDir, "display_*.json"))
            {
                string dest = Path.Combine(DataDir, Path.GetFileName(file));
                MoveFileIfExists(file, dest);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("AppPaths", $"[AppPaths] Failed to migrate wildcard files: {ex.Message}");
        }
    }

    private static void MoveFileIfExists(string source, string destination)
    {
        try
        {
            if (File.Exists(source) && !File.Exists(destination))
            {
                string? dir = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.Move(source, destination);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("AppPaths", $"[AppPaths] Migration failed {source}: {ex.Message}");
        }
    }
}
