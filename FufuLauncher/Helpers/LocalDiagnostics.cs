using System.Net.Sockets;
using System.Runtime.InteropServices;
using FufuLauncher.Models;
using FufuLauncher.Services;

namespace FufuLauncher.Helpers;

internal enum LocalIssue { None, Ui, Disk, Locked, Permission, Missing, Network, Data, Other, Conflict }

internal sealed record LocalAdvice(string Code, string Reason, string Action);

internal readonly record struct LocalPluginStatus(PluginTrustState? Trust, bool Disabled, bool Configured)
{
    public override string ToString()
    {
        if (Trust == null) return "未安装";
        var state = Trust switch
        {
            PluginTrustState.Official => "验签通过",
            PluginTrustState.Trusted => "已信任",
            PluginTrustState.Untrusted => "未确认信任",
            PluginTrustState.Changed => "文件已变化",
            PluginTrustState.InvalidOfficial => "验签未通过",
            _ => "无法核对文件"
        };
        return state + (Disabled ? " · 已停用" : "") + (Configured ? "" : " · 未找到配置");
    }
}

// Never format free text from an exception, an account, a file, or a server into the report.
internal static partial class LocalDiagnostics
{
    private static readonly (string File, string Label)[] Required =
    {
        ("CN-UserAgreement.txt", "用户协议"), ("EN-UserAgreement.txt", "用户协议"),
        ("Update.json", "版本信息"), ("config.ini", "插件配置"), ("constraint.json", "模式设置"),
        ("CutsceneNames.json", "过场动画列表"), ("Help/docs.json", "帮助文档"),
        ("Help/desktop.md", "帮助文档"), ("Help/signin.md", "帮助文档"),
        ("Help/profile.md", "帮助文档"), ("Help/display.md", "帮助文档")
    };

    internal static string Version => typeof(LocalDiagnostics).Assembly.GetName().Version!.ToString(3);
    private static string EnvironmentLine => $"芙卡洛斯启动器 V{Version}　Windows {Environment.OSVersion.Version} {RuntimeInformation.ProcessArchitecture}";
    private static volatile string _checkin = "本次启动后未执行";
    private static volatile LocalIssue _lastIssue;
    private static volatile string _achievement = "本次尚未导入";
    private static volatile string _inventory = "本次尚未刷新";
    private static volatile string _wishes = "本次尚未导入";

    // Only fixed stage labels, error categories and counts. Never include account or file names.
    internal static void RecordAchievement(string stage) => _achievement = stage;
    internal static void RecordInventory(string stage) => _inventory = stage;
    internal static void RecordWishes(string stage) => _wishes = stage;

    internal static string ImportDetails(string directory)
    {
        string Check(string path) => File.Exists(Path.Combine(directory, path)) ? "存在" : "缺失";
        var file = Path.Combine(directory, "Assets", "achievements.json");
        string catalog = "缺失";
        if (File.Exists(file))
        {
            try
            {
                var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!.AsArray();
                int count = AchievementCatalog.Ids(json).Count;
                catalog = count < AchievementCatalog.BundledCount ? $"不完整（{count} 项）" : $"存在（{count} 项）";
            }
            catch (Exception) { catalog = "不可读或内容无效"; }
        }
        var reader = Check("YaeAchievementLib.dll");
        return $"成就　目录{catalog}，读取组件{reader}，本版未启用游戏内读取。请用 UIAF 或 CSV/TXT。\n" +
               $"成就导入　{_achievement}\n背包　{_inventory}（国服米游社部分养成材料）\n祈愿导入　{_wishes}";
    }

    internal static LocalIssue Identify(Exception? error)
    {
        for (var e = error; e != null; e = e.InnerException)
        {
            if (e.Message.Contains("themeresources.xaml", StringComparison.OrdinalIgnoreCase) ||
                e.GetType().Name == "XamlParseException") return LocalIssue.Ui;
            if (e is Microsoft.Data.Sqlite.SqliteException sql)
                return sql.SqliteErrorCode switch
                {
                    5 or 6 => LocalIssue.Locked, 8 or 23 => LocalIssue.Permission,
                    13 => LocalIssue.Disk, _ => LocalIssue.Data
                };
            if (e is IOException io && (io.HResult & 0xffff) is 80 or 183) return LocalIssue.Conflict;
            if (e is MigrationBusyException) return LocalIssue.Locked;
            if (e is UnauthorizedAccessException) return LocalIssue.Permission;
            if (e is FileNotFoundException or DirectoryNotFoundException or DllNotFoundException) return LocalIssue.Missing;
            if (e is HttpRequestException or SocketException or TimeoutException) return LocalIssue.Network;
            if (e is InvalidDataException or System.Text.Json.JsonException) return LocalIssue.Data;
            if (e is IOException or COMException)
            {
                switch (e.HResult & 0xffff)
                {
                    case 32 or 33: return LocalIssue.Locked;
                    case 39 or 112: return LocalIssue.Disk;
                    case 5: return LocalIssue.Permission;
                    case 2 or 3: return LocalIssue.Missing;
                }
            }
        }
        return LocalIssue.Other;
    }

    internal static LocalAdvice Advice(LocalIssue issue) => issue switch
    {
        LocalIssue.Ui => new("UI01", "暂时无法加载界面", "请从安装目录打开 FufuLauncher.exe。如果仍打不开，请退出启动器后用完整安装包覆盖安装。"),
        LocalIssue.Disk => new("IO01", "磁盘可用空间不足", "请给安装目录和数据目录所在的磁盘腾出空间，再试一次。"),
        LocalIssue.Locked => new("IO02", "文件正被占用", "请从托盘退出其他启动器，关闭正在使用这些文件的程序，再试一次。"),
        LocalIssue.Permission => new("IO03", "没有权限访问所需文件", "请确认文件夹允许当前用户读写，且文件未设为只读，然后重试。"),
        LocalIssue.Missing => new("IO04", "找不到所需的文件", "请先确认数据盘已连接。若安装文件不完整，请用完整安装包覆盖安装。"),
        LocalIssue.Conflict => new("IO05", "所需位置已有同名文件或文件夹", "请保留原文件，检查数据目录中是否有同名项目。先备份，再处理冲突。"),
        LocalIssue.Network => new("NET01", "暂时无法连接网络服务", "请检查网络，稍后重试。联网功能需要可用的网络连接。"),
        LocalIssue.Data => new("DB01", "无法读取保存的数据", "请保留原文件，检查磁盘状态。若有可用的本机备份，请尝试从备份恢复。"),
        _ => new("APP01", "本次操作未能完成", "请重新打开启动器再试。若问题再次出现，请复制诊断信息并说明刚才的操作。")
    };

    internal static LocalIssue Remember(Exception? error, Probe point = Probe.本地操作)
    {
        Trace.Add(point, error);
        return _lastIssue = Identify(error);
    }

    internal static string Summary(CheckinTypeResult result, bool community = false)
    {
        if (!result.Executed) return "未执行";
        if (result.FailCount > 0) return result.SuccessCount > 0 ? "部分失败" : "失败";
        if (result.PendingCount > 0) return "待确认";
        // Only community treats a positive already-signed status as a skipped submission.
        if (result.SuccessCount == 0 && result.SkippedCount > 0)
            return community && result.Success ? "已签到" : "已跳过";
        return result.Success ? "完成" : "失败";
    }

    internal static void RecordCheckin(UnifiedCheckinResult result)
    {
        _checkin = $"游戏{Summary(result.GameResult)} · 社区{Summary(result.CommunityResult, community: true)} · 云游戏{Summary(result.CloudGameResult)}";
        Trace.Add(Probe.签到结束);
    }

    internal static string FailureReport(LocalIssue issue)
    {
        var tip = Advice(issue);
        return $"{EnvironmentLine}\n问题　{tip.Code} · {tip.Reason}\n最近签到　{_checkin}";
    }

    internal static bool CanWrite(string directory)
    {
        try
        {
            var path = Path.Combine(directory, $".focalors-{Guid.NewGuid():N}.tmp");
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            file.WriteByte(0);
            file.Flush();
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static string Report(Func<string, bool> readable, bool? automatic, bool writable,
        bool missingDisk, bool liteMode, LocalPluginStatus main, LocalPluginStatus lite)
    {
        var missing = Required.Where(pair => !readable(pair.File)).Select(pair => pair.Label).Distinct().ToArray();
        var resources = missing.Length == 0 ? $"{Required.Length} 项可读取" : $"无法读取{string.Join("、", missing)}";
        var data = missingDisk ? "原数据盘不可用，正在使用备用目录" : writable ? "可写入" : "无法写入";
        var auto = automatic switch { true => "开", false => "关", _ => "无法读取" };
        var issue = _lastIssue;
        var lines = new List<string>
        {
            EnvironmentLine, $"本地资源　{resources}", $"数据目录　{data}",
            $"插件模式　{(liteMode ? "轻量模式" : "标准模式")}", $"主插件　{main}", $"轻量插件　{lite}",
            $"自动签到　{auto}", $"最近签到　{_checkin}"
        };
        if (issue != LocalIssue.None)
        {
            var advice = Advice(issue);
            lines.Add($"最近异常　{advice.Code} · {advice.Reason}");
        }
        if (missingDisk) lines.Add("请接入原数据盘后重启。");
        else if (!writable) lines.Add("请检查磁盘空间和目录写入权限。");
        if (missing.Length != 0 || main.Trust == PluginTrustState.InvalidOfficial)
            lines.Add("请从托盘退出启动器，再用完整安装包修复。");
        return string.Join("\n", lines);
    }
}
