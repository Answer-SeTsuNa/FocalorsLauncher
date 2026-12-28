using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;

namespace FufuLauncher.ViewModels;

public partial class PluginSettingsViewModel
{
    // Filtering is a view over the original objects. Saving and switching always use the whole preset.
    private readonly ObservableCollection<PluginSettingItem> _shownPinned = new();
    private readonly ObservableCollection<PluginSettingItem> _shownRegular = new();
    private readonly HashSet<PluginSettingItem> _observedSettings = new();
    private PluginSettingFilter _filter = new(PluginSettingCategory.All, "", false);
    private bool _refreshQueued;
    public int VisibleSettingCount => _shownPinned.Count + _shownRegular.Count;
    public string FilterSummary => _filter.IsActive
        ? $"显示 {VisibleSettingCount} / {Settings.Count + PinnedSettings.Count} 项"
        : $"共 {VisibleSettingCount} 项";
    public Visibility NoMatchesVisibility => IsConfigurationReady && !IsLoadingConfiguration &&
        _filter.IsActive && VisibleSettingCount == 0 ? Visibility.Visible : Visibility.Collapsed;

    internal void SetFilter(PluginSettingCategory category, string query, bool onlyEnabled)
    {
        _filter = new PluginSettingFilter(category, query, onlyEnabled);
        ClearSelection();
        RefreshFilteredSettings();
    }

    private void OnSourceSettingsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var item in _observedSettings.Where(item => !ContainsPluginSetting(item)).ToArray())
                StopObserving(item);
            (ReferenceEquals(sender, Settings) ? _shownRegular : _shownPinned).Clear();
        }
        else
        {
            if (e.OldItems != null)
                foreach (PluginSettingItem item in e.OldItems) StopObserving(item);
            if (e.NewItems != null)
                foreach (PluginSettingItem item in e.NewItems)
                    if (_observedSettings.Add(item)) item.PropertyChanged += OnFilterInputChanged;
        }

        if (ReferenceEquals(sender, Settings)) UpdateGroup(Settings, _shownRegular);
        else UpdateGroup(PinnedSettings, _shownPinned);
        NotifyFilterChanged();
    }

    private void StopObserving(PluginSettingItem item)
    {
        item.PropertyChanged -= OnFilterInputChanged;
        _observedSettings.Remove(item);
    }

    private void OnFilterInputChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_filter.IsActive || _refreshQueued ||
            !(e.PropertyName == nameof(PluginSettingItem.DisplayName) ||
              (_filter.OnlyEnabled && e.PropertyName == nameof(PluginSettingItem.BoolValue)))) return;

        // Wait for the toggle, the file write (including rollback), and any batch operation to finish.
        _refreshQueued = true;
        if (_configurationDispatcher?.TryEnqueue(() =>
        {
            _refreshQueued = false;
            if (_presentationActive) RefreshFilteredSettings();
        }) != true) _refreshQueued = false;
    }

    private void RefreshFilteredSettings()
    {
        UpdateGroup(PinnedSettings, _shownPinned);
        UpdateGroup(Settings, _shownRegular);
        NotifySelectionChanged();
        NotifyFilterChanged();
    }

    private void UpdateGroup(ObservableCollection<PluginSettingItem> source,
        ObservableCollection<PluginSettingItem> visible)
    {
        var next = 0;
        foreach (var item in source)
        {
            if (!_filter.Matches(item.SectionKey, item.DisplayName, item.RawDisplayName, item.Type, item.BoolValue))
            {
                item.IsSelected = false;
                if (next < visible.Count && visible[next] == item) visible.RemoveAt(next);
                continue;
            }

            if (next >= visible.Count || visible[next] != item)
            {
                // Removing or pinning an item can leave its former slot at the front of the next run.
                while (next < visible.Count && !source.Contains(visible[next])) visible.RemoveAt(next);
                if (next >= visible.Count || visible[next] != item) visible.Insert(next, item);
            }
            next++;
        }

        while (visible.Count > next) visible.RemoveAt(visible.Count - 1);
    }

    private void NotifyFilterChanged()
    {
        OnPropertyChanged(nameof(VisibleSettingCount));
        OnPropertyChanged(nameof(FilterSummary));
        OnPropertyChanged(nameof(NoMatchesVisibility));
    }
}
