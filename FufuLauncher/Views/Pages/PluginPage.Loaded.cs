/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using Microsoft.UI.Xaml;

namespace FufuLauncher.Views;

public sealed partial class PluginPage
{
    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        EntranceStoryboard.Begin();
        ViewModel.LoadPlugins();
        await PrepareLayoutModeAsync();
    }
}
