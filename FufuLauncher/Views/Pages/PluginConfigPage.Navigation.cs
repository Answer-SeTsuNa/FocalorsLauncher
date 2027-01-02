/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using FufuLauncher.Views.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.Storage;

namespace FufuLauncher.Views;

public sealed partial class PluginConfigPage
{
    private void UpdateBackButtonState()
    {
        BackButton.IsEnabled = _isActive && !_isNavigatingBack && Frame != null;
        TargetPicker.IsEnabled = BackButton.IsEnabled;
    }

    private bool IsCurrentPage(Frame frame)
    {
        return _isActive && IsLoaded && ReferenceEquals(frame.Content, this);
    }

    private void RestorePageInteraction()
    {
        EntranceStoryboard.Stop();
        ExitStoryboard.Stop();
        RootLayoutGrid.Opacity = 1;
        PageTranslation.Y = 0;
        RootLayoutGrid.IsHitTestVisible = true;
        UpdateBackButtonState();
    }

    private void OnExitStoryboardCompleted(object sender, object e)
    {
        _exitAnimationCompletion?.TrySetResult(true);
    }

    private async Task<bool> PlayExitAnimationAsync()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _exitAnimationCompletion = completion;
        try
        {
            var opacity = RootLayoutGrid.Opacity;
            var offset = PageTranslation.Y;
            EntranceStoryboard.Stop();
            ExitStoryboard.Stop();
            RootLayoutGrid.Opacity = opacity;
            PageTranslation.Y = offset;
            RootLayoutGrid.IsHitTestVisible = false;
            ExitStoryboard.Begin();
            return await completion.Task.WaitAsync(ExitAnimationTimeout);
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginConfigPage.Navigation", $"[PluginConfig] Exit animation interrupted: {ex}");
            return _isActive && IsLoaded;
        }
        finally
        {
            if (ReferenceEquals(_exitAnimationCompletion, completion))
            {
                _exitAnimationCompletion = null;
            }
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _isActive = true;
        UpdateBackButtonState();

        if (e.Parameter is PluginItem item)
        {
            _pluginItem = item;
            TargetPicker.SetTarget(Path.GetFileName(item.DirectoryPath), item.DisplayName);
            UpdatePluginHeader();
        }

        PluginContentTranslationService.Instance.EnabledChanged -= OnContentTranslationSettingChanged;
        PluginContentTranslationService.Instance.EnabledChanged += OnContentTranslationSettingChanged;

        await LoadConfigAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _isActive = false;
        StopGamepadWatcher();
        UpdateBackButtonState();
        _exitAnimationCompletion?.TrySetResult(false);
        PluginContentTranslationService.Instance.EnabledChanged -= OnContentTranslationSettingChanged;
        CancelContentTranslation();
        _loadCancellation?.Cancel();
        _autoSaveTimer.Stop();
        _ = SavePendingChangesAsync();
        base.OnNavigatedFrom(e);
    }

    private async void OnBackClick(object sender, RoutedEventArgs e) => await LeaveConfigAsync(null);

    private async void OnTargetSelected(object? sender, PluginItem item) => await LeaveConfigAsync(item);

    private async Task LeaveConfigAsync(PluginItem? target)
    {
        var frame = Frame;
        if (_isNavigatingBack || frame == null || !IsCurrentPage(frame))
        {
            return;
        }

        _isNavigatingBack = true;
        BackButton.Focus(FocusState.Programmatic);
        UpdateBackButtonState();
        try
        {
            if (!await SavePendingChangesAsync() || !IsCurrentPage(frame))
            {
                return;
            }

            if (!await PlayExitAnimationAsync() || !IsCurrentPage(frame))
            {
                return;
            }

            var transition = new SuppressNavigationTransitionInfo();
            var dedicated = target != null && Path.GetFileName(target.DirectoryPath)
                .Equals(PluginTargetPicker.ActiveFolder, StringComparison.OrdinalIgnoreCase);
            if (frame.CanGoBack && (target == null ||
                (dedicated && frame.BackStack[^1].SourcePageType == typeof(PluginSettingsPage))))
            {
                frame.GoBack(transition);
            }
            else
            {
                // Keep CurrentSourcePageType in sync with the sidebar, but don't stack sibling editors.
                var destination = target == null ? typeof(PluginPage)
                    : dedicated ? typeof(PluginSettingsPage) : typeof(PluginConfigPage);
                if (!frame.Navigate(destination, target, transition)) return;
                while (frame.BackStack.Count > 0 && frame.BackStack[^1].SourcePageType == typeof(PluginConfigPage))
                    frame.BackStack.RemoveAt(frame.BackStack.Count - 1);
            }
            PluginPage.SyncPluginNavigation(frame);
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginConfigPage.Navigation", $"[PluginConfig] Back navigation failed: {ex}");
            if (IsCurrentPage(frame))
            {
                ShowError("GameAnnouncement_Back".GetLocalized(), ex.Message, () => LeaveConfigAsync(target));
            }
        }
        finally
        {
            _isNavigatingBack = false;
            if (IsCurrentPage(frame))
            {
                RestorePageInteraction();
            }

            UpdateBackButtonState();
        }
    }

    private async void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        await OpenPluginFolderAsync();
    }

    private async Task OpenPluginFolderAsync()
    {
        if (_pluginItem == null)
        {
            return;
        }

        try
        {
            var folder = await StorageFolder.GetFolderFromPathAsync(_pluginItem.DirectoryPath);
            await Windows.System.Launcher.LaunchFolderAsync(folder);
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginConfigPage.Navigation", $"[PluginConfig] Open folder failed: {ex}");
            if (_isActive)
            {
                ShowError("OpenFolderLabel".GetLocalized(), ex.Message, OpenPluginFolderAsync);
            }
        }
    }
}