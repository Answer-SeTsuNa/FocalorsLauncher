/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using Microsoft.UI.Xaml;
using FufuLauncher.Helpers;
using Windows.System;
using Microsoft.UI.Input;
using CoreVirtualKeyStates = Windows.UI.Core.CoreVirtualKeyStates;

namespace FufuLauncher.Views;

public sealed partial class SettingsPage
{
    #region 截图快捷键录制

    private void OnScreenshotHotkeyButtonClick(object sender, RoutedEventArgs e)
    {
        if (_isRecordingHotkey) return;
        _isRecordingHotkey = true;
        HotkeyRecordingHint.Visibility = Visibility.Visible;
        ScreenshotHotkeyButton.Content = "...";
        ScreenshotHotkeyButton.KeyDown += OnHotkeyRecordKeyDown;
        ScreenshotHotkeyButton.LostFocus += CancelRecording;
        ScreenshotHotkeyButton.Unloaded += CancelRecording;
        if (App.MainWindow is { } window) window.Activated += OnRecordingWindowActivated;
        if (!ScreenshotHotkeyButton.Focus(FocusState.Programmatic)) FinishRecording();
    }

    private void OnRecordingWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) FinishRecording();
    }

    private void CancelRecording(object sender, RoutedEventArgs args) => FinishRecording();

    private void FinishRecording()
    {
        if (!_isRecordingHotkey) return;
        _isRecordingHotkey = false;
        ScreenshotHotkeyButton.KeyDown -= OnHotkeyRecordKeyDown;
        ScreenshotHotkeyButton.LostFocus -= CancelRecording;
        ScreenshotHotkeyButton.Unloaded -= CancelRecording;
        if (App.MainWindow is { } window) window.Activated -= OnRecordingWindowActivated;
        HotkeyRecordingHint.Visibility = Visibility.Collapsed;
        ScreenshotHotkeyButton.Content = ViewModel.ScreenshotHotkey;
    }

    private void OnHotkeyRecordKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var key = e.Key;
        static bool Down(VirtualKey value) => InputKeyboardSource.GetKeyStateForCurrentThread(value)
            .HasFlag(CoreVirtualKeyStates.Down);
        if (key == VirtualKey.Escape || Down(VirtualKey.LeftWindows) || Down(VirtualKey.RightWindows) ||
            ScreenshotKeyState.IsSystemShortcut((int)key, Down(VirtualKey.Control), Down(VirtualKey.Menu)))
        {
            FinishRecording();
            return;
        }

        if (key == Windows.System.VirtualKey.Control ||
            key == Windows.System.VirtualKey.Shift ||
            key == Windows.System.VirtualKey.Menu ||
            key == Windows.System.VirtualKey.LeftControl ||
            key == Windows.System.VirtualKey.RightControl ||
            key == Windows.System.VirtualKey.LeftShift ||
            key == Windows.System.VirtualKey.RightShift ||
            key == Windows.System.VirtualKey.LeftMenu ||
            key == Windows.System.VirtualKey.RightMenu)
        {
            return;
        }

        var parts = new System.Collections.Generic.List<string>();

        var ctrlState =
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
        var shiftState =
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift);
        var altState =
            Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Menu);

        if (ctrlState.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            parts.Add("Ctrl");
        if (altState.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            parts.Add("Alt");
        if (shiftState.HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
            parts.Add("Shift");

        parts.Add(key.ToString());

        var hotkeyStr = string.Join("+", parts);
        ViewModel.ScreenshotHotkey = hotkeyStr;
        FinishRecording();
        e.Handled = true;
    }

    #endregion
}
