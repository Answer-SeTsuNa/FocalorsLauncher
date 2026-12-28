using FufuLauncher.Helpers;
using FufuLauncher.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Views.Dialogs;

internal static class PluginTrustDialog
{
    internal static Task<bool> ConfirmAsync(XamlRoot root, PluginTrustInfo info, string displayName, string developer) =>
        ConfirmAsync(root, info, displayName, developer, enable: false);

    internal static async Task<bool> ConfirmAsync(XamlRoot root, PluginTrustInfo info, string displayName,
        string developer, bool enable)
    {
        if (info.State is not (PluginTrustState.Untrusted or PluginTrustState.Changed)) return false;

        var changed = info.State == PluginTrustState.Changed;
        var name = AsPlainText(displayName);
        var folder = Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "Plugins"), info.FilePath)
            .Split(Path.DirectorySeparatorChar)[0];
        var relative = Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "Plugins", folder), info.FilePath);
        var file = AsPlainText(folder) + "\\" + AsPlainText(relative);
        var author = AsPlainText(developer);
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(new TextBlock
        {
            Text = (changed ? "插件文件已更改。请重新确认来源。" : "请先确认插件来源可靠。") +
                   $"信任后，启动器可运行「{AsPlainText(folder)}」文件夹中的插件及配套代码。",
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"插件文件　{file}",
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            Opacity = 0.75
        });

        var details = new StackPanel { Spacing = 8, MaxWidth = 320 };
        if (!string.IsNullOrEmpty(name) && name != Path.GetFileName(info.FilePath))
            details.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(author))
            details.Children.Add(new TextBlock { Text = $"作者（未经验证）　{author}", TextWrapping = TextWrapping.Wrap });
        details.Children.Add(new TextBlock
        {
            Text = "此文件夹的代码指纹（SHA-256）\n" + info.Fingerprint,
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
        });
        var detailsButton = new HyperlinkButton { Content = "查看文件详情", Padding = new Thickness(0) };
        var flyout = new Flyout { Content = details };
        detailsButton.Click += (_, _) => flyout.ShowAt(detailsButton);
        panel.Children.Add(detailsButton);

        var dialog = new ContentDialog
        {
            Title = changed ? "重新信任此插件？" : "信任此第三方插件？",
            Content = panel,
            PrimaryButtonText = enable ? "信任并启用" : "信任此版本",
            CloseButtonText = "CancelBtn".GetLocalized(),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = root
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        // The signed-in user approved the files shown in the dialog, never a replacement.
        if (await Task.Run(() => PluginTrustService.Current.Approve(info))) return true;
        await ShowProblemAsync(root, "无法保存信任", "插件文件可能已变更，或本地设置无法写入。请刷新插件列表后重试。");
        return false;
    }

    internal static async Task<bool> RevokeAsync(XamlRoot root, PluginTrustInfo info, string displayName)
    {
        if (info.State != PluginTrustState.Trusted) return false;
        var dialog = new ContentDialog
        {
            Title = "撤销对此插件的信任？",
            Content = $"撤销后，「{AsPlainText(displayName)}」将停用并保留配置。再次使用时需要重新确认。",
            PrimaryButtonText = "撤销信任",
            CloseButtonText = "CancelBtn".GetLocalized(),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = root
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return false;
        if (await Task.Run(() => PluginTrustService.Current.Revoke(info))) return true;
        await ShowProblemAsync(root, "未能撤销信任", "请检查本地设置是否可写，刷新插件列表后重试。");
        return false;
    }

    internal static async Task ShowProblemAsync(XamlRoot root, string title, string? message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = string.IsNullOrWhiteSpace(message) ? "请检查插件文件是否完整，刷新插件列表后重试。" : message,
            CloseButtonText = "OkBtn".GetLocalized(),
            DefaultButton = ContentDialogButton.Close,
            RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            XamlRoot = root
        };
        await dialog.ShowAsync();
    }

    // Names and author labels come from third-party configuration, not the trust record.
    private static string AsPlainText(string? text) =>
        new string((text ?? string.Empty).Where(c => !char.IsControl(c) &&
            char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).Take(256).ToArray()).Trim();
}
