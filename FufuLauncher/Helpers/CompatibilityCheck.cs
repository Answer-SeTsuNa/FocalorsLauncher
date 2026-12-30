using Sections = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, string>>;

namespace FufuLauncher.Helpers;

// These are reversible comparisons, not assertions about the cause of a game-side problem.
internal sealed record CompatibilityCheck(string Label, string Name, string Key, string Setting,
    string Guidance, string? Requires = null)
{
    internal static IReadOnlyList<CompatibilityCheck> Choices { get; } =
    [
        new("切窗后按键失灵，或录屏、截图快捷键无响应", "切窗按键", "EnableFreeCam", "启用自由视角",
            "退出自由视角后，试一次切换窗口和原来的快捷键。"),
        new("关闭配队界面后黑屏", "配队界面", "RemoveTeamAnim", "移除队伍打开加载条",
            "保留游戏原有的配队过渡动画，再打开和关闭配队界面。"),
        new("周本转场、传送时停在加载画面", "转场加载", "", "",
            "这类卡住还没有确定的关联选项。先退出游戏，在页面右上角关闭「启用注入」，普通启动作对照。若仍卡住，请用游戏官方启动器检查资源。"),
        new("打开菜单或聊天时卡顿", "菜单响应", "FpsUnlock", "解锁帧率限制",
            "用游戏原生帧率对照菜单和聊天，保留目标帧率数值。"),
        new("拖动地图时卡顿", "地图操作", "UseSystemCursor", "启用始终系统指针样式",
            "用游戏原有指针试着拖动地图。仍卡顿时可再对照原生帧率。"),
        new("广角和镜头偏移一起用时画面抖动", "镜头抖动", "FovUnlock", "启用广角修改",
            "保留镜头偏移和广角数值，只对照关闭广角后的画面。", "EnableCameraOffset"),
        new("隐藏右下角 UID 后加载闪退", "加载闪退", "HideUID", "隐藏右下角UID",
            "副本会显示右下角的 UID。截图、录屏或直播前请留意。")
    ];

    private static bool Enabled(Sections data, string key) =>
        data.TryGetValue(key, out var section) && section != null &&
        section.TryGetValue("Value", out var raw) &&
        (raw == "1" || bool.TryParse(raw, out bool enabled) && enabled);

    internal bool AppliesTo(Sections data) =>
        Key.Length > 0 && Enabled(data, Key) && (Requires == null || Enabled(data, Requires));

    internal bool MatchesInstallation(Sections original, Sections installed) =>
        AppliesTo(original) && AppliesTo(installed) &&
        PluginPresetFile.ValuesForIni(original, installed).Count == 0 &&
        PluginPresetFile.ValuesForIni(Copy(original), installed).ContainsKey(Key);

    internal Sections Copy(Sections data)
    {
        if (!AppliesTo(data)) throw new InvalidOperationException();
        var result = new Sections(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, values) in data)
        {
            result[section] = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        }
        result[Key]["Value"] = "0";
        return result;
    }
}
