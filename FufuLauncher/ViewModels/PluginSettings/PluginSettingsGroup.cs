using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using FufuLauncher.Helpers;
using Microsoft.UI.Xaml;

namespace FufuLauncher.ViewModels;

public sealed class PluginSettingsGroup : ObservableObject
{
    private readonly ObservableCollection<PluginSettingItem>? _precedingItems;

    public PluginSettingsGroup(ObservableCollection<PluginSettingItem> items,
        ObservableCollection<PluginSettingItem>? precedingItems = null)
    {
        Items = items;
        _precedingItems = precedingItems;
        if (_precedingItems != null)
        {
            _precedingItems.CollectionChanged += OnGroupItemsChanged;
            Items.CollectionChanged += OnGroupItemsChanged;
        }
    }

    public ObservableCollection<PluginSettingItem> Items
    {
        get;
    }

    public ObservableCollection<PluginSettingRow> Rows { get; } = new();

    internal void Arrange(int columns, double slotWidth)
    {
        var next = 0;
        foreach (var row in PluginSettingLayout.Rows(Items, item => item.SectionKey, columns))
        {
            // Keep unchanged rows alive during filtering and pinning, including keyboard focus.
            if (next == Rows.Count) Rows.Add(new PluginSettingRow(row, columns, slotWidth));
            else if (Rows[next].Matches(row))
                Rows[next].Resize(columns, slotWidth);
            else Rows[next] = new PluginSettingRow(row, columns, slotWidth);
            next++;
        }
        while (Rows.Count > next) Rows.RemoveAt(Rows.Count - 1);
    }

    public Visibility SeparatorVisibility => Items.Count > 0 && _precedingItems?.Count > 0
        ? Visibility.Visible
        : Visibility.Collapsed;

    private void OnGroupItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(SeparatorVisibility));
    }
}

public sealed class PluginSettingRow
{
    public PluginSettingBlock[] Blocks { get; }

    internal PluginSettingRow(PluginSettingItem[][] row, int columns, double slotWidth)
    {
        Blocks = row.Select(items => new PluginSettingBlock(items, columns, slotWidth)).ToArray();
    }

    internal bool Matches(PluginSettingItem[][] row) =>
        Blocks.Length == row.Length && Blocks.Zip(row).All(pair => pair.First.Items.SequenceEqual(pair.Second));

    internal void Resize(int columns, double slotWidth)
    {
        foreach (var block in Blocks) block.Resize(columns, slotWidth);
    }
}

public sealed class PluginSettingBlock : ObservableObject
{
    private double _width;
    private int _columns;
    public PluginSettingItem[] Items { get; }
    public PluginSettingItem[] MainItems { get; private set; }
    public PluginSettingItem[] Parameters { get; private set; } = [];
    public Visibility ParameterVisibility => Parameters.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public double Width => _width;
    public int Columns => _columns;
    public Visibility FrameVisibility => Items.Length > 1 ? Visibility.Visible : Visibility.Collapsed;

    internal PluginSettingBlock(PluginSettingItem[] items, int columns, double slotWidth)
    {
        Items = MainItems = items;
        Resize(columns, slotWidth);
    }

    internal void Resize(int columns, double slotWidth)
    {
        var mainCount = PluginSettingLayout.FirstLineCount(Items, item => item.SectionKey, columns);
        if (mainCount != MainItems.Length)
        {
            MainItems = mainCount == Items.Length ? Items : Items[..mainCount];
            Parameters = Items[mainCount..];
            OnPropertyChanged(nameof(MainItems));
            OnPropertyChanged(nameof(Parameters));
            OnPropertyChanged(nameof(ParameterVisibility));
        }
        SetProperty(ref _columns, Math.Min(Items.Length, columns), nameof(Columns));
        SetProperty(ref _width, Columns * slotWidth - PluginSettingLayout.Spacing, nameof(Width));
    }
}
