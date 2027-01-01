/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;
using FufuLauncher.Models;
using FufuLauncher.Services;

namespace FufuLauncher.ViewModels;

public partial class GachaAnalysisViewModel
{
    #region UIGF Import & Export

    [RelayCommand]
    private async Task ExportUigfAsync(string version)
    {
        if (string.IsNullOrEmpty(version)) version = "v4.2";

        try
        {
            var allLogs = _cachedCharacterLogs
                .Concat(_cachedWeaponLogs)
                .Concat(_cachedChronicledLogs)
                .Concat(_cachedNoviceLogs)
                .Concat(_cachedStandardLogs)
                .Concat(_unclassifiedLogs)
                .ToList();

            if (allLogs.Count == 0)
            {
                OnErrorAction?.Invoke("Gacha_NoDataToExport".GetLocalized());
                return;
            }

            var uid = _currentUid;
            if (string.IsNullOrEmpty(uid)) uid = "unknown";

            object finalObj;

            if (version.StartsWith("v4"))
            {
                var hk4eObj = new
                {
                    uid = uid,
                    timezone = 8,
                    lang = "zh-cn",
                    list = allLogs.Select(log => new
                    {
                        uigf_gacha_type = GameToUigfGachaType(log.GachaType),
                        gacha_type = log.GachaType,
                        item_id = log.ItemId ?? "",
                        count = log.Count ?? "1",
                        time = log.Time ?? "",
                        name = log.Name ?? "",
                        item_type = log.ItemType ?? "",
                        rank_type = log.RankType ?? "",
                        id = log.Id ?? ""
                    }).ToList()
                };

                var infoObj = new
                {
                    export_timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    export_app = "FufuLauncher",
                    export_app_version = $"{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version}",
                    version = version
                };

                if (version == "v4.2")
                {
                    finalObj = new
                    {
                        hkrpg = Array.Empty<object>(),
                        hk4e_ugc = Array.Empty<object>(),
                        info = infoObj,
                        hk4e = new[] { hk4eObj }
                    };
                }
                else
                {
                    finalObj = new
                    {
                        info = infoObj,
                        hk4e = new[] { hk4eObj }
                    };
                }
            }
            else
            {
                var exportTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                finalObj = new
                {
                    info = new
                    {
                        uid = uid,
                        lang = "zh-cn",
                        export_time = exportTime,
                        export_app = "FufuLauncher",
                        export_app_version = $"{System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version}",
                        uigf_version = version,
                        export_timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                    },
                    list = allLogs.Select(log => new
                    {
                        uigf_gacha_type = GameToUigfGachaType(log.GachaType),
                        gacha_type = log.GachaType,
                        item_id = log.ItemId ?? "",
                        count = log.Count ?? "1",
                        time = log.Time ?? "",
                        name = log.Name ?? "",
                        item_type = log.ItemType ?? "",
                        rank_type = log.RankType ?? "",
                        id = log.Id ?? ""
                    }).ToList()
                };
            }

            var json = JsonSerializer.Serialize(finalObj, new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

            var path = await FilePickerService.PickSaveFileAsync(
                GetWindow?.Invoke(),
                new[] { ("Common_JsonFile".GetLocalized(), new[] { ".json" }) },
                $"UIGF_{version.Replace(".", "")}_{uid}_{DateTimeOffset.UtcNow:yyyyMMdd}",
                Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                msg => OnErrorAction?.Invoke(msg));
            if (string.IsNullOrEmpty(path)) return;

            await File.WriteAllTextAsync(path, json);
            WeakReferenceMessenger.Default.Send(new NotificationMessage("Common_ExportSuccess".GetLocalized(),
                string.Format("Gacha_ExportSuccessDetail_Format".GetLocalized(), allLogs.Count, Path.GetFileName(path),
                    version), NotificationType.Success, 3000));
        }
        catch (Exception ex)
        {
            DebugLog.Info("GachaAnalysisViewModel.Uigf", $"[Gacha] Export failed: {ex}");
            CrawlerStatus = string.Format("Gacha_ExportFailed_Format".GetLocalized(), ex.Message);
            OnErrorAction?.Invoke(CrawlerStatus);
        }
    }

    [RelayCommand]
    private async Task ImportUigfAsync()
    {
        if (IsFetching || IsScraping) return;
        try
        {
            var path = await FilePickerService.PickOpenFileAsync(
                GetWindow?.Invoke(),
                new[] { ("Common_JsonFile".GetLocalized(), new[] { ".json" }) },
                Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
                msg => OnErrorAction?.Invoke(msg));
            if (!string.IsNullOrEmpty(path)) await ImportUigfFileAsync(path);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.RecordWishes($"文件选择失败（{LocalDiagnostics.Identify(ex)}）");
            OnErrorAction?.Invoke("Gacha_InvalidFile".GetLocalized());
        }
    }

    private async Task ImportUigfFileAsync(string path)
    {
        if (IsFetching || IsScraping) return;
        var saved = false;
        var writing = false;
        try
        {
            IsFetching = true;
            CrawlerStatus = "Gacha_ReadingUigf".GetLocalized();

            var rows = await Task.Run(() =>
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                return UigfImport.Read(doc.RootElement);
            });
            if (rows.Count == 0)
            {
                LocalDiagnostics.RecordWishes("文件中没有祈愿记录");
                CrawlerStatus = "Gacha_NoRecordsInFile".GetLocalized();
                OnErrorAction?.Invoke(CrawlerStatus);
                return;
            }

            var groups = rows.GroupBy(x => x.Uid).ToDictionary(g => g.Key, g => g.Count());
            if (groups.Count > 1)
            {
                // null cancels, an empty selection explicitly imports all roles.
                var choice = ChooseImportRoleAsync == null ? null : await ChooseImportRoleAsync(groups);
                if (choice == null)
                {
                    CrawlerStatus = "Gacha_ImportCancelledExistingUnchanged".GetLocalized();
                    return;
                }
                if (choice.Length > 0)
                {
                    if (!groups.ContainsKey(choice)) throw new InvalidDataException();
                    rows.RemoveAll(x => x.Uid != choice);
                }
            }
            else if (!string.IsNullOrEmpty(_currentUid) && _currentUid != rows[0].Uid &&
                     (OnUidMismatchAsync == null || !await OnUidMismatchAsync(_currentUid, rows[0].Uid)))
            {
                CrawlerStatus = "Gacha_ImportCancelledExistingUnchanged".GetLocalized();
                return;
            }

            CrawlerStatus = string.Format("Gacha_ImportingProgress_Format".GetLocalized(), rows.Count);
            writing = true;
            var added = await Task.Run(() => _metadataRepo.ImportGachaLogs(rows));
            saved = true;
            LocalDiagnostics.RecordWishes($"新增 {added.Count}，重复 {rows.Count - added.Count}");

            // Switch the visible archive only once the database transaction has committed.
            var displayUid = rows.Any(x => x.Uid == _currentUid) ? _currentUid : rows[0].Uid;
            _archiveSelectionOverride = true;
            _uidBeforeAddNew = "";
            _currentUid = displayUid;
            if (!LoadGachaLogsFromDb(displayUid) || CachedWishCount == 0)
            {
                ++_refreshVersion;
                HasGachaData = false;
                ClearCollections();
                throw new IOException();
            }

            HasGachaData = true;
            EnrichAndPersistCachedLogs(deferRefresh: true);
            RefreshKnownUids();
            RefreshUIFromCache();
            _ = _localSettingsService.SaveSettingAsync(LastSelectedUidKey, displayUid);

            var counts = added.GroupBy(x => x.Uid).ToDictionary(g => g.Key, g => g.Count());
            var summary = string.Join(Environment.NewLine, rows.GroupBy(x => x.Uid).Select(group =>
            {
                int count = counts.GetValueOrDefault(group.Key);
                return string.Format("Gacha_ImportedRole_Format".GetLocalized(), group.Key, count, group.Count() - count);
            }));
            int unknown = rows.Count(x => !UigfImport.KnownPool(x.GachaType));
            if (unknown > 0) summary += Environment.NewLine + string.Format("Gacha_Unclassified_Format".GetLocalized(), unknown);
            CrawlerStatus = string.Format("Gacha_ImportedCount_Format".GetLocalized(), added.Count, rows.Count - added.Count);
            var needsMetadata = RequestMetadataScrapeAction != null &&
                (_savedMetadata.Count == 0 || _cachedCharacterLogs.Concat(_cachedWeaponLogs)
                    .Concat(_cachedChronicledLogs).Concat(_cachedStandardLogs).Concat(_cachedNoviceLogs)
                    .Any(x => string.IsNullOrEmpty(x.Name) || string.IsNullOrEmpty(x.RankType)));
            if ((groups.Count > 1 || unknown > 0 || needsMetadata) && OnShowConfirmDialogAsync != null)
                await OnShowConfirmDialogAsync(CrawlerStatus, summary, "Common_GotIt".GetLocalized());

            if (needsMetadata && RequestMetadataScrapeAction != null)
            {
                IsScraping = true;
                RequestMetadataScrapeAction.Invoke();
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("GachaAnalysisViewModel.Uigf", $"[Gacha] Import failed: {ex.GetType().Name}");
            LocalDiagnostics.RecordWishes(saved ? "已写入，显示失败" :
                !writing ? "文件读取或格式错误" : ex is InvalidDataException ? "记录编号冲突" : "数据库写入失败");
            IsScraping = false;
            CrawlerStatus = (saved ? "Gacha_RefreshFailed" :
                ex is InvalidDataException && writing ? "Gacha_Conflict" :
                writing ? "Gacha_SaveFailed" :
                ex is NotSupportedException ? "Gacha_UnrecognizedUigfVersion" :
                "Gacha_InvalidFile").GetLocalized();
            OnErrorAction?.Invoke(CrawlerStatus);
        }
        finally
        {
            if (!IsScraping) IsFetching = false;
        }
    }

    #endregion
}