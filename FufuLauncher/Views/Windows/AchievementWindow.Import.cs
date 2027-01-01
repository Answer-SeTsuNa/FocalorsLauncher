/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Net;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class AchievementWindow
{
    private async void StartLocalServer()
    {
        try
        {
            _listener = new HttpListener();
            _listener.Prefixes.Add(ApiEndpoints.AchievementImportListenerUrl);
            _listener.Start();

            await Task.Run(async () =>
            {
                while (_keepRunning)
                {
                    try
                    {
                        var context = await _listener.GetContextAsync();
                        _ = HandleIncomingFile(context).ContinueWith(t =>
                        {
                            if (t.IsFaulted)
                                DebugLog.Info("AchievementWindow.Import",
                                    $"Failed to handle request: {t.Exception?.InnerException?.Message}");
                        }, TaskContinuationOptions.OnlyOnFaulted);
                    }
                    catch
                    {
                        break;
                    }
                }
            });
        }
        catch (Exception ex)
        {
            DebugLog.Info("AchievementWindow.Import", "Failed to start port listener: " + ex.Message);
        }
    }

    private int _incomingPending;

    private async Task HandleIncomingFile(HttpListenerContext context)
    {
        if (context.Request.HttpMethod != "POST")
        {
            context.Response.StatusCode = 405;
            context.Response.Close();
            return;
        }

        if (!_keepRunning || _isBatchProcessing || Interlocked.Exchange(ref _incomingPending, 1) != 0)
        {
            context.Response.StatusCode = 503;
            context.Response.Close();
            return;
        }

        string? tempFile = null;
        bool queued = false;
        try
        {
            tempFile = Path.GetTempFileName();
            using (var input = context.Request.InputStream)
            using (var output = File.Create(tempFile))
                await input.CopyToAsync(output);

            queued = _keepRunning && DispatcherQueue.TryEnqueue(async () =>
            {
                try { await RunImportLogic(tempFile); }
                finally { FinishIncomingFile(tempFile); }
            });
            context.Response.StatusCode = queued ? 200 : 503;
            if (queued)
                await context.Response.OutputStream.WriteAsync("Import Started"u8.ToArray());
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
            context.Response.StatusCode = 500;
        }
        finally
        {
            if (!queued) FinishIncomingFile(tempFile);
            context.Response.Close();
        }
    }

    private void FinishIncomingFile(string? path)
    {
        try { if (path is not null) File.Delete(path); }
        catch (Exception ex) { LocalDiagnostics.Remember(ex); }
        finally { Interlocked.Exchange(ref _incomingPending, 0); }
    }

    private async void OnImportClick(object sender, RoutedEventArgs e)
    {
        if (!_keepRunning || _isBatchProcessing || !_isDataLoaded) return;
        try
        {
            var path = await FilePickerService.PickOpenFileAsync(
                this,
                new[] { ("AchievementWindow_CsvTextFilter".GetLocalized(), new[] { ".csv", ".txt" }) },
                Windows.Storage.Pickers.PickerLocationId.Desktop,
                message => _ = ShowImportReadErrorAsync());

            if (!string.IsNullOrEmpty(path)) await RunImportLogic(path);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
            LocalDiagnostics.RecordAchievement($"文件导入失败（{LocalDiagnostics.Identify(ex)}）");
            await ShowImportReadErrorAsync();
        }
    }

    private Task ShowImportReadErrorAsync() => ShowImportResultAsync(
        "AchievementWindow_ReadFailed".GetLocalized(), "AchievementWindow_CheckImportFile".GetLocalized());

    private async Task ShowImportResultAsync(string title, string message)
    {
        if (!_keepRunning) return;
        try
        {
            if (Content?.XamlRoot is not null)
                await ShowDialogAsync(title, message);
        }
        catch (Exception ex)
        {
            // The window may be closing, or another dialog may already occupy this XamlRoot.
            LocalDiagnostics.Remember(ex);
            if (_keepRunning) ViewModel.StatusMessage = message;
        }
    }

    private async Task RunImportLogic(string filePath)
    {
        if (!_keepRunning || _isBatchProcessing || !_isDataLoaded) return;
        _isBatchProcessing = true;
        try
        {
            var root = Content?.XamlRoot;
            if (root is null) return;
            var progressBar = new ProgressBar
                { IsIndeterminate = true, Height = 10, Margin = new Thickness(0, 15, 0, 5) };
            var statusText = new TextBlock
                { Text = "AchievementWindow_PreparingRead".GetLocalized(), FontSize = 13, Opacity = 0.8 };
            var stackPanel = new StackPanel { MaxWidth = 380, Spacing = 5 };
            stackPanel.Children.Add(statusText);
            stackPanel.Children.Add(progressBar);
            var dialog = new ContentDialog
            {
                Title = "AchievementWindow_Importing".GetLocalized(),
                Content = stackPanel,
                RequestedTheme = WindowTheme, XamlRoot = root
            };

            var items = ImportItems();
            var batch = CreateImportBatch(items);
            var active = dialog.ShowAsync();
            try
            {
                await Task.Run(() =>
                {
                    using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    batch.ReadDelimited(stream);
                });
                if (!_keepRunning) return;
                if (batch.Changes.Count > 0)
                {
                    statusText.Text = "AchievementWindow_ApplyingChanges".GetLocalized();
                    CommitImport(items, batch);
                }
            }
            finally
            {
                // Do not open the result dialog until WinUI has released this XamlRoot.
                if (_keepRunning) dialog.Hide();
                await active;
            }

            if (!_keepRunning) return;
            await ShowBatchResultAsync(batch);
        }
        catch (Exception ex)
        {
            LocalDiagnostics.Remember(ex);
            LocalDiagnostics.RecordAchievement($"文件导入失败（{LocalDiagnostics.Identify(ex)}）");
            await ShowImportReadErrorAsync();
        }
        finally
        {
            _isBatchProcessing = false;
        }
    }

    private async Task ShowBatchResultAsync(AchievementImportBatch batch)
    {
        LocalDiagnostics.RecordAchievement($"文件读取 {batch.Scanned}，写入 {batch.Changes.Count}，未识别 {batch.Failed}");
        if (batch.Scanned == 0)
        {
            ViewModel.StatusMessage = "AchievementWindow_EmptyFile".GetLocalized();
            await ShowImportResultAsync("AchievementWindow_EmptyFile".GetLocalized(),
                "AchievementWindow_EmptyContent".GetLocalized());
            return;
        }

        ViewModel.StatusMessage = batch.Failed == batch.Scanned
            ? "AchievementWindow_NoRecognizedRows".GetLocalized()
            : batch.Changes.Count == 0
            ? "AchievementWindow_ImportNoChanges".GetLocalized()
            : string.Format("AchievementWindow_ImportSynced_Format".GetLocalized(), batch.Changes.Count);
        string message = string.Format("AchievementWindow_ImportStats_Format".GetLocalized(),
            batch.Scanned, batch.Skipped, batch.Changes.Count, batch.Existing, batch.Failed);
        if (batch.UnknownIds.Count != 0)
            message += "\n\n" + "AchievementWindow_ImportPartialUnrecognizedHeader".GetLocalized() + "\n" +
                string.Join("\n", batch.UnknownIds.Select(id => string.Format(
                    "AchievementWindow_IdNotFoundInDb_Format".GetLocalized(), id)));
        if (batch.Failed > 0) message += "\n\n" + "AchievementWindow_KeepOriginal".GetLocalized();
        await ShowImportResultAsync(ViewModel.StatusMessage, message);
    }

    private Dictionary<int, AchievementItem> ImportItems()
    {
        if (!_isDataLoaded) throw new InvalidOperationException();
        var items = new Dictionary<int, AchievementItem>();
        foreach (var item in _itemUids.Keys)
            items[item.Id] = item;
        return items;
    }

    private static AchievementImportBatch CreateImportBatch(Dictionary<int, AchievementItem> items) =>
        new(items.ToDictionary(pair => pair.Key, pair => new AchievementProgress(
                pair.Value.CurrentProgress, pair.Value.MaxProgress, pair.Value.IsCompleted,
                pair.Value.CompletionTimestamp)), DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private void CommitImport(Dictionary<int, AchievementItem> items, AchievementImportBatch batch)
    {
        if (batch.Changes.Count == 0) return;
        // Persist a single batch before showing any progress change. A locked database
        // must not produce a false success message or a partial in-memory import.
        var changes = batch.Changes.ToDictionary(pair => _itemUids[items[pair.Key]],
            pair => (pair.Value.Completed, pair.Value.Current, pair.Value.Max, pair.Value.Timestamp));
        _achievementRepo.UpdateAchievementsBatch(changes);
        foreach (var (id, next) in batch.Changes)
        {
            var item = items[id];
            item.CurrentProgress = next.Current;
            item.MaxProgress = next.Max;
            item.IsCompleted = next.Completed;
            item.CompletionTimestamp = next.Timestamp;
        }

        foreach (var category in ViewModel.Categories)
        {
            foreach (var item in category.Achievements)
                if (item.IsGroup) item.RefreshGroupStatus();
            category.RefreshProgress();
        }
        CalculateGlobalStats();
        ApplyFilters();
    }
}
