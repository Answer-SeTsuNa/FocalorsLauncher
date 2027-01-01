/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Text.Json;
using System.Text.Json.Serialization;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class AchievementWindow
{
    private class UiafInfo
    {
        [JsonPropertyName("export_app")]
        public string ExportApp
        {
            get;
            set;
        } = "FufuLauncher";

        [JsonPropertyName("export_app_version")]
        public string ExportAppVersion
        {
            get;
            set;
        } = "1.0.0";

        [JsonPropertyName("uiaf_version")]
        public string UiafVersion
        {
            get;
            set;
        } = "v1.1";

        [JsonPropertyName("export_timestamp")]
        public long ExportTimestamp
        {
            get;
            set;
        }
    }

    private class UiafItem
    {
        [JsonPropertyName("id")]
        public int Id
        {
            get;
            set;
        }

        [JsonPropertyName("current")]
        public int Current
        {
            get;
            set;
        }

        [JsonPropertyName("status")]
        public int Status
        {
            get;
            set;
        }

        [JsonPropertyName("timestamp")]
        public long Timestamp
        {
            get;
            set;
        }
    }

    private class UiafData
    {
        [JsonPropertyName("info")]
        public UiafInfo Info
        {
            get;
            set;
        } = new();

        [JsonRequired]
        [JsonPropertyName("list")]
        public List<UiafItem> List
        {
            get;
            set;
        } = new();
    }

    private async void OnImportHelpClick(object sender, RoutedEventArgs e)
    {
        if (!_keepRunning || _isBatchProcessing || !_isDataLoaded) return;
        var dialog = new ContentDialog
        {
            Title = "AchievementWindow_ImportHelp".GetLocalized(),
            Content = "AchievementWindow_ImportOptions".GetLocalized(),
            PrimaryButtonText = "AchievementWindow_UIAFImport".GetLocalized(),
            SecondaryButtonText = "CSV / TXT",
            CloseButtonText = "CancelBtn".GetLocalized(),
            DefaultButton = ContentDialogButton.Primary,
            RequestedTheme = WindowTheme, XamlRoot = Content.XamlRoot
        };
        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary) OnUiafImportClick(sender, e);
        if (result == ContentDialogResult.Secondary) OnImportClick(sender, e);
    }

    private async void OnUiafImportClick(object sender, RoutedEventArgs e)
    {
        if (!_keepRunning || _isBatchProcessing || !_isDataLoaded) return;
        _isBatchProcessing = true;
        try
        {
            var path = await FilePickerService.PickOpenFileAsync(this,
                new[] { ("Common_JsonFile".GetLocalized(), new[] { ".json" }) },
                Windows.Storage.Pickers.PickerLocationId.Desktop,
                message => _ = ShowImportReadErrorAsync());
            if (!_keepRunning || string.IsNullOrEmpty(path)) return;

            ViewModel.StatusMessage = "AchievementWindow_ReadingUIAF".GetLocalized();
            UiafData? data;
            using (var input = File.OpenRead(path))
                data = await JsonSerializer.DeserializeAsync<UiafData>(input);
            if (!_keepRunning) return;
            if (data?.List is null || data.List.Any(item => item is null))
                throw new JsonException();

            await ShowBatchResultAsync(ImportUiafBatch(data));
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
            LocalDiagnostics.RecordAchievement($"UIAF 导入失败（{LocalDiagnostics.Identify(ex)}）");
            if (!_keepRunning) return;
            ViewModel.StatusMessage = "AchievementWindow_ImportFailed".GetLocalized();
            await ShowImportResultAsync(ViewModel.StatusMessage, (ex is JsonException
                ? "AchievementWindow_InvalidUiafFormat" : "AchievementWindow_CheckImportFile").GetLocalized());
        }
        finally
        {
            _isBatchProcessing = false;
        }
    }

    private int ApplyUiafData(UiafData uiafData) => ImportUiafBatch(uiafData).Changes.Count;

    private AchievementImportBatch ImportUiafBatch(UiafData uiafData)
    {
        var items = ImportItems();
        var batch = CreateImportBatch(items);
        foreach (var item in uiafData.List)
        {
            if (item is null || item.Status is < 0 or > 3) throw new JsonException();
            batch.Add(item.Id, new(Math.Max(item.Current, 0), 0, item.Status is 2 or 3, item.Timestamp));
        }
        CommitImport(items, batch);
        return batch;
    }

    private async void OnUiafExportClick(object sender, RoutedEventArgs e)
    {
        var path = await FilePickerService.PickSaveFileAsync(
            this,
            new[] { ("Common_JsonFile".GetLocalized(), new[] { ".json" }) },
            $"UIAF_Export_{DateTime.Now:yyyyMMdd_HHmmss}",
            Windows.Storage.Pickers.PickerLocationId.Desktop,
            msg => _ = ShowDialogAsync("ErrorTitle".GetLocalized(), msg));
        if (string.IsNullOrEmpty(path)) return;

        ViewModel.StatusMessage = "AchievementWindow_GeneratingUIAF".GetLocalized();

        try
        {
            long currentTimestamp = ((DateTimeOffset)DateTime.UtcNow).ToUnixTimeSeconds();

            var exportData = new UiafData
            {
                Info = new UiafInfo
                {
                    ExportApp = "FufuLauncher",
                    ExportAppVersion = $"{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version}",
                    UiafVersion = "v1.1",
                    ExportTimestamp = currentTimestamp
                },
                List = new List<UiafItem>()
            };

            foreach (var cat in ViewModel.Categories)
            {
                foreach (var item in cat.Achievements)
                {
                    if (item.IsGroup)
                    {
                        foreach (var child in item.Children)
                        {
                            var uiafItem = CreateUiafItem(child, currentTimestamp);
                            if (uiafItem != null)
                            {
                                exportData.List.Add(uiafItem);
                            }
                        }
                    }
                    else
                    {
                        var uiafItem = CreateUiafItem(item, currentTimestamp);
                        if (uiafItem != null)
                        {
                            exportData.List.Add(uiafItem);
                        }
                    }
                }
            }

            var options = new JsonSerializerOptions { WriteIndented = true };
            string jsonOutput = JsonSerializer.Serialize(exportData, options);

            await File.WriteAllTextAsync(path, jsonOutput);

            ViewModel.StatusMessage = "AchievementWindow_UIAFExportDone".GetLocalized();
            await ShowDialogAsync("AchievementWindow_ExportSuccess".GetLocalized(), "AchievementWindow_UiafExportSuccessMsg".GetLocalized());
        }
        catch (Exception ex)
        {
            await ShowDialogAsync("AchievementWindow_ExportFailed".GetLocalized(), string.Format("AchievementWindow_UiafExportError_Format".GetLocalized(), ex.Message));
        }
    }

    private UiafItem? CreateUiafItem(AchievementItem item, long defaultTimestamp)
    {
        int status = AchievementProgress.UiafStatus(item.IsCompleted);

        if (status == 1 && item.CurrentProgress == 0)
        {
            return null;
        }

        return new UiafItem
        {
            Id = item.Id,
            Current = item.CurrentProgress,
            Status = status,
            Timestamp = !item.IsCompleted ? 0 : item.CompletionTimestamp > 0 ? item.CompletionTimestamp : defaultTimestamp
        };
    }
}
