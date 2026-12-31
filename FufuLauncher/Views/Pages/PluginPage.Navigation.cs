/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Models;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FufuLauncher.Views;

public sealed partial class PluginPage
{
    #region 插件配置导航

    private bool _isConfigNavigating;

    private async void OnConfigClick(object sender, RoutedEventArgs e)
    {
        if (_isConfigNavigating || sender is not Button { Tag: PluginItem item } || !item.HasConfig)
        {
            return;
        }

        var frame = Frame;
        if (frame == null || !ReferenceEquals(frame.Content, this))
        {
            return;
        }

        _isConfigNavigating = true;
        try
        {
            var folderName = new DirectoryInfo(item.DirectoryPath).Name;
            var hasDedicatedSettings = folderName.Equals(LightweightPluginService.MainPluginFolderName,
                                           StringComparison.OrdinalIgnoreCase);
            var pageType = hasDedicatedSettings ? typeof(PluginSettingsPage) : typeof(PluginConfigPage);

            ExitStoryboard.Begin();
            await Task.Delay(300);
            if (!ReferenceEquals(frame.Content, this))
            {
                return;
            }

            if (!frame.Navigate(pageType, item,
                    new Microsoft.UI.Xaml.Media.Animation.SuppressNavigationTransitionInfo()))
            {
                ExitStoryboard.Stop();
                EntranceStoryboard.Begin();
                return;
            }

            if (hasDedicatedSettings)
            {
                SyncPluginNavigation(frame);
            }
        }
        finally
        {
            _isConfigNavigating = false;
        }
    }

    // Sync the sidebar only after the frame has moved, so SelectionChanged won't navigate twice.
    internal static void SyncPluginNavigation(Frame frame)
    {
        var tag = frame.Content switch
        {
            PluginSettingsPage => "FufuLauncher.ViewModels.PluginSettingsViewModel",
            PluginPage => "FufuLauncher.ViewModels.PluginViewModel",
            _ => null
        };
        if (tag == null || FindParentNavigationView(frame) is not { } navView) return;

        var item = navView.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag as string == tag && i.Visibility == Visibility.Visible);
        if (item != null) navView.SelectedItem = item;
    }

    private static NavigationView? FindParentNavigationView(DependencyObject child)
    {
        DependencyObject parentObject = VisualTreeHelper.GetParent(child);
        if (parentObject == null) return null;

        if (parentObject is NavigationView parent) return parent;

        return FindParentNavigationView(parentObject);
    }

    #endregion
}
