using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FufuLauncher.Helpers;

// WinUI can recycle a row before x:Bind has updated Tag. Keep the model's
// requested value separate from IsOn, which also changes on user input.
public static class PluginSwitch
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(PluginSwitch),
        new PropertyMetadata(false, (sender, args) => ((ToggleSwitch)sender).IsOn = (bool)args.NewValue));

    public static bool GetEnabled(DependencyObject sender) => (bool)sender.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject sender, bool value) => sender.SetValue(EnabledProperty, value);
}
