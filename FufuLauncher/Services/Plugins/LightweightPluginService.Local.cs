using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public partial class LightweightPluginService
{
    private readonly SemaphoreSlim _modeGate = new(1, 1);

    private static string? CheckLocalMode(bool lite, out string target, out string current)
    {
        var enabled = lite ? LitePluginDllPath : MainPluginDllPath;
        var disabled = lite ? FindLitePluginDisabledPath() : FindMainPluginDisabledPath();
        var ini = lite ? LitePluginConfigPath : Path.Combine(MainPluginDir, "config.ini");
        current = lite ? MainPluginDllPath : LitePluginDllPath;
        target = disabled ?? enabled;

        if (!File.Exists(target))
            return lite ? "本机未安装轻量插件，当前仍使用标准模式。"
                        : "未找到主插件。请检查本地安装文件后重试。";
        if (!File.Exists(ini))
            return "缺少插件配置文件。请在「插件管理」检查本地文件后重试。";
        if (disabled != null && File.Exists(enabled))
            return "插件目录中有重复文件，请在「插件管理」检查后重试。";
        var review = PluginTrustService.Current.Inspect(target);
        if (!review.Allowed) return review.Message;
        if (!PluginGameVersionGuard.IsPluginUsable(target))
            return "目标插件不支持当前游戏版本，请先保持原模式。";
        return null;
    }

    internal static string? LocalModeWarning(bool lite) => CheckLocalMode(lite, out _, out _);

    internal async Task<string?> SwitchLocalModeAsync(bool lite, Func<bool> canSwitch)
    {
        if (!await _modeGate.WaitAsync(0)) return "正在切换模式，请稍后再试。";
        try
        {
            if (IsLightweightMode == lite) return null;
            var warning = CheckLocalMode(lite, out var target, out var current);
            if (warning != null) return warning;
            if (!canSwitch()) return "当前无法切换。请退出游戏并等待配置加载完成。";

            // Use the same trust and companion-file checks as local plugin management.
            // Only undo changes made by this request. Never delete a plugin or its presets.
            var trust = PluginTrustService.Current;
            string? parked = null;
            string? activated = null;
            try
            {
                if (File.Exists(current)) parked = trust.SetEnabled(current, false);
                if (target.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    activated = trust.SetEnabled(target, true);
                if (!await _localSettings.TrySaveSettingAsync(SettingKey, lite))
                    throw new IOException("Mode preference could not be saved.");
                lock (_stateLock) _isLightweightMode = lite;
                return null;
            }
            catch (Exception ex)
            {
                DebugLog.Info("LightweightMode", $"Mode change failed: {ex.GetType().Name}");
                try
                {
                    if (activated != null) trust.SetEnabled(activated, false);
                    if (parked != null) trust.SetEnabled(parked, true);
                }
                catch (Exception restore)
                {
                    DebugLog.Info("LightweightMode", $"Rollback failed: {restore.GetType().Name}");
                    return "未能完整恢复原状态，请在「插件管理」检查插件后再启动游戏。";
                }
                return "切换失败。请关闭占用插件的程序并检查目录写入权限，再试一次。";
            }
        }
        finally { _modeGate.Release(); }
    }
}
