using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static FufuLauncher.Services.LightweightPluginService;

namespace FufuLauncher.Views.Controls;

internal sealed record PluginTargetChoice(PluginConfigCatalog.Target Target, string Label, bool Current)
{
    public Visibility CheckVisibility => Current ? Visibility.Visible : Visibility.Collapsed;
    public string Status => Current ? "当前配置" : string.Empty;
}

public sealed partial class PluginTargetPicker : UserControl
{
    private string _folder = string.Empty;
    private int _request;
    public event EventHandler<PluginItem>? TargetSelected;

    public PluginTargetPicker()
    {
        InitializeComponent();
        Unloaded += (_, _) => TargetFlyout.Hide();
    }

    internal static string ActiveFolder => App.GetService<LightweightPluginService>().IsLightweightMode
        ? LitePluginFolderName : MainPluginFolderName;

    private static string LabelFor(string folder, string name)
    {
        if (folder.Equals(MainPluginFolderName, StringComparison.OrdinalIgnoreCase))
            return "PluginFuFuMain".GetLocalized();
        if (folder.Equals(LitePluginFolderName, StringComparison.OrdinalIgnoreCase))
            return "LightweightMode_PluginComboLabel".GetLocalized();
        return name;
    }

    internal void SetTarget(string folder, string name)
    {
        if (_folder != folder) TargetFlyout.Hide();
        _folder = folder;
        TargetLabel.Text = LabelFor(folder, name);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(TargetButton, TargetLabel.Text);
    }

    private async void OnOpening(object sender, object args)
    {
        var request = ++_request;
        var keyboard = TargetButton.FocusState == FocusState.Keyboard;
        PanelRoot.Width = 216;
        Hint.Text = "正在读取插件…";
        try
        {
            var targets = await Task.Run(() => PluginConfigCatalog.Scan(PluginsDir));
            if (!IsLoaded || request != _request) return;
            var entries = targets.Select(t => new PluginTargetChoice(t, LabelFor(t.Folder, t.Name),
                t.Folder.Equals(_folder, StringComparison.OrdinalIgnoreCase))).ToList();
            var duplicates = entries.GroupBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var choices = entries
                .Select(e => duplicates.Contains(e.Label) ? e with { Label = $"{e.Label} ({e.Target.Folder})" } : e)
                .OrderByDescending(e => e.Target.Folder.Equals(MainPluginFolderName, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(e => e.Target.Folder.Equals(LitePluginFolderName, StringComparison.OrdinalIgnoreCase))
                .ThenBy(e => e.Label, StringComparer.CurrentCultureIgnoreCase).ToArray();
            if (choices.Length > 2 && XamlRoot.Size.Width >= 496) PanelRoot.Width = 432;
            Targets.ItemsSource = choices;
            Hint.Text = choices.Length == 0 ? "未找到有配置文件的插件，请检查插件目录。" : "仅切换配置页面，不改变插件启停状态。";
            if (keyboard && choices.Length > 0)
            {
                Targets.UpdateLayout();
                var current = Math.Max(0, Array.FindIndex(choices, choice => choice.Current));
                if ((Targets.TryGetElement(current) ?? Targets.TryGetElement(0)) is Button focus)
                    focus.Focus(FocusState.Keyboard);
            }
        }
        catch (Exception ex)
        {
            DebugLog.Info("PluginTargetPicker", $"Plugin list unavailable: {ex.GetType().Name}");
            if (request == _request) Hint.Text = "读取失败，请检查插件目录后重新打开。";
        }
    }

    private void OnClosed(object sender, object args)
    {
        ++_request;
        Targets.ItemsSource = null;
    }

    private void OnChoiceClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PluginTargetChoice choice } || !IsLoaded) return;
        var target = choice.Target;
        if (!PluginConfigCatalog.IsAvailable(target))
        {
            Hint.Text = "插件文件已变动，请重新打开列表。";
            return;
        }
        TargetFlyout.Hide();
        if (choice.Current) return;
        TargetSelected?.Invoke(this, new PluginItem
        {
            DisplayName = target.Name,
            DirectoryPath = Path.GetDirectoryName(target.BinaryPath)!,
            FullPath = target.BinaryPath,
            FileName = Path.GetFileName(target.BinaryPath),
            ConfigFilePath = target.ConfigPath,
            Developer = target.Developer,
            Description = target.Description,
            DateModified = target.Modified
        });
    }
}
