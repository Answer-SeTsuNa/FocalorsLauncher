/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Windows.Storage.Pickers;

namespace FufuLauncher.ViewModels;

public class PluginViewModel : INotifyPropertyChanged
{
    private readonly string _pluginsPath;
    private ObservableCollection<PluginItem> _plugins;
    private string _statusMessage;
    private bool _isLoading;
    private bool _isEmpty;
    public event EventHandler<string>? DuplicateDetected;
    internal Func<PluginItem, Task>? ConfirmImportAsync { get; set; }

    public ObservableCollection<PluginItem> Plugins
    {
        get => _plugins;
        set
        {
            _plugins = value;
            OnPropertyChanged();
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        set
        {
            _statusMessage = value;
            OnPropertyChanged();
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set
        {
            _isLoading = value;
            OnPropertyChanged();
        }
    }

    public bool IsEmpty
    {
        get => _isEmpty;
        set
        {
            _isEmpty = value;
            OnPropertyChanged();
        }
    }

    public ICommand RefreshCommand
    {
        get;
    }

    public ICommand AddPluginCommand
    {
        get;
    }

    public ICommand DeletePluginCommand
    {
        get;
    }

    public ICommand SortCommand
    {
        get;
    }

    public ICommand OpenFolderCommand
    {
        get;
    }

    public PluginViewModel()
    {
        _pluginsPath = Path.Combine(AppContext.BaseDirectory, "Plugins");
        Plugins = new ObservableCollection<PluginItem>();

        RefreshCommand = new RelayCommand(LoadPlugins);
        AddPluginCommand = new RelayCommand(AddPluginAsync);
        DeletePluginCommand = new RelayCommand<PluginItem>(DeletePlugin);
        SortCommand = new RelayCommand<string>(SortPlugins);
        OpenFolderCommand = new RelayCommand(OpenPluginFolder);
    }

    private void EnsureDirectoryExists()
    {
        if (!Directory.Exists(_pluginsPath))
        {
            Directory.CreateDirectory(_pluginsPath);
        }

        if (File.GetAttributes(_pluginsPath).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("插件目录不能使用链接。");
    }

    private void UpdateIsEmpty()
    {
        IsEmpty = Plugins == null || Plugins.Count == 0;
    }

    private (string? Name, string? Developer, string? Description) GetPluginInfoFromConfig(string? configPath)
    {
        if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return (null, null, null);

        string? name = null;
        string? dev = null;
        string? desc = null;

        try
        {
            var lines = File.ReadAllLines(configPath);
            bool inGeneralSection = false;

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inGeneralSection = trimmed.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (inGeneralSection)
                {
                    var parts = trimmed.Split('=', 2);
                    if (parts.Length == 2)
                    {
                        var key = parts[0].Trim();
                        var val = parts[1].Trim();

                        if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) name = val;
                        else if (key.Equals("Developer", StringComparison.OrdinalIgnoreCase)) dev = val;
                        else if (key.Equals("Description", StringComparison.OrdinalIgnoreCase)) desc = val;
                    }
                }
            }
        }
        catch
        {
        }

        return (name, dev, desc);
    }

    public void LoadPlugins() => LoadPlugins(null);

    private void LoadPlugins(string? importedPath)
    {
        try
        {
            IsLoading = true;
            Plugins.Clear();
            EnsureDirectoryExists();

            var rootDir = new DirectoryInfo(_pluginsPath);
            var subDirs = rootDir.GetDirectories();
            var nameConflictTracker = new Dictionary<string, List<string>>();
            var versionGuard = App.GetService<PluginGameVersionGuard>();

            foreach (var dir in subDirs)
            {
                if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var iniFile = dir.GetFiles("config.ini").FirstOrDefault()
                              ?? dir.GetFiles("*.ini").FirstOrDefault();
                if (iniFile?.Attributes.HasFlag(FileAttributes.ReparsePoint) == true) continue;

                var versionStatus = versionGuard.Inspect(dir.FullName, iniFile?.FullName);
                if (versionStatus.IsBlocked)
                {
                    versionGuard.TryDisablePlugin(dir.FullName, iniFile?.FullName, out _);
                }

                var dllFile = dir.GetFiles("*.dll").FirstOrDefault();
                var disabledFile = dir.GetFiles("*.dll.disabled").FirstOrDefault()
                                   ?? dir.GetFiles("*.disabled").FirstOrDefault();

                FileInfo? targetFile = dllFile ?? disabledFile;
                if (targetFile == null) continue;

                bool isEnabled = dllFile != null && !versionStatus.IsBlocked;

                if (iniFile == null)
                {
                    string newConfigPath = Path.Combine(dir.FullName, "config.ini");
                    string configContent =
                        $"[General]\r\nFile = {targetFile.Name}\r\nName = {dir.Name}\r\nDescription = Auto-generated config\r\n";
                    File.WriteAllText(newConfigPath, configContent, Encoding.UTF8);
                    iniFile = new FileInfo(newConfigPath);
                }

                string displayName = targetFile.Name;
                string developer = "";
                string description = "";

                if (iniFile != null)
                {
                    var info = GetPluginInfoFromConfig(iniFile.FullName);
                    if (!string.IsNullOrEmpty(info.Name)) displayName = info.Name;
                    if (!string.IsNullOrEmpty(info.Developer)) developer = info.Developer;
                    if (!string.IsNullOrEmpty(info.Description)) description = info.Description;
                }

                if (!string.IsNullOrEmpty(description) &&
                    PluginContentTranslationService.Instance.TryGetCachedTranslation(description,
                        out var cachedDescription))
                {
                    description = cachedDescription;
                }

                if (!nameConflictTracker.ContainsKey(displayName))
                {
                    nameConflictTracker[displayName] = new List<string>();
                }

                nameConflictTracker[displayName].Add(dir.Name);

                var pluginItem = new PluginItem
                {
                    FileName = targetFile.Name,
                    DisplayName = displayName,
                    Developer = developer,
                    Description = description,
                    FullPath = targetFile.FullName,
                    DirectoryPath = dir.FullName,
                    ConfigFilePath = iniFile?.FullName,
                    IsEnabled = isEnabled,
                    FileSize = targetFile.Length,
                    DateModified = targetFile.LastWriteTime
                };

                ApplyGameVersionDisplay(pluginItem, versionStatus);
                Plugins.Add(pluginItem);
            }

            StatusMessage = string.Format("Plugin_LoadDoneCount_Format".GetLocalized(), Plugins.Count);
            CheckForDuplicates(nameConflictTracker);
            QueueDescriptionTranslation(Plugins.ToArray());
        }
        catch (Exception ex)
        {
            StatusMessage = "无法读取部分插件。请检查插件目录和读取权限，移除链接后刷新列表。";
            NotifyPluginOperationBlocked(StatusMessage);
            DebugLog.Info("PluginViewModel", $"[PluginVM] Load Error: {ex}");
        }
        finally
        {
            IsLoading = false;
            UpdateIsEmpty();
            _ = RefreshTrustListAsync(Plugins.ToArray(), importedPath);
        }
    }

    private async Task RefreshTrustListAsync(IEnumerable<PluginItem> items, string? importedPath)
    {
        foreach (var item in items)
        {
            if (!Plugins.Contains(item)) continue;
            await RefreshTrustAsync(item);
            if (ConfirmImportAsync != null && Plugins.Contains(item) &&
                string.Equals(importedPath, item.FullPath, StringComparison.OrdinalIgnoreCase))
            {
                await ConfirmImportAsync(item);
            }
        }
    }

    internal async Task RefreshTrustAsync(PluginItem item)
    {
        var path = item.FullPath;
        item.SetTrust(null, checking: true);
        PluginTrustInfo? info = null;
        try
        {
            info = await Task.Run(() => PluginTrustService.Current.Inspect(path));
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginViewModel", $"Plugin trust check failed: {ex.GetType().Name}");
        }
        finally
        {
            if (item.FullPath == path) item.SetTrust(info);
        }
    }

    private void CheckForDuplicates(Dictionary<string, List<string>> tracker)
    {
        var duplicates = tracker.Where(kv => kv.Value.Count > 1).ToList();

        if (duplicates.Any())
        {
            StringBuilder sb = new();
            sb.AppendLine("PluginPage_DuplicateDetectedHeader".GetLocalized());
            sb.AppendLine();

            foreach (var item in duplicates)
            {
                sb.AppendLine(string.Format("PluginPage_DuplicatePluginNameFormat".GetLocalized(), item.Key));
                sb.AppendLine("PluginPage_DuplicateConflictsHeader".GetLocalized());
                foreach (var folder in item.Value)
                {
                    sb.AppendLine(string.Format("PluginPage_DuplicateFolderItemFormat".GetLocalized(), folder));
                }

                sb.AppendLine();
            }

            sb.AppendLine("PluginPage_DuplicateHint".GetLocalized());

            DuplicateDetected?.Invoke(this, sb.ToString());
        }
    }

    private static bool IsValidFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name) && !name.EndsWith('.') && !name.EndsWith(' ') &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private async void AddPluginAsync()
    {
        try
        {
            var path = await FilePickerService.PickOpenFileAsync(
                null,
                new[] { ("Plugin_PluginFiles".GetLocalized(), new[] { ".dll" }) },
                PickerLocationId.ComputerFolder,
                msg => StatusMessage = msg);
            if (!string.IsNullOrEmpty(path))
            {
                EnsureDirectoryExists();

                var fileName = Path.GetFileName(path);
                var folderName = Path.GetFileNameWithoutExtension(fileName);
                if (!IsValidFolderName(folderName) || !fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                    LightweightPluginService.IsMainPluginPackage(folderName, fileName) ||
                    fileName.Equals(PluginInjectionResolver.LitePluginDllName, StringComparison.OrdinalIgnoreCase) ||
                    fileName.Equals(PluginTrustService.LoaderRole, StringComparison.OrdinalIgnoreCase))
                {
                    NotifyPluginOperationBlocked("请选择第三方插件的 DLL 文件。主插件、轻量插件及配套文件请通过完整安装包更新。");
                    return;
                }
                var destFolderPath = Path.Combine(_pluginsPath, folderName);

                var blockReason = App.GetService<LightweightPluginService>()
                    .GetInstallBlockReason(folderName, fileName);
                if (blockReason != null)
                {
                    StatusMessage = blockReason;
                    NotifyPluginOperationBlocked(blockReason);
                    return;
                }

                if (Directory.Exists(destFolderPath))
                {
                    NotifyPluginOperationBlocked("已存在同名插件文件夹。请先打开插件目录核对文件，原文件已保留。");
                    return;
                }

                var folder = Directory.CreateDirectory(destFolderPath);
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("插件文件夹不能使用链接。");
                // An interrupted import or a declined confirmation must never enable a DLL.
                var destPath = Path.Combine(destFolderPath, fileName + ".disabled");
                File.Copy(path, destPath, overwrite: false);

                await App.GetService<PluginProvenanceStore>()
                    .RecordAsync(folderName, PluginProvenanceStore.SourceLauncherImport, destPath, null);

                var configPath = Path.Combine(destFolderPath, "config.ini");
                if (!File.Exists(configPath))
                {
                    string configContent =
                        $"[General]\r\nFile = {fileName}\r\nName = {folderName}\r\nDescription = Auto-generated config\r\n";
                    File.WriteAllText(configPath, configContent, Encoding.UTF8);
                }

                StatusMessage = string.Format("Plugin_AddPlugin_Format".GetLocalized(), folderName);
                LoadPlugins(destPath);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginViewModel", $"Plugin import failed: {ex.GetType().Name}");
            StatusMessage = "未能完成导入。请检查文件是否被占用、插件目录是否可写，然后刷新列表。";
            NotifyPluginOperationBlocked(StatusMessage);
        }
    }

    private static void ApplyGameVersionDisplay(PluginItem item, PluginGameVersionStatus status)
    {
        var parsed = status.Support is PluginGameVersionSupport.Supported
            or PluginGameVersionSupport.Unsupported
            or PluginGameVersionSupport.Unknown;

        item.GameVersionText = parsed && !string.IsNullOrEmpty(status.DeclaredRule)
            ? string.Format("PluginGameVersion_Supported_Format".GetLocalized(), status.DeclaredRule)
            : string.Empty;

        item.IsVersionBlocked = status.IsBlocked;
        item.VersionBlockMessage = !status.IsBlocked
            ? string.Empty
            : status.Support == PluginGameVersionSupport.Malformed
                ? "PluginGameVersion_CardMalformed".GetLocalized()
                : string.Format("PluginGameVersion_CardUnsupported_Format".GetLocalized(), status.GameVersion);
    }

    internal void TogglePlugin(PluginItem item, PluginTrustInfo? verified = null, bool forceDisable = false)
    {
        if (!Plugins.Contains(item) || !File.Exists(item.FullPath)) return;

        bool enabling = !forceDisable && item.FullPath.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);

        if (enabling)
        {
            if (verified?.Allowed != true || verified.FilePath != item.FullPath)
            {
                NotifyPluginOperationBlocked(verified?.Message ?? "请先确认插件来源，再启用插件。");
                item.RefreshState();
                return;
            }

            var versionStatus = App.GetService<PluginGameVersionGuard>()
                .Inspect(item.DirectoryPath, item.ConfigFilePath);
            ApplyGameVersionDisplay(item, versionStatus);

            if (versionStatus.IsBlocked)
            {
                StatusMessage = versionStatus.BlockMessage;
                NotifyPluginOperationBlocked(versionStatus.BlockMessage);
                item.RefreshState();
                return;
            }

            var constraint = App.GetService<ConstraintService>();
            if (constraint.IsRestricted &&
                LightweightPluginService.IsMainPluginPackage(Path.GetFileName(item.DirectoryPath),
                    Path.GetFileName(item.FullPath)))
            {
                StatusMessage = constraint.BlockMessage;
                NotifyPluginOperationBlocked(constraint.BlockMessage);
                item.RefreshState();
                return;
            }

            var blockReason = App.GetService<LightweightPluginService>()
                .GetInstallBlockReason(null, Path.GetFileName(item.FullPath));
            if (blockReason != null)
            {
                StatusMessage = blockReason;
                NotifyPluginOperationBlocked(blockReason);
                item.RefreshState();
                return;
            }
        }

        string newPath = string.Empty;

        try
        {
            newPath = PluginTrustService.Current.SetEnabled(item.FullPath, enabling);
            item.FullPath = newPath;
            item.FileName = Path.GetFileName(newPath);
            item.IsEnabled = enabling;

            StatusMessage = string.Format("Plugin_StateChanged_Format".GetLocalized(),
                enabling ? "Common_Enable".GetLocalized() : "Common_Disable".GetLocalized(), item.DisplayName);
        }
        catch (Exception ex)
        {
            var lockedFile = FileLockHelper.FindLockedFile(item.FullPath, newPath);
            if (lockedFile != null)
            {
                StatusMessage = FileLockHelper.GetLockedFileMessage(lockedFile);
                NotifyPluginLockedFile(lockedFile);
                item.RefreshState();
                return;
            }

            DebugLog.Info("PluginViewModel", $"Plugin state change failed: {ex.GetType().Name}");
            StatusMessage = "未能切换插件状态。请检查文件是否被占用、插件目录是否可写，然后刷新列表。";
            NotifyPluginOperationBlocked(StatusMessage);
            item.RefreshState();
        }
    }

    private static void NotifyPluginLockedFile(string lockedFilePath)
    {
        WeakReferenceMessenger.Default.Send(new NotificationMessage(
            FileLockHelper.GetLockedFileTitle(),
            FileLockHelper.GetLockedFileMessage(lockedFilePath),
            NotificationType.Error,
            8000));
    }

    private static void NotifyPluginOperationBlocked(string message)
    {
        WeakReferenceMessenger.Default.Send(new NotificationMessage(
            "AdminWarningTitle".GetLocalized(),
            message,
            NotificationType.Warning,
            5000));
    }

    private void DeletePlugin(PluginItem? item)
    {
        if (item == null || !item.CanManagePlugin || !Plugins.Contains(item)) return;

        if (Directory.Exists(item.DirectoryPath))
        {
            var lockedFile = FileLockHelper.FindLockedFileInDirectory(item.DirectoryPath);
            if (lockedFile != null)
            {
                StatusMessage = FileLockHelper.GetLockedFileMessage(lockedFile);
                NotifyPluginLockedFile(lockedFile);
                return;
            }
        }

        try
        {
            if (Directory.Exists(item.DirectoryPath))
            {
                Directory.Delete(item.DirectoryPath, true);
                Plugins.Remove(item);
                UpdateIsEmpty();
                StatusMessage = string.Format("Plugin_Deleted_Format".GetLocalized(), item.DisplayName);
            }
        }
        catch (Exception ex)
        {
            var lockedFile = FileLockHelper.FindLockedFileInDirectory(item.DirectoryPath);
            if (lockedFile != null)
            {
                StatusMessage = FileLockHelper.GetLockedFileMessage(lockedFile);
                NotifyPluginLockedFile(lockedFile);
                return;
            }

            StatusMessage = string.Format("Common_DeleteFailed_Format".GetLocalized(), ex.Message);
        }
    }

    public void PerformRename(PluginItem item, string newName)
    {
        if (!item.CanManagePlugin || !Plugins.Contains(item)) return;
        if (!IsValidFolderName(newName) ||
            newName.Equals(PluginInjectionResolver.LitePluginFolderName, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(item.DirectoryPath).Equals(PluginInjectionResolver.LitePluginFolderName, StringComparison.OrdinalIgnoreCase) ||
            LightweightPluginService.IsMainPluginPackage(newName, item.FileName) ||
            LightweightPluginService.IsMainPluginPackage(Path.GetFileName(item.DirectoryPath), item.FileName))
        {
            NotifyPluginOperationBlocked("请使用有效的文件夹名称，主插件和轻量插件的目录和文件名需要保留。");
            return;
        }

        try
        {
            var oldDir = item.DirectoryPath;
            var parentDir = Directory.GetParent(oldDir)?.FullName;
            if (parentDir == null) return;

            var newDir = Path.Combine(parentDir, newName);

            if (string.Equals(oldDir, newDir, StringComparison.OrdinalIgnoreCase)) return;

            if (Directory.Exists(newDir))
            {
                StatusMessage = "Plugin_RenameFailedExists".GetLocalized();
                return;
            }

            Directory.Move(oldDir, newDir);

            item.DirectoryPath = newDir;
            var fileName = Path.GetFileName(item.FullPath);
            item.FullPath = Path.Combine(newDir, fileName);

            if (item.HasConfig)
            {
                var configName = Path.GetFileName(item.ConfigFilePath);
                item.ConfigFilePath = Path.Combine(newDir, configName);
            }

            StatusMessage = "Plugin_RenameSuccess".GetLocalized();
            _ = RefreshTrustAsync(item);
        }
        catch (Exception ex)
        {
            var lockedFile = FileLockHelper.FindLockedFileInDirectory(item.DirectoryPath);
            if (lockedFile != null)
            {
                StatusMessage = FileLockHelper.GetLockedFileMessage(lockedFile);
                NotifyPluginLockedFile(lockedFile);
                return;
            }

            StatusMessage = string.Format("Plugin_RenameFailed_Format".GetLocalized(), ex.Message);
        }
    }

    private void SortPlugins(string? sortType)
    {
        if (string.IsNullOrEmpty(sortType)) return;

        var sorted = sortType switch
        {
            "Name" => Plugins.OrderBy(x => x.DisplayName),
            "Size" => Plugins.OrderByDescending(x => x.FileSize),
            "Date" => Plugins.OrderByDescending(x => x.DateModified),
            "Status" => Plugins.OrderByDescending(x => x.IsEnabled),
            _ => Plugins.OrderBy(x => x.DisplayName)
        };

        var list = sorted.ToList();
        Plugins.Clear();
        foreach (var item in list) Plugins.Add(item);

        StatusMessage = "Plugin_ListSorted".GetLocalized();
    }

    private void OpenPluginFolder()
    {
        try
        {
            EnsureDirectoryExists();
            Process.Start(new ProcessStartInfo
            {
                FileName = _pluginsPath,
                UseShellExecute = true,
                Verb = "open"
            });
        }
        catch
        {
        }
    }

    private int _descriptionTranslationVersion;

    private void QueueDescriptionTranslation(IReadOnlyList<PluginItem> items)
    {
        var version = Interlocked.Increment(ref _descriptionTranslationVersion);
        if (items.Count == 0 || !PluginContentTranslationService.Instance.ShouldTranslate)
        {
            return;
        }

        _ = TranslateDescriptionsAsync(version, items);
    }

    private async Task TranslateDescriptionsAsync(int version, IReadOnlyList<PluginItem> items)
    {
        var translator = PluginContentTranslationService.Instance;

        try
        {
            foreach (var item in items)
            {
                if (version != Volatile.Read(ref _descriptionTranslationVersion))
                {
                    return;
                }

                var original = item.Description;
                if (string.IsNullOrWhiteSpace(original))
                {
                    continue;
                }

                var translated = await translator.TranslateAsync(original, original);
                if (version != Volatile.Read(ref _descriptionTranslationVersion))
                {
                    return;
                }

                if (string.Equals(translated, original, StringComparison.Ordinal))
                {
                    continue;
                }

                PluginContentTranslationService.RunOnUiThread(() => item.Description = translated);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginViewModel", $"[PluginVM] Description translation failed: {ex.Message}");
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
