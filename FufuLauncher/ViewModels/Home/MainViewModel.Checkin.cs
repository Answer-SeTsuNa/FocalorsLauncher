/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FufuLauncher.Helpers;
using FufuLauncher.Messages;
using FufuLauncher.Services;
using Microsoft.UI.Xaml.Media;

namespace FufuLauncher.ViewModels;

public partial class MainViewModel
{
    #region 游戏签到

    private bool _hasAttemptedAutoCheckin = false;
    private bool _isInternationalAccount = false;
    private int _checkinStatusVersion;

    [ObservableProperty] private string _checkinStatusText = "Checkin_LoadingStatus".GetLocalized();
    [ObservableProperty] private bool _isCheckinButtonEnabled = true;
    [ObservableProperty] private string _checkinButtonText = "Checkin_SignNow".GetLocalized();
    [ObservableProperty] private string _checkinSummary = "";
    [ObservableProperty] private bool _isCheckinLoaded;

    [ObservableProperty] private string _checkinStateGlyph = "\uE730";
    [ObservableProperty] private SolidColorBrush _checkinStateBrush = new(Microsoft.UI.Colors.Gray);
    [ObservableProperty] private string _checkinStateTooltip = "Main_CheckinStateLoading".GetLocalized();

    public IAsyncRelayCommand ExecuteCheckinCommand
    {
        get;
    }

    private void ShowCheckinStatus(string title, string summary, bool completed)
    {
        CheckinStatusText = title;
        CheckinSummary = summary;
        CheckinStateGlyph = completed ? "\uE73E" : "\uE8D0";
        CheckinStateBrush = completed
            ? new SolidColorBrush(Microsoft.UI.Colors.LightGreen)
            : new SolidColorBrush(Microsoft.UI.Colors.Gray) { Opacity = 0.8 };
        CheckinStateTooltip = title;
        IsCheckinButtonEnabled = true;
        CheckinButtonText = "Checkin_SignNow".GetLocalized();
        IsCheckinLoaded = true;
    }

    private async Task LoadCheckinStatusAsync()
    {
        if (_localSettingsService == null) return;
        var version = ++_checkinStatusVersion;
        IsCheckinLoaded = false;
        CheckinStatusText = "Checkin_LoadingStatus".GetLocalized();
        CheckinSummary = "";
        CheckinStateGlyph = "\uE730";
        CheckinStateTooltip = CheckinStatusText;
        CheckinStateBrush = new SolidColorBrush(Microsoft.UI.Colors.Gray);

        try
        {
            var roleService = App.GetService<GameRoleService>();
            var accountId = App.GetService<AccountManager>().ActiveAccountId;
            if (!_hasAttemptedAutoCheckin && accountId != null)
            {
                var enabled = await _localSettingsService.ReadSettingAsync("IsAutoCheckinEnabled");
                if (version != _checkinStatusVersion ||
                    App.GetService<AccountManager>().ActiveAccountId != accountId) return;
                if (bool.TryParse(enabled?.ToString(), out var isEnabled) && isEnabled)
                {
                    _hasAttemptedAutoCheckin = true;
                    await ExecuteCheckinAsync(automatic: true);
                    // The role query below knows nothing about the community or other accounts.
                    return;
                }
            }

            var selected = await roleService.GetCurrentAsync();
            if (version != _checkinStatusVersion) return;
            if (selected == null)
            {
                ShowCheckinStatus("Checkin_NotLoggedIn".GetLocalized(), "Checkin_PleaseLogin".GetLocalized(), false);
                return;
            }

            var (status, summary, signed) = await _checkinService.GetCheckinStatusAsync(
                selected.Role.game_uid, selected.Cookies, selected.ServerType);
            if (version != _checkinStatusVersion || !roleService.IsCurrent(selected)) return;
            ShowCheckinStatus(status, summary, signed == true);
        }
        catch (Exception ex)
        {
            if (version != _checkinStatusVersion) return;
            DebugLog.Info(nameof(MainViewModel), $"Check-in status unavailable ({ex.GetType().Name})");
            ShowCheckinStatus("Checkin_LoadFailed".GetLocalized(), "Checkin_GetStatusFailed".GetLocalized(), false);
        }
    }

    private Task ExecuteCheckinAsync() => ExecuteCheckinAsync(automatic: false);

    private async Task ExecuteCheckinAsync(bool automatic)
    {
        var version = ++_checkinStatusVersion;
        var accounts = App.GetService<AccountManager>();
        var accountId = accounts.ActiveAccountId;
        bool IsCurrent() => version == _checkinStatusVersion && accountId == accounts.ActiveAccountId;

        IsCheckinButtonEnabled = false;
        CheckinButtonText = "Checkin_CheckingIn".GetLocalized();
        CheckinStatusText = CheckinButtonText;
        CheckinStateTooltip = CheckinButtonText;
        CheckinStateGlyph = "\uE730";
        CheckinSummary = "Checkin_Executing".GetLocalized();
        var reporting = true;
        try
        {
            var progress = new Progress<string>(message => _dispatcherQueue.TryEnqueue(() =>
            {
                if (reporting && IsCurrent()) CheckinSummary = message;
            }));
            var result = await _unifiedCheckinService.ExecuteAllCheckinsAsync(progress, automatic);
            if (!IsCurrent()) return;

            ShowCheckinStatus(result.Title, result.CardSummary, result.OverallSuccess);
            if (!automatic || result.HasNewCheckinResults)
                _notificationService.Show(result.Title, result.GetDetailedSummary(), result.NotificationType, 5000);
        }
        catch (Exception ex)
        {
            if (!IsCurrent()) return;
            DebugLog.Info(nameof(MainViewModel), $"Check-in failed ({ex.GetType().Name})");
            ShowCheckinStatus("Checkin_ExecuteFailed".GetLocalized(), "Status_RequestFailed".GetLocalized(), false);
            _notificationService.Show(CheckinStatusText, CheckinSummary, NotificationType.Error, 3000);
        }
        finally
        {
            reporting = false;
        }
    }

    #endregion
}
