/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;
using FufuLauncher.Services;
using FufuLauncher.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;
using Windows.Storage.Pickers;

namespace FufuLauncher.Views;

public sealed partial class PluginSettingsPage
{
    private bool _presetActionActive;
    private static readonly (string Label, string[] Extensions)[] PresetFileTypes =
        [("芙卡洛斯主插件预设", [".json"])];

    private bool IsCurrentPreset(PresetModel preset) =>
        IsLoaded && ViewModel.CanManagePresets && ReferenceEquals(preset, ViewModel.CurrentPreset);

    private async Task RunPresetActionAsync(Func<PresetModel, Task> action)
    {
        if (_presetActionActive || !IsLoaded || !ViewModel.CanManagePresets) return;
        _presetActionActive = true;
        try { await action(ViewModel.CurrentPreset); }
        catch (Exception ex)
        {
            DebugLog.Info("PluginSettingsPage", $"Preset action failed: {ex.GetType().Name}");
            var invalid = ex is InvalidDataException or System.Text.Json.JsonException or FormatException
                or InvalidOperationException or OverflowException;
            PresetMessage(invalid ? "无法使用这份预设" : "无法读写预设",
                invalid ? "请检查设置值，或选择由本地版导出的主插件预设文件。" :
                    "请选择可读写的文件夹，并确认文件没有被其他程序占用。", NotificationType.Error);
        }
        finally
        {
            _presetActionActive = false;
            if (IsLoaded && ViewModel.CanManagePresets) PresetCombo.SelectedItem = ViewModel.CurrentPreset;
        }
    }

    private static void PresetMessage(string title, string message, NotificationType type = NotificationType.Success) =>
        WeakReferenceMessenger.Default.Send(new NotificationMessage(title, message, type,
            type == NotificationType.Success ? 3000 : 6000));

    private async void OnPresetSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PresetCombo?.SelectedItem is not PresetModel target || target == ViewModel.CurrentPreset ||
            !ViewModel.CanManagePresets || _presetActionActive) return;
        await RunPresetActionAsync(async previous =>
        {
            if (target.IsLocked)
            {
                var dialog = new ContentDialog
                {
                    Title = "Preset_Locked_Title".GetLocalized(),
                    Content = string.Format("Preset_Locked_Content_Format".GetLocalized(), ViewModel.GetPresetLockReason(target)),
                    PrimaryButtonText = "Preset_Locked_Continue".GetLocalized(),
                    CloseButtonText = "CancelBtn".GetLocalized(),
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = XamlRoot
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsCurrentPreset(previous)) return;
                ViewModel.ForceUnlockAndSwitchPreset(target);
            }
            else ViewModel.SwitchPreset(target);
        });
    }

    private async Task<string?> RequestPresetNameAsync(string title, string initialName, string hint,
        string confirm, PresetModel? rename = null)
    {
        var input = new TextBox
        {
            Text = initialName, MaxLength = PluginPresetFile.MaxNameLength,
            PlaceholderText = "Preset_Create_Placeholder".GetLocalized(), AcceptsReturn = false
        };
        AutomationProperties.SetName(input, "预设名称");
        var warning = new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed,
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"]
        };
        var panel = new StackPanel { Spacing = 10, MinWidth = 300 };
        panel.Children.Add(new TextBlock { Text = hint, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(input);
        panel.Children.Add(warning);
        var dialog = new ContentDialog
        {
            Title = title, Content = panel, PrimaryButtonText = confirm, CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot
        };

        void Validate()
        {
            var name = input.Text.Trim();
            warning.Text = !PluginPresetFile.IsValidName(name) ? "请输入有效的预设名称。" :
                ViewModel.NameInUse(name, rename) ? "这个名称已在使用，请换一个名称。" : "";
            dialog.IsPrimaryButtonEnabled = warning.Text.Length == 0;
            warning.Visibility = dialog.IsPrimaryButtonEnabled ? Visibility.Collapsed : Visibility.Visible;
        }

        input.TextChanged += (_, _) => Validate();
        dialog.Opened += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        Validate();
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? input.Text.Trim() : null;
    }

    private async void OnCreateNewPresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var name = await RequestPresetNameAsync("新建预设", ViewModel.SuggestPresetName("新预设"),
                $"复制「{current.Name}」的全部设置，并切换到新预设。", "新建并切换");
            if (name != null && IsCurrentPreset(current)) ViewModel.CopyCurrentPreset(name);
        });

    private async void OnRenamePresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var name = await RequestPresetNameAsync("重命名预设", current.Name,
                "重命名会保留当前设置和首页置顶状态。", "保存", current);
            if (name != null && IsCurrentPreset(current)) ViewModel.RenamePreset(current, name);
        });

    private async void OnDeletePresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var next = ViewModel.AvailablePresets.FirstOrDefault(p => p != current && !p.IsLocked);
            if (next == null)
            {
                PresetMessage("请保留一个可用的预设", "可以先新建另一个预设，或恢复本地默认值。",
                    NotificationType.Warning);
                return;
            }
            var dialog = new ContentDialog
            {
                Title = $"删除「{current.Name}」？",
                Content = $"删除前会自动备份，随后切换到「{next.Name}」。",
                PrimaryButtonText = "删除", CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && IsCurrentPreset(current))
                ViewModel.DeleteCurrentPreset(next);
        });

    private async void OnBackupPresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(current =>
        {
            ViewModel.BackupCurrentPreset();
            PresetMessage("已备份当前预设", "可在「预设管理」中选择「从备份恢复」。");
            return Task.CompletedTask;
        });

    private async void OnRestoreBackupClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var entries = await Task.Run(ViewModel.ListBackups);
            if (!IsCurrentPreset(current)) return;
            if (entries.Count == 0)
            {
                PresetMessage("暂无可用备份", "选择「备份当前预设」后，可在这里恢复。", NotificationType.Information);
                return;
            }
            var list = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 300,
                ItemsSource = entries.Select(entry => entry.Label).ToArray(), SelectedIndex = 0
            };
            AutomationProperties.SetName(list, "选择备份");
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock
            {
                Text = "选择要恢复的备份。恢复后将切换到新预设，已有预设会保留。", TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(list);
            var dialog = new ContentDialog
            {
                Title = "从备份恢复", Content = panel, PrimaryButtonText = "恢复为新预设",
                CloseButtonText = "取消", DefaultButton = ContentDialogButton.Primary, XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || !IsCurrentPreset(current) ||
                list.SelectedIndex < 0) return;
            var data = ViewModel.ReadImport(entries[list.SelectedIndex].Path);
            ViewModel.ImportPreset(ViewModel.SuggestPresetName(data.Name), data);
        });

    private static void PickerError(string _) => PresetMessage("未能打开文件选择器",
        "请关闭其他文件选择窗口后重试。", NotificationType.Error);

    private async void OnImportPresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var path = await FilePickerService.PickOpenFileAsync(App.MainWindow, PresetFileTypes,
                PickerLocationId.DocumentsLibrary, PickerError);
            if (string.IsNullOrEmpty(path) || !IsCurrentPreset(current)) return;
            var imported = ViewModel.ReadImport(path);
            var hint = $"已读取 {imported.ImportedCount} 项设置。导入后将切换到新预设，已有预设会保留。";
            if (imported.ImportedCount < imported.Settings.Count) hint += "缺少的设置将使用本地默认值。";
            var name = await RequestPresetNameAsync("导入预设", ViewModel.SuggestPresetName(imported.Name),
                hint, "导入并切换");
            if (name != null && IsCurrentPreset(current)) ViewModel.ImportPreset(name, imported);
        });

    private async void OnExportPresetClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var path = await FilePickerService.PickSaveFileAsync(App.MainWindow, PresetFileTypes,
                $"主插件预设-{DateTime.Now:yyyyMMdd-HHmmss}.json", PickerLocationId.DocumentsLibrary, PickerError);
            if (string.IsNullOrEmpty(path) || !IsCurrentPreset(current)) return;
            ViewModel.ExportCurrentPreset(path);
            PresetMessage("已导出当前预设", "文件包含预设名称和全部公开设置值，分享前请检查自定义窗口标题。");
        });

    private async void OnResetAllPresetsClick(object sender, RoutedEventArgs e) =>
        await RunPresetActionAsync(async current =>
        {
            var dialog = new ContentDialog
            {
                Title = "恢复本地默认值",
                Content = "先备份当前预设，再用本地默认设置创建并切换到新预设。已有预设会保留。",
                PrimaryButtonText = "恢复", CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close, XamlRoot = XamlRoot
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary && IsCurrentPreset(current))
                ViewModel.RestoreLocalDefaults();
        });
}
