using FufuLauncher.Services;
using Microsoft.UI.Xaml;

namespace FufuLauncher.Views;

public sealed partial class PluginSettingsPage
{
    private bool _offerLite;
    private bool _switchingMode;

    private string ModeName(bool lite) => lite ? "轻量模式" : "标准模式";

    private string ModeAdvice(bool lite) => lite
        ? "主插件适配当前版本后，可切回标准模式。"
        : "临近《原神》版本更新或主插件出现异常时，可尝试轻量模式。";

    private bool CanChangeMode() => IsLoaded && !MainVM.IsGameRunning &&
        !ViewModel.IsLoadingConfiguration && !App.GetService<ConstraintService>().IsRestricted;

    private void OnPluginModeOpening(object sender, object args)
    {
        _offerLite = !ViewModel.IsLightweightMode;
        ModeTitle.Text = ModeName(_offerLite);
        ModeDescription.Text = _offerLite
            ? ModeAdvice(false) + "轻量模式仅提供帧率和视野调节，也需要适配当前游戏版本。"
            : "标准模式使用主插件，提供完整设置。主插件适配当前版本后，可切回标准模式。";
        ModeSwitchButton.Content = "切换到" + ModeName(_offerLite);
        string? warning;
        try
        {
            warning = App.GetService<ConstraintService>().IsRestricted ? "当前策略限制了模式切换。"
                : MainVM.IsGameRunning ? "请先退出游戏，再切换模式。"
                : ViewModel.IsLoadingConfiguration ? "正在加载配置，请稍后重新打开。"
                : LightweightPluginService.LocalModeWarning(_offerLite);
        }
        catch { warning = "暂时无法读取插件，请在「插件管理」检查文件后重试。"; }
        ModeAvailability.Text = warning ?? (_offerLite
            ? "切换后将停用主插件，启用轻量插件。两套配置都会保留。"
            : "切换后将停用轻量插件，启用主插件。两套配置都会保留。");
        ModeSwitchButton.IsEnabled = !_switchingMode && warning == null;
    }

    private async void OnPluginModeClick(object sender, RoutedEventArgs args)
    {
        if (_switchingMode || !ModeSwitchButton.IsEnabled || _offerLite == ViewModel.IsLightweightMode) return;
        _switchingMode = true;
        ModeSwitchButton.IsEnabled = false;
        try
        {
            var warning = await App.GetService<LightweightPluginService>()
                .SwitchLocalModeAsync(_offerLite, CanChangeMode);
            if (!IsLoaded) return;
            if (warning != null)
            {
                ModeAvailability.Text = warning;
                ViewModel.RefreshPluginStates();
                return;
            }

            PluginModeFlyout.Hide();
            ClearSettingsFilter();
            ViewModel.RefreshModeState();
            RestartMainPluginWatcher();
            _hasShownMainPluginMissingWarning = false;
        }
        catch
        {
            ModeAvailability.Text = "暂时无法切换，请在「插件管理」检查插件状态后重试。";
        }
        finally { _switchingMode = false; }
    }
}
