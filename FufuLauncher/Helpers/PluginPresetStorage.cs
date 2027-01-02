using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FufuLauncher.Services;
using FufuLauncher.ViewModels;

namespace FufuLauncher.Helpers;

public static class PluginPresetStorage
{
    public static string GetDirectory(string pluginFolderName) =>
        ResolveDirectory(AppPaths.PluginPresetsDir, pluginFolderName);

    public static string GetFallbackDirectory(string pluginFolderName) =>
        ResolveDirectory(Path.Combine(AppPaths.RootDir, "Data", "PluginPresets"), pluginFolderName);

    private static string ResolveDirectory(string root, string pluginFolderName) =>
        pluginFolderName.Equals(LightweightPluginService.MainPluginFolderName, StringComparison.OrdinalIgnoreCase)
            ? root
            : Path.Combine(root, pluginFolderName);

    public static IEnumerable<string> EnumerateFiles(string directory, bool includeLegacyMain = true)
    {
        foreach (var candidate in GetReadDirectories(directory, includeLegacyMain))
        {
            if (!Directory.Exists(candidate)) continue;

            foreach (var file in Directory.EnumerateFiles(candidate, "*.json"))
            {
                if (!Path.GetFileName(file).Equals("active_state.json", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }
        }
    }

    public static IReadOnlyList<PresetModel> ReadPresets(string directory, bool includeLegacyMain = true)
    {
        var result = new List<PresetModel>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in EnumerateFiles(directory, includeLegacyMain))
        {
            try
            {
                var preset = JsonSerializer.Deserialize<PresetModel>(File.ReadAllText(file));
                if (preset == null || string.IsNullOrWhiteSpace(preset.Id) || preset.ConfigData == null ||
                    !ids.Add(preset.Id)) continue;

                preset.FilePath = file;
                result.Add(preset);
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginPresetStorage", $"[PluginPresets] Preset read failed: {file}: {ex}");
            }
        }

        DisambiguateNames(result);
        return result;
    }

    // Older releases allowed several "default" presets. Never merge or delete those files.
    internal static void DisambiguateNames(IEnumerable<PresetModel> presets)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var preset in presets.OrderBy(p => p.FilePath, StringComparer.OrdinalIgnoreCase))
        {
            var name = string.IsNullOrWhiteSpace(preset.Name) ? "默认预设" : preset.Name.Trim();
            if (names.Contains(name)) name = PluginPresetFile.UniqueName(name, names);
            names.Add(name);
            preset.Name = name;
        }
    }

    // Opening the dedicated settings page later reapplies the active preset over the INI.
    // For an inactive built-in, persist the user's edits to that same preset before reporting success.
    internal static Task SaveEditorConfigAsync(string path, string text, Encoding encoding)
    {
        bool main = PluginConfigGuard.IsMainPluginConfigPath(path);
        if (!main && !Path.GetFullPath(path).Equals(LightweightPluginService.LitePluginConfigPath,
                StringComparison.OrdinalIgnoreCase))
            return File.WriteAllTextAsync(path, text, encoding);

        return Task.Run(() =>
        {
            var preset = GetCompatiblePreset(main);
            byte[] bytes = [.. encoding.GetPreamble(), .. encoding.GetBytes(text)];
            if (preset == null)
            {
                PluginPresetFile.WriteAtomic(path, bytes);
                return;
            }

            var ini = new IniFile(path);
            var before = ini.ReadAll();
            PluginPresetFile.WithIniRollback(path, () =>
            {
                PluginPresetFile.WriteAtomic(path, bytes);
                if (PluginPresetFile.MergeEditedValues(preset.ConfigData, before, ini.ReadAll()))
                    PluginPresetFile.WriteJson(preset.FilePath, preset);
            });
        });
    }

    private static PresetModel? GetCompatiblePreset(bool main)
    {
        var folder = main ? LightweightPluginService.MainPluginFolderName : LightweightPluginService.LitePluginFolderName;
        var directory = GetDirectory(folder);
        var id = ReadActivePresetId(directory, main);
        if (string.IsNullOrEmpty(id))
        {
            directory = GetFallbackDirectory(folder);
            id = ReadActivePresetId(directory, main);
        }
        if (string.IsNullOrEmpty(id)) return null;

        var preset = ReadPresets(directory, main).FirstOrDefault(p => p.Id == id);
        if (preset == null) return null;

        // Never update a preset locked to an older plugin build.
        var binary = main
            ? LightweightPluginService.FindMainPluginDisabledPath() ?? LightweightPluginService.MainPluginDllPath
            : LightweightPluginService.FindLitePluginDisabledPath() ?? LightweightPluginService.LitePluginDllPath;
        if (!File.Exists(binary)) return null;
        using var stream = File.OpenRead(binary);
        return string.Equals(preset.DllHash, Convert.ToHexString(SHA256.HashData(stream)), StringComparison.OrdinalIgnoreCase)
            ? preset : null;
    }

    public static string ReadActivePresetId(string directory, bool includeLegacyMain = true)
    {
        foreach (var candidate in GetReadDirectories(directory, includeLegacyMain))
        {
            var file = Path.Combine(candidate, "active_state.json");
            if (!File.Exists(file)) continue;

            try
            {
                var state = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file));
                if (state?.TryGetValue("ActiveId", out var id) == true && !string.IsNullOrWhiteSpace(id))
                {
                    return id;
                }
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginPresetStorage", $"[PluginPresets] Active state read failed: {file}: {ex}");
            }
        }

        return string.Empty;
    }

    private static IEnumerable<string> GetReadDirectories(string directory, bool includeLegacyMain)
    {
        yield return directory;
        if (includeLegacyMain)
        {
            yield return Path.Combine(directory, LightweightPluginService.MainPluginFolderName);
        }
    }
}