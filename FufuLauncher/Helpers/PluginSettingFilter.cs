namespace FufuLauncher.Helpers;

internal enum PluginSettingCategory
{
    All, FrameRate, Graphics, Camera, Interface, Shortcuts, Rewards, Other
}

internal sealed class PluginSettingFilter(PluginSettingCategory category, string query, bool onlyEnabled)
{
    private readonly string[] _words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    internal bool IsActive => category != PluginSettingCategory.All || onlyEnabled || _words.Length > 0;
    internal bool OnlyEnabled => onlyEnabled;

    internal static PluginSettingCategory CategoryOf(string section)
    {
        var key = section.ToUpperInvariant();
        if (key.StartsWith("RESINITEM", StringComparison.Ordinal)) return PluginSettingCategory.Rewards;
        if (key.Contains("CAMERA") || key.Contains("FREECAM") || key.StartsWith("FOV", StringComparison.Ordinal))
            return PluginSettingCategory.Camera;

        return key switch
        {
            "FPSUNLOCK" or "TARGETFPS" or "PREVENTDETECTIONPOPUP" or "VSYNC" => PluginSettingCategory.FrameRate,
            "LOWRENDERSCALE" or "RENDERSCALEVALUE" or "DISABLEFOG" or "ENABLEPAIMONFOLLOW" or
                "ENABLEANTICENSOR" or "DISABLECHARFADE" or "HIDEGRASS" or "HIDEGRASSINDISCRIMINATE" or
                "DISABLEUNDERWATERMASK" => PluginSettingCategory.Graphics,
            "TOUCHSCREEN" or "DISABLEDAMAGETEXT" or "USESYSTEMCURSOR" or "ENABLECUSTOMTITLE" or
                "CUSTOMTITLETEXT" or "HIDEQUESTBANNER" or "HIDEUID" or "HIDEPROFILEUID" or
                "HIDEPROFILEBIRTHDAY" or "ENABLERAINBOWDAMAGE" or "RAINBOWDAMAGEMODE" or
                "RAINBOWFIXEDCOLORIDX" => PluginSettingCategory.Interface,
            "REDIRECTCRAFT" or "REMOVETEAMANIM" or "ENABLEDOMAINMAP" or "TOGGLEKEY" or "CRAFTKEY" or
                "CLOCKSPEEDUP" or "AUTOCOOK" or "AUTOEXPEDITION" or "AUTOCOOKKEY" or
                "AUTOEXPEDITIONKEY" => PluginSettingCategory.Shortcuts,
            _ => PluginSettingCategory.Other
        };
    }

    internal bool Matches(string section, string name, string original, string type, bool enabled)
    {
        if (onlyEnabled && (!enabled || !type.Equals("bool", StringComparison.OrdinalIgnoreCase))) return false;
        if (category != PluginSettingCategory.All && category != CategoryOf(section)) return false;
        if (_words.Length == 0) return true;

        var aliases = section.ToUpperInvariant() switch
        {
            "FPSUNLOCK" or "TARGETFPS" => "帧率 帧数 FPS 解帧",
            "LOWRENDERSCALE" or "RENDERSCALEVALUE" => "渲染精度 渲染比例 分辨率",
            "FOVUNLOCK" or "FOVVALUE" or "FOVLIMITCHECK" => "视野 视角 广角 FOV",
            "VSYNC" => "垂直同步 VSync",
            _ => ""
        };
        if (type.Equals("key", StringComparison.OrdinalIgnoreCase)) aliases += " 快捷键 热键";
        return _words.All(word => section.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            name.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            original.Contains(word, StringComparison.OrdinalIgnoreCase) ||
            aliases.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
