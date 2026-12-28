using System.Security.Cryptography;
using System.Text.Json;
using FufuLauncher.Messages;
using FufuLauncher.Helpers;
using FufuLauncher.Services;

namespace FufuLauncher.ViewModels;

public partial class PluginSettingsViewModel
{
    private static readonly SemaphoreSlim ConfigurationPreparationGate = new(1, 1);

    private static PresetLoadResult PreparePresetState(ConfigurationLoadRequest request,
        Dictionary<string, Dictionary<string, string>> currentData, CancellationToken cancellationToken)
    {
        var presets = new List<PresetModel>();
        var notifications = new List<NotificationMessage>();
        var directory = request.PresetsDirectory;
        var includeLegacyMain = request.PluginIndex == 0 && !request.LightweightMode;
        var pluginFolder = request.PluginIndex == 1
            ? "FPS"
            : request.LightweightMode
                ? LightweightPluginService.LitePluginFolderName
                : LightweightPluginService.MainPluginFolderName;
        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (UnauthorizedAccessException)
        {
            directory = PluginPresetStorage.GetFallbackDirectory(pluginFolder);
            Directory.CreateDirectory(directory);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var hash = string.Empty;
        if (File.Exists(request.DllPath))
        {
            try
            {
                using var stream = File.OpenRead(request.DllPath);
                using var algorithm = SHA256.Create();
                var buffer = new byte[81920];
                int length;
                while ((length = stream.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    algorithm.TransformBlock(buffer, 0, length, null, 0);
                }

                algorithm.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                hash = Convert.ToHexString(algorithm.Hash!).ToLowerInvariant();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
            }
        }

        var activeId = PluginPresetStorage.ReadActivePresetId(directory, includeLegacyMain);
        var loadedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        PresetModel? active = null;
        foreach (var file in PluginPresetStorage.EnumerateFiles(directory, includeLegacyMain)
                     .OrderBy(file => file, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetFileName(file).Equals("active_state.json", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                var preset = JsonSerializer.Deserialize<PresetModel>(File.ReadAllText(file));
                if (preset == null || string.IsNullOrWhiteSpace(preset.Id) || preset.ConfigData == null ||
                    !loadedIds.Add(preset.Id))
                {
                    continue;
                }

                preset.FilePath = file;
                preset.ConfigData = new Dictionary<string, Dictionary<string, string>>(
                    preset.ConfigData, StringComparer.OrdinalIgnoreCase);
                var modified = preset.ConfigData.Remove("General");
                foreach (var sectionKey in preset.ConfigData.Keys.ToArray())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (preset.ConfigData[sectionKey] == null)
                    {
                        preset.ConfigData.Remove(sectionKey);
                        modified = true;
                        continue;
                    }

                    var stored = new Dictionary<string, string>(preset.ConfigData[sectionKey],
                        StringComparer.OrdinalIgnoreCase);
                    preset.ConfigData[sectionKey] = stored;
                    if (currentData.TryGetValue(sectionKey, out var section) &&
                        stored.GetValueOrDefault("Name") != section.GetValueOrDefault("Name"))
                    {
                        // A renamed label must not replace this preset's value with the active preset's value.
                        var refreshed = new Dictionary<string, string>(section, StringComparer.OrdinalIgnoreCase);
                        if (stored.TryGetValue("Value", out var savedValue)) refreshed["Value"] = savedValue;
                        preset.ConfigData[sectionKey] = refreshed;
                        modified = true;
                    }
                }

                if (preset.DllHash != hash)
                {
                    preset.IsLocked = request.AutoCreatePresets;
                    if (!preset.IsLocked)
                    {
                        preset.DllHash = hash;
                        modified = true;
                    }
                }
                else
                {
                    preset.IsLocked = false;
                }

                if (modified && !preset.IsLocked)
                {
                    WritePreparedPreset(preset, notifications, cancellationToken);
                }

                presets.Add(preset);
                if (preset.Id == activeId)
                {
                    active = preset;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                DebugLog.Info("PluginSettingsViewModel.PresetLoading",
                    $"[PluginSettings] Preset read failed: {file}: {ex}");
            }
        }

        if (active?.IsLocked == true)
        {
            notifications.Add(new NotificationMessage(
                "PluginSettings_PluginChangedTitle".GetLocalized(),
                "PluginSettings_PluginChangedPresetAutoCreated".GetLocalized(),
                NotificationType.Warning, 5000));
            active = null;
        }

        if (active == null)
        {
            var data = currentData.Where(pair => !pair.Key.Equals("General", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(pair => pair.Key,
                    pair => new Dictionary<string, string>(pair.Value, StringComparer.OrdinalIgnoreCase),
                    StringComparer.OrdinalIgnoreCase);
            active = new PresetModel
            {
                Id = Guid.NewGuid().ToString(),
                Name = "PluginSettings_DefaultPreset".GetLocalized(),
                DllHash = hash,
                ConfigData = data
            };
            active.FilePath = Path.Combine(directory, $"{active.Id}.json");
            PluginPresetFile.WriteJson(active.FilePath, active);
            presets.Add(active);
        }

        cancellationToken.ThrowIfCancellationRequested();
        PluginPresetStorage.DisambiguateNames(presets);
        var updates = PluginPresetFile.ValuesForIni(active.ConfigData, currentData);
        if (!string.Equals(activeId, active.Id, StringComparison.OrdinalIgnoreCase))
        {
            PluginPresetFile.ApplyAndRecord(request.IniPath, directory, active.Id, () =>
            {
                if (updates.Count > 0) request.IniFile.UpdateMultiple(updates, cancellationToken);
            });
        }
        else if (updates.Count > 0)
        {
            request.IniFile.UpdateMultiple(updates, cancellationToken);
        }

        return new PresetLoadResult(directory, presets, active, notifications);
    }

    private static void WritePreparedPreset(PresetModel preset, List<NotificationMessage> notifications,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            PluginPresetFile.WriteJson(preset.FilePath, preset);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginSettings", $"Preset update failed: {ex.GetType().Name}");
            notifications.Add(new NotificationMessage(
                "PluginSettings_PresetSaveFailedTitle".GetLocalized(),
                "请检查预设目录是否可写，关闭占用文件的程序后重试。",
                NotificationType.Error, 6000));
        }
    }

    private sealed record PresetLoadResult(
        string Directory,
        IReadOnlyList<PresetModel> Presets,
        PresetModel CurrentPreset,
        IReadOnlyList<NotificationMessage> Notifications);
}