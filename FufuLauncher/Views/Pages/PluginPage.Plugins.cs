/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using FufuLauncher.Views.Dialogs;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views;

public sealed partial class PluginPage
{
    #region 插件列表操作

    private async void OnPluginToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { Tag: PluginItem item } toggleSwitch ||
            !toggleSwitch.IsLoaded || toggleSwitch.IsOn == PluginSwitch.GetEnabled(toggleSwitch) ||
            !ReferenceEquals(toggleSwitch.DataContext, item) || toggleSwitch.IsOn == item.IsEnabled) return;

        // Keep the switch on the real file state until a requested change succeeds.
        var enable = toggleSwitch.IsOn;
        toggleSwitch.IsOn = item.IsEnabled;
        if (!item.CanManagePlugin || !ViewModel.Plugins.Contains(item)) return;
        if (!enable)
        {
            ViewModel.TogglePlugin(item);
            await ViewModel.RefreshTrustAsync(item);
            return;
        }
        await ReviewTrustAsync(item, enable: true);
    }

    private async void OnPluginTrustClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PluginItem item }) await ReviewTrustAsync(item, enable: false);
    }

    private bool _reviewingTrust;

    private async Task ReviewTrustAsync(PluginItem item, bool enable)
    {
        var path = item.FullPath;
        bool Current() => IsLoaded && XamlRoot != null && item.FullPath == path && ViewModel.Plugins.Contains(item);
        if (_reviewingTrust || !Current() || !item.CanManagePlugin) return;

        var revoke = !enable && item.TrustInfo?.State == PluginTrustState.Trusted;
        _reviewingTrust = true;
        item.SetTrust(null, checking: true);
        try
        {
            if (enable &&
                LightweightPluginService.IsMainPluginPackage(Path.GetFileName(item.DirectoryPath), item.FileName) &&
                App.GetService<ConstraintService>().IsRestricted)
            {
                await ShowConstraintBlockedDialogAsync();
                return;
            }

            var info = await Task.Run(() => PluginTrustService.Current.Inspect(path));
            if (!Current()) return;
            if (revoke)
            {
                if (info.State == PluginTrustState.Trusted &&
                    await PluginTrustDialog.RevokeAsync(XamlRoot, info, item.DisplayName) &&
                    Current())
                {
                    ViewModel.TogglePlugin(item, forceDisable: true);
                }
                return;
            }

            if (info.State is PluginTrustState.Untrusted or PluginTrustState.Changed)
            {
                if (!await PluginTrustDialog.ConfirmAsync(XamlRoot, info, item.DisplayName, item.Developer, enable))
                    return;
                if (enable) info = await Task.Run(() => PluginTrustService.Current.Inspect(path));
            }
            if (!Current()) return;
            if (enable && !item.IsEnabled)
            {
                ViewModel.TogglePlugin(item, info);
            }
            else if (info.State is PluginTrustState.Invalid or PluginTrustState.InvalidOfficial)
            {
                await PluginTrustDialog.ShowProblemAsync(XamlRoot, "无法启用此插件", info.Message);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginPage", $"Plugin review interrupted: {ex.GetType().Name}");
            ViewModel.StatusMessage = "未能完成插件核验。请刷新插件列表后重试。";
        }
        finally
        {
            _reviewingTrust = false;
            await ViewModel.RefreshTrustAsync(item);
        }
    }

    private async Task ShowConstraintBlockedDialogAsync()
    {
        var message = await App.GetService<ConstraintService>().GetBlockMessageAsync();

        var dialog = new ContentDialog
        {
            Title = "Constraint_BlockedTitle".GetLocalized(),
            Content = message,
            CloseButtonText = "GotItBtn".GetLocalized(),
            XamlRoot = XamlRoot
        };

        await dialog.ShowAsync();
    }

    private async void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.Tag is PluginItem { CanManagePlugin: true } pluginItem)
        {
            var currentFolderName = new DirectoryInfo(pluginItem.DirectoryPath).Name;

            var dialog = new ContentDialog
            {
                Title = "PluginPage_RenameFolderTitle".GetLocalized(),
                PrimaryButtonText = "OkBtn".GetLocalized(),
                CloseButtonText = "CancelBtn".GetLocalized(),
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = XamlRoot
            };

            var inputTextBox = new TextBox { Text = currentFolderName, AcceptsReturn = false };
            dialog.Content = inputTextBox;

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                var newName = inputTextBox.Text.Trim();
                if (!string.IsNullOrEmpty(newName) && newName != currentFolderName)
                {
                    ViewModel.PerformRename(pluginItem, newName);
                }
            }
        }
    }

    private void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuFlyoutItem item && item.Tag is PluginItem pluginItem)
        {
            if (ViewModel.DeletePluginCommand.CanExecute(pluginItem))
            {
                ViewModel.DeletePluginCommand.Execute(pluginItem);
            }
        }
    }

    #endregion
}
