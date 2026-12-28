/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using CommunityToolkit.Mvvm.Messaging;
using FufuLauncher.Messages;
using FufuLauncher.Helpers;
using FufuLauncher.Services;

namespace FufuLauncher.Views;

public sealed partial class PluginSettingsPage
{
    private FileSystemWatcher _mainPluginWatcher;
    private bool _hasShownMainPluginMissingWarning = false;

    private async void OnInjectionToggled(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleSwitch toggleSwitch)
        {
            if (toggleSwitch.IsOn == MainVM.UseInjection) return;

            if (toggleSwitch.IsOn)
            {
                var osArch = RuntimeInformation.OSArchitecture;
                if (osArch == Architecture.Arm ||
                    osArch == Architecture.Arm64)
                {
                    var dialog = new ContentDialog
                    {
                        Title = "Plugin_ArchWarning_Title".GetLocalized(),
                        Content = "Plugin_ArchWarning_Content".GetLocalized(),
                        PrimaryButtonText = "Plugin_ArchWarning_Continue".GetLocalized(),
                        CloseButtonText = "CancelBtn".GetLocalized(),
                        XamlRoot = XamlRoot
                    };

                    var result = await dialog.ShowAsync();

                    if (result != ContentDialogResult.Primary)
                    {
                        toggleSwitch.IsOn = false;
                        return;
                    }
                }
            }

            MainVM.UseInjection = toggleSwitch.IsOn;
        }
    }

    private async void OnMainPluginToggled(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggleSwitch) return;
        if (toggleSwitch.IsOn == ViewModel.IsMainPluginEnabled) return;

        if (toggleSwitch.IsOn && App.GetService<ConstraintService>().IsRestricted)
        {
            toggleSwitch.IsOn = false;
            await ShowConstraintBlockedDialogAsync();
            return;
        }

        ViewModel.IsMainPluginEnabled = toggleSwitch.IsOn;
    }

    private async Task ShowConstraintBlockedDialogAsync(bool showModeSwitchExplanation = false)
    {
        var message = await App.GetService<ConstraintService>().GetBlockMessageAsync();

        object content;

        if (showModeSwitchExplanation)
        {
            var panel = new StackPanel { Spacing = 12 };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(new TextBlock
            {
                Text = "Constraint_ModeSwitchExplanation".GetLocalized(),
                Foreground = new SolidColorBrush(Microsoft.UI.Colors.DodgerBlue),
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12
            });

            content = panel;
        }
        else
        {
            content = message;
        }

        var dialog = new ContentDialog
        {
            Title = "Constraint_BlockedTitle".GetLocalized(),
            Content = content,
            CloseButtonText = "GotItBtn".GetLocalized(),
            XamlRoot = XamlRoot
        };

        await dialog.ShowAsync();
    }

    private void StartMainPluginWatcher()
    {
        if (_mainPluginWatcher != null) return;

        bool lightweight = ViewModel.IsLightweightMode;
        string subDir = lightweight
            ? LightweightPluginService.LitePluginFolderName
            : LightweightPluginService.MainPluginFolderName;
        string dllName = lightweight
            ? LightweightPluginService.LitePluginDllName
            : LightweightPluginService.MainPluginDllName;

        string mainPluginDir = Path.Combine(AppContext.BaseDirectory, "Plugins", subDir);
        if (!Directory.Exists(mainPluginDir))
        {
            Directory.CreateDirectory(mainPluginDir);
        }

        _mainPluginWatcher = new FileSystemWatcher(mainPluginDir)
        {
            Filter = dllName + ".*",
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
            EnableRaisingEvents = true
        };

        _mainPluginWatcher.Created += OnMainPluginFileChanged;
        _mainPluginWatcher.Deleted += OnMainPluginFileChanged;
        _mainPluginWatcher.Renamed += OnMainPluginFileChanged;
        _mainPluginWatcher.Changed += OnMainPluginFileChanged;
    }

    private void RestartMainPluginWatcher()
    {
        _mainPluginWatcher?.Dispose();
        _mainPluginWatcher = null;
        StartMainPluginWatcher();
    }

    private void OnMainPluginFileChanged(object sender, FileSystemEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            ViewModel.RefreshPluginStates();

            if (!ViewModel.IsMainPluginDllMissing())
            {
                _hasShownMainPluginMissingWarning = false;
                return;
            }

            ShowMainPluginMissingWarningIfNeeded();
        });
    }

    private void ShowMainPluginMissingWarningIfNeeded()
    {
        if (ViewModel.HasLocalMainConfiguration || _hasShownMainPluginMissingWarning || !ViewModel.IsMainPluginDllMissing()) return;

        _hasShownMainPluginMissingWarning = true;

        bool lightweight = ViewModel.IsLightweightMode;
        WeakReferenceMessenger.Default.Send(new NotificationMessage(
            lightweight
                ? "LightweightMode_LiteMissing_Title".GetLocalized()
                : "Plugin_MainMissing_Title".GetLocalized(),
            lightweight
                ? "LightweightMode_LiteMissing_Content".GetLocalized()
                : "Plugin_MainMissing_Content".GetLocalized(),
            NotificationType.Error,
            6000));
    }
}
