/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Messages;
using FufuLauncher.Helpers;

namespace FufuLauncher.ViewModels;

public partial class PluginSettingsViewModel
{
    #region 预设管理

    private string GetTargetDllHash()
    {
        if (!File.Exists(_dllPath)) return string.Empty;

        try
        {
            using var sha256 = SHA256.Create();
            using var stream = File.OpenRead(_dllPath);
            var hashBytes = sha256.ComputeHash(stream);
            return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
        }
        catch
        {
            return string.Empty;
        }
    }

    private void ManagePresets(Dictionary<string, Dictionary<string, string>> currentIniData)
    {
        var request = new ConfigurationLoadRequest(_iniFile, _iniPath, _dllPath, _presetsDir,
            SelectedPluginIndex, IsLightweightMode, IsAutoCreatePresetEnabled);
        PresetLoadResult result;
        ConfigurationPreparationGate.Wait();
        try
        {
            result = PreparePresetState(request, currentIniData, CancellationToken.None);
        }
        finally
        {
            ConfigurationPreparationGate.Release();
        }

        _presetsDir = result.Directory;
        AvailablePresets.Clear();
        foreach (var preset in result.Presets)
        {
            AvailablePresets.Add(preset);
        }

        CurrentPreset = result.CurrentPreset;
        foreach (var notification in result.Notifications)
        {
            WeakReferenceMessenger.Default.Send(notification);
        }
    }

    public bool CanManagePresets => !IsLoadingConfiguration && IsSettingsInteractable && CurrentPreset != null;

    internal string SuggestPresetName(string stem) =>
        PluginPresetFile.UniqueName(stem, AvailablePresets.Select(item => item.Name));

    internal bool NameInUse(string name, PresetModel? except = null) => AvailablePresets.Any(p =>
        p != except && string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    private static Dictionary<string, Dictionary<string, string>> ReadDefaultTemplate()
    {
        var template = new IniFile(LocalFiles.Resolve("config.ini")).ReadAll();
        if (!template.ContainsKey("General") || !template.ContainsKey("TargetFps") || !template.ContainsKey("DEV"))
            throw new InvalidDataException("缺少本地默认设置。");
        return template;
    }

    public void RestoreLocalDefaults()
    {
        if (!HasLocalMainConfiguration || !CanManagePresets) return;
        var data = PluginPresetFile.Defaults(ReadDefaultTemplate());
        BackupCurrentPreset();
        CreateAndSwitch(SuggestPresetName("本地默认"), data);
    }

    internal void CopyCurrentPreset(string name)
    {
        if (CanManagePresets) CreateAndSwitch(name, CurrentPreset.ConfigData);
    }

    internal void CompareCurrentPreset(CompatibilityCheck check)
    {
        if (!CanManagePresets || !HasLocalMainConfiguration || CurrentPreset.IsLocked ||
            !check.AppliesTo(CurrentPreset.ConfigData)) return;
        if (_loadedFiles == null || !_loadedFiles.Matches(PluginSettingsFiles.Capture(_iniPath, _dllPath,
                _presetsDir, FufuLauncher.Services.LightweightPluginService.MainPluginFolderName)) ||
            !check.MatchesInstallation(CurrentPreset.ConfigData, _iniFile.ReadAll()))
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage("配置已经变化",
                "本次未创建副本。请重新打开插件设置，确认当前配置后再试。", NotificationType.Warning, 6000));
            return;
        }
        CreateAndSwitch(SuggestPresetName("排查 · " + check.Name), check.Copy(CurrentPreset.ConfigData),
            comparison: check);
    }

    internal void ImportPreset(string name, PluginPresetFile.Import import)
    {
        if (HasLocalMainConfiguration && CanManagePresets) CreateAndSwitch(name, import.Settings);
    }

    internal PluginPresetFile.Import ReadImport(string path) => PluginPresetFile.Read(path, ReadDefaultTemplate());

    internal void ExportCurrentPreset(string path)
    {
        var absolute = Path.GetFullPath(path);
        if (!Path.GetExtension(absolute).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            absolute.StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(_presetsDir)) +
                                Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择预设工作目录以外的 JSON 文件。");

        PluginPresetFile.WriteAtomic(absolute, CurrentPresetBytes());
    }

    private byte[] CurrentPresetBytes()
    {
        if (!HasLocalMainConfiguration || !CanManagePresets) throw new InvalidOperationException();
        return PluginPresetFile.Export(CurrentPreset.Name, CurrentPreset.ConfigData, ReadDefaultTemplate());
    }

    private string BackupsDirectory => Path.Combine(_presetsDir, "Backups");

    internal void BackupCurrentPreset()
    {
        var bytes = CurrentPresetBytes();
        Directory.CreateDirectory(BackupsDirectory);
        var path = Path.Combine(BackupsDirectory, $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.json");
        PluginPresetFile.WriteAtomic(path, bytes);
    }

    internal sealed record BackupEntry(string Path, string Label);

    internal IReadOnlyList<BackupEntry> ListBackups()
    {
        var result = new List<BackupEntry>();
        if (!Directory.Exists(BackupsDirectory)) return result;
        var template = ReadDefaultTemplate();
        foreach (var path in Directory.EnumerateFiles(BackupsDirectory, "*.json").OrderDescending())
        {
            try
            {
                var data = PluginPresetFile.Read(path, template);
                result.Add(new BackupEntry(path, $"{File.GetLastWriteTime(path):yyyy-MM-dd HH:mm:ss}   {data.Name}"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                       or System.Text.Json.JsonException or InvalidOperationException or FormatException)
            {
                DebugLog.Info("PluginSettings", $"Backup ignored: {ex.GetType().Name}");
            }
        }
        return result;
    }

    public void ClearAllPresets()
    {
        try
        {
            var includeLegacyMain = SelectedPluginIndex == 0 && !IsLightweightMode;
            foreach (var file in PluginPresetStorage.EnumerateFiles(_presetsDir, includeLegacyMain).ToArray())
            {
                File.Delete(file);
            }

            var stateFile = Path.Combine(_presetsDir, "active_state.json");
            if (File.Exists(stateFile))
            {
                File.Delete(stateFile);
            }

            if (includeLegacyMain)
            {
                var legacyStateFile = Path.Combine(_presetsDir,
                    FufuLauncher.Services.LightweightPluginService.MainPluginFolderName, "active_state.json");
                if (File.Exists(legacyStateFile))
                {
                    File.Delete(legacyStateFile);
                }
            }

            AvailablePresets.Clear();
            CurrentPreset = null;
        }
        catch (Exception ex)
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage(
                "PluginSettings_ClearFailedTitle".GetLocalized(),
                string.Format("PluginSettings_ClearPresetFailedDetail_Format".GetLocalized(), ex.Message),
                NotificationType.Error,
                6000
            ));
        }
    }

    private void CreateAndSwitch(string name, Dictionary<string, Dictionary<string, string>> data,
        CompatibilityCheck? comparison = null)
    {
        if (!CanManagePresets || !PluginPresetFile.IsValidName(name) || NameInUse(name)) return;
        var cleanData = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in data)
        {
            if (!kvp.Key.Equals("General", StringComparison.OrdinalIgnoreCase))
            {
                cleanData[kvp.Key] = new Dictionary<string, string>(kvp.Value, StringComparer.OrdinalIgnoreCase);
            }
        }

        var preset = new PresetModel
        {
            Id = Guid.NewGuid().ToString(),
            Name = name.Trim(),
            DllHash = GetTargetDllHash(),
            ConfigData = cleanData
        };

        preset.FilePath = Path.Combine(_presetsDir, $"{preset.Id}.json");
        if (!SavePresetToFile(preset)) return;
        AvailablePresets.Add(preset);
        if (SwitchPreset(preset, comparison) || comparison == null) return;
        // Remove only the just-created comparison if the INI or active selection could not be saved.
        try
        {
            File.Delete(preset.FilePath);
            AvailablePresets.Remove(preset);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportPresetWriteFailure(ex, "排查副本未启用，仍保留在列表中");
        }
    }

    public bool RenamePreset(PresetModel preset, string name)
    {
        if (!CanManagePresets || !AvailablePresets.Contains(preset) ||
            !PluginPresetFile.IsValidName(name) || NameInUse(name, preset)) return false;

        var newName = name.Trim();
        if (preset.Name == newName) return true;

        var previousName = preset.Name;
        preset.Name = newName;
        if (SavePresetToFile(preset))
        {
            _loadedFiles?.RecordSave(preset.FilePath);
            return true;
        }

        preset.Name = previousName;
        return false;
    }

    private bool SavePresetToFile(PresetModel preset)
    {
        if (string.IsNullOrEmpty(preset.FilePath)) return false;
        try
        {
            PluginPresetFile.WriteJson(preset.FilePath, preset);
            return true;
        }
        catch (Exception ex)
        {
            ReportPresetWriteFailure(ex, "预设未保存");
            return false;
        }
    }

    private static void ReportPresetWriteFailure(Exception error, string title)
    {
        DebugLog.Info("PluginSettings", $"{title}: {error.GetType().Name}");
        WeakReferenceMessenger.Default.Send(new NotificationMessage(title,
            "请检查配置和预设文件是否可写，关闭占用文件的程序后再试。", NotificationType.Error, 6000));
    }

    public void ApplyQuickFpsTargetFps(int fps)
    {
        if (SelectedPluginIndex != 0 || IsLightweightMode) return;

        var preset = CurrentPreset;
        if (preset?.ConfigData == null) return;

        var section = preset.ConfigData
            .FirstOrDefault(item => item.Key.Equals("TargetFps", StringComparison.OrdinalIgnoreCase))
            .Value;
        if (section == null)
        {
            section = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            preset.ConfigData["TargetFps"] = section;
        }

        var valueKey = section.Keys
                           .FirstOrDefault(key => key.Equals("Value", StringComparison.OrdinalIgnoreCase))
                       ?? "Value";
        section[valueKey] = fps.ToString(CultureInfo.InvariantCulture);
    }

    private void OnSettingValueChanged(string section, string key, string value)
    {
        if (CurrentPreset == null) return;

        if (section.Equals("General", StringComparison.OrdinalIgnoreCase)) return;

        var data = CurrentPreset.ConfigData;
        var previous = data.GetValueOrDefault(section);
        var updated = previous == null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(previous, StringComparer.OrdinalIgnoreCase);
        updated[key] = value;
        data[section] = updated;
        try
        {
            PluginPresetFile.WriteJson(CurrentPreset.FilePath, CurrentPreset);
            _loadedFiles?.RecordSave(_iniPath);
            _loadedFiles?.RecordSave(CurrentPreset.FilePath);
        }
        catch
        {
            if (previous == null) data.Remove(section);
            else data[section] = previous;
            throw; // Restore the INI and the visible value in the caller.
        }
    }

    public string GetPresetLockReason(PresetModel preset)
    {
        if (preset == null || !preset.IsLocked) return string.Empty;

        var currentHash = GetTargetDllHash();
        if (string.IsNullOrEmpty(preset.DllHash))
        {
            return "PluginSettings_PresetNoHashHint".GetLocalized();
        }

        if (string.IsNullOrEmpty(currentHash))
        {
            return "PluginSettings_PresetNoPluginHashHint".GetLocalized();
        }

        if (!string.Equals(preset.DllHash, currentHash, StringComparison.OrdinalIgnoreCase))
        {
            return "PluginSettings_PresetHashMismatchHint".GetLocalized();
        }

        return "PluginSettings_PresetLockedHint".GetLocalized();
    }

    public bool ForceUnlockAndSwitchPreset(PresetModel targetPreset)
    {
        if (targetPreset == null || !CanManagePresets || !AvailablePresets.Contains(targetPreset)) return false;
        var previous = targetPreset.DllHash;
        targetPreset.DllHash = GetTargetDllHash();
        if (!SavePresetToFile(targetPreset))
        {
            targetPreset.DllHash = previous;
            return false;
        }
        targetPreset.IsLocked = false;
        return SwitchPreset(targetPreset);
    }

    private bool ActivatePreset(PresetModel target, CompatibilityCheck? comparison = null)
    {
        if (target == null || target.IsLocked || !AvailablePresets.Contains(target) ||
            !CanManagePresets) return false;
        if (!File.Exists(target.FilePath))
        {
            WeakReferenceMessenger.Default.Send(new NotificationMessage("找不到这份预设",
                "文件可能已被移动或删除。请重新打开设置页，或从备份恢复。", NotificationType.Warning, 5000));
            return false;
        }
        ConfigurationPreparationGate.Wait();
        try
        {
            var installed = _iniFile.ReadAll();
            var updates = PluginPresetFile.ValuesForIni(target.ConfigData, installed);
            if (comparison != null && (updates.Count != 1 || !updates.ContainsKey(comparison.Key) ||
                !comparison.MatchesInstallation(CurrentPreset.ConfigData, installed)))
            {
                WeakReferenceMessenger.Default.Send(new NotificationMessage("配置已经变化",
                    "请重新打开插件设置，确认当前配置后再试。", NotificationType.Warning, 6000));
                return false;
            }
            PluginPresetFile.ApplyAndRecord(_iniPath, _presetsDir, target.Id, () =>
            {
                if (updates.Count > 0) _iniFile.UpdateMultiple(updates);
            });
            CurrentPreset = target;
            return true;
        }
        catch (Exception ex)
        {
            ReportPresetWriteFailure(ex, "预设切换失败");
            return false;
        }
        finally { ConfigurationPreparationGate.Release(); }
    }

    public bool SwitchPreset(PresetModel targetPreset) => SwitchPreset(targetPreset, null);

    private bool SwitchPreset(PresetModel targetPreset, CompatibilityCheck? comparison)
    {
        if (targetPreset == null) return false;
        if (targetPreset == CurrentPreset) return true;
        if (!ActivatePreset(targetPreset, comparison)) return false;
        LoadConfiguration();
        WeakReferenceMessenger.Default.Send(new NotificationMessage(
            "PluginSettings_PresetSwitchedTitle".GetLocalized(),
            string.Format("PluginSettings_CurrentPresetDetail_Format".GetLocalized(), targetPreset.Name),
            NotificationType.Success, 3000));
        return true;
    }

    internal void DeleteCurrentPreset(PresetModel replacement)
    {
        var previous = CurrentPreset;
        if (previous == null || previous == replacement || !CanManagePresets) return;
        BackupCurrentPreset();
        if (!ActivatePreset(replacement)) return;
        try
        {
            File.Delete(previous.FilePath);
            WeakReferenceMessenger.Default.Send(new NotificationMessage("已删除预设",
                "需要时可在「预设管理」中从备份恢复。", NotificationType.Success, 3000));
        }
        catch (Exception ex)
        {
            ReportPresetWriteFailure(ex, "已切换预设，原预设未删除");
        }
        finally { LoadConfiguration(); }
    }

    #endregion
}
