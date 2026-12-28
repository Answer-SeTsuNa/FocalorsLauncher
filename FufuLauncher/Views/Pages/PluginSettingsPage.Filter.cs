using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FufuLauncher.Views;

public sealed partial class PluginSettingsPage
{
    private bool _updatingFilters;
    private bool _arrangeQueued;

    private void OnSettingsGridSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.NewSize.Width != e.PreviousSize.Width) ArrangeSettings();
    }

    private void ArrangeSettings()
    {
        _arrangeQueued = false;
        if (SettingsGrid.ActualWidth <= 0) return;
        var (columns, slotWidth) = PluginSettingLayout.Measure(SettingsGrid.ActualWidth);
        foreach (var group in ViewModel.SettingGroups)
            group.Arrange(columns, slotWidth);
    }

    private void InitializeFilterBar()
    {
        foreach (var title in new[] { "全部", "帧率", "画面", "镜头", "界面", "快捷操作", "奖励" })
            AddFilterCategory(title);
        CategoryTabs.SelectedItem = CategoryTabs.Items[0];
        CompactCategory.SelectedIndex = 0;

        CategoryTabs.SelectionChanged += (sender, _) =>
        {
            if (sender.SelectedItem != null) ApplyFilters(sender.Items.IndexOf(sender.SelectedItem));
        };
        CompactCategory.SelectionChanged += (_, _) => ApplyFilters(CompactCategory.SelectedIndex);
        SettingsSearchBox.TextChanged += (_, _) => ApplyFilters(CompactCategory.SelectedIndex);
        OnlyEnabledCheck.Checked += (_, _) => ApplyFilters(CompactCategory.SelectedIndex);
        OnlyEnabledCheck.Unchecked += (_, _) => ApplyFilters(CompactCategory.SelectedIndex);
    }

    private void AddFilterCategory(string title)
    {
        CategoryTabs.Items.Add(new SelectorBarItem { Text = title });
        CompactCategory.Items.Add(title);
    }

    private void SyncFilterCategories()
    {
        var hasOther = ViewModel.Settings.Concat(ViewModel.PinnedSettings)
            .Any(item => PluginSettingFilter.CategoryOf(item.SectionKey) == PluginSettingCategory.Other);
        int other = (int)PluginSettingCategory.Other;
        if (hasOther && CategoryTabs.Items.Count == other) AddFilterCategory("其他");
        else if (!hasOther && CategoryTabs.Items.Count > other)
        {
            if (CompactCategory.SelectedIndex == other) ApplyFilters(0);
            CategoryTabs.Items.RemoveAt(other);
            CompactCategory.Items.RemoveAt(other);
        }
    }

    private void ApplyFilters(int index)
    {
        if (_updatingFilters || index < 0 || index >= CategoryTabs.Items.Count) return;
        _updatingFilters = true;
        try
        {
            CompactCategory.SelectedIndex = index;
            CategoryTabs.SelectedItem = CategoryTabs.Items[index];
            ResetSettingsSelection();
            ViewModel.SetFilter((PluginSettingCategory)index, SettingsSearchBox.Text ?? "",
                OnlyEnabledCheck.IsChecked == true);
            SettingsGrid.ChangeView(null, 0, null, true);
        }
        finally { _updatingFilters = false; }
    }

    private void OnClearFiltersClick(object sender, RoutedEventArgs e)
    {
        ClearSettingsFilter();
        SettingsSearchBox.Focus(FocusState.Keyboard);
    }

    private void ClearSettingsFilter()
    {
        _updatingFilters = true;
        try
        {
            SettingsSearchBox.Text = "";
            OnlyEnabledCheck.IsChecked = false;
        }
        finally { _updatingFilters = false; }
        ApplyFilters(0);
    }

    private void OnFindSetting(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (IsLoaded && ViewModel.IsSettingsInteractable)
            args.Handled = SettingsSearchBox.Focus(FocusState.Keyboard);
    }

    private void OnSettingToggleRebound(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        // A recycled WinUI switch can retain the previous thumb animation even when IsOn is correct.
        // Refresh only the recycled template after binding. Never toggle or write the underlying value.
        if (sender is not ToggleSwitch toggle || args.NewValue is not ViewModels.PluginSettingItem item ||
            VisualTreeHelper.GetChildrenCount(toggle) == 0) return;

        toggle.DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(toggle.DataContext, item) || toggle.IsOn != item.BoolValue) return;
            toggle.Template = null;
            toggle.ClearValue(Control.TemplateProperty);
            toggle.ApplyTemplate();
        });
    }

    private void OnSettingsViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var width = e.NewSize.Width;
        var compact = width < (CategoryTabs.Items.Count > 7 ? 1000 : 940);
        CategoryTabs.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        CompactCategory.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        SettingsSearchBox.Width = Math.Clamp(width - 300, 140, 280);
        ModeHint.Visibility = width < 720 ? Visibility.Collapsed : Visibility.Visible;
        PluginMetadata.Visibility = width < 1040 ? Visibility.Collapsed : Visibility.Visible;
        LaunchModeHint.Visibility = width < 820 ? Visibility.Collapsed : Visibility.Visible;
        PluginDescriptionText.Visibility = width < 680 ? Visibility.Collapsed : Visibility.Visible;
        PresetCombo.Width = Math.Clamp(width - 386, 124, 216);
        FilterCount.Visibility = width < 600 ? Visibility.Collapsed : Visibility.Visible;
    }
}
