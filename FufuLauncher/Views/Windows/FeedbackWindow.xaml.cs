/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using Microsoft.UI.Xaml;
using Windows.System;
using FufuLauncher.Constants;
using FufuLauncher.Helpers;

namespace FufuLauncher.Views;

public sealed partial class FeedbackWindow : Window
{
    public FeedbackWindow()
    {
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        Title = "FeedbackWindow_Title".GetLocalized();
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets/WindowIcon.ico"));
        WindowManagerHelper.PlaceOnOwnerDisplay(AppWindow, App.MainWindow, 540, 360);
    }

    private async void OnFeatureRequestClick(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri(ApiEndpoints.GithubFeatureRequestUrl));
    }

    private async void OnBugReportClick(object sender, RoutedEventArgs e)
    {
        await Launcher.LaunchUriAsync(new Uri(ApiEndpoints.GithubBugReportUrl));
    }
}