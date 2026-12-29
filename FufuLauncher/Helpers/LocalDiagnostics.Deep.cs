using System.Diagnostics;
using System.Text;
using Microsoft.Data.Sqlite;
using FufuLauncher.Services;

namespace FufuLauncher.Helpers;

internal static partial class LocalDiagnostics
{
    internal static readonly DiagnosticTrail Trace = new();
    private static readonly DateTime Started = DateTime.UtcNow;

    internal static void Mark(Probe point, int? http = null, int? ret = null) => Trace.Add(point, null, http, ret);

    internal static void Fatal(Probe point, Exception? error)
    {
        if (error == null) return;
        try { Trace.SaveCrash(LocalProfile.Root, point, error); }
        catch (Exception) { }
    }

    internal static string CompactFailure(LocalIssue issue)
    {
        var brief = FailureReport(issue);
        try
        {
            var entries = Trace.Snapshot();
            var fault = entries.LastOrDefault(e => e.Error != null)?.Error;
            var detail = fault == null ? "" : DiagnosticTrail.Detail(fault);
            var phases = string.Join(" → ", entries.TakeLast(4).Select(e => e.Point));
            return $"{brief}\n构建 {DiagnosticTrail.Build:N}\n最后步骤 {phases}" +
                (fault == null ? "" : "\n" + detail[..Math.Min(360, detail.Length)]);
        }
        catch (Exception) { return brief; }
    }

    internal static string DeepFailure(LocalIssue issue)
    {
        var basic = FailureReport(issue);
        try
        {
            return Render(basic, Trace.Snapshot(), fatal: issue);
        }
        catch (Exception) { return basic; }
    }

    internal static string FileVersion(string path)
    {
        try
        {
            if (!File.Exists(path)) return "未找到";
            var v = FileVersionInfo.GetVersionInfo(path);
            return v.FileMajorPart + v.FileMinorPart + v.FileBuildPart + v.FilePrivatePart == 0
                ? "无版本号" : $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}";
        }
        catch (Exception) { return "无法读取"; }
    }

    internal static string Disk(string path)
    {
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(path))!;
            if (!Path.IsPathFullyQualified(path) || root.StartsWith(@"\\", StringComparison.Ordinal)) return "未检测";
            var drive = new DriveInfo(root);
            if (drive.DriveType != DriveType.Fixed) return "未检测";
            return (drive.AvailableFreeSpace / (1024 * 1024)) switch
            {
                < 100 => "不足 100 MB", < 1024 => "不足 1 GB", < 5120 => "1–5 GB", _ => "至少 5 GB"
            };
        }
        catch (Exception) { return "未检测"; }
    }

    internal static string ReadDatabase(string path)
    {
        try
        {
            if (!File.Exists(path)) return "未找到或不可访问";
            if (new FileInfo(path).Length == 0) return "文件为空";
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private,
                Pooling = false, DefaultTimeout = 1
            }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "PRAGMA trusted_schema=OFF; SELECT 1 FROM sqlite_schema WHERE type='table' AND name='Settings' LIMIT 1";
            return cmd.ExecuteScalar() == null ? "未找到设置表" : "表结构可读取";
        }
        catch (SqliteException e) { return $"SQLite={e.SqliteErrorCode}/{e.SqliteExtendedErrorCode} {Advice(Identify(e)).Code}"; }
        catch (Exception e) { return Advice(Identify(e)).Code; }
    }

    internal static string PluginAdvice(bool liteMode, LocalPluginStatus main, LocalPluginStatus lite)
    {
        var chosen = liteMode ? lite : main;
        var label = liteMode ? "轻量插件" : "主插件";
        if (chosen.Trust == null || !chosen.Configured)
            return $"{label}文件或配置不齐。可先关闭「启用注入」普通启动，备份设置后用完整安装包修复。";
        if (chosen.Trust is PluginTrustState.InvalidOfficial or PluginTrustState.Invalid or PluginTrustState.Changed)
            return $"{label}校验异常。先停用，保留配置，核对来源后用可信完整包修复。";
        if (chosen.Disabled || chosen.Trust == PluginTrustState.Untrusted)
            return $"{label}未启用或未确认信任。先普通启动，核实来源前保持停用。";
        return "静态检查未发现当前模式插件缺失。若游戏异常，先关闭「启用注入」普通启动作对照。";
    }

    internal static string? BetterGIAdvice(Probe outcome) => outcome switch
    {
        Probe.BetterGI协议未注册 => "Windows 未找到 BetterGI 的启动方式。请先手动打开 BetterGI，确认已注册启动协议。游戏可继续运行。",
        Probe.BetterGI启动失败 => "请手动打开 BetterGI，检查是否能正常启动。游戏可继续运行。",
        _ => null
    };

    // Use only the latest attempt per operation. Older evidence stays in the timeline.
    internal static IEnumerable<string> Suggestions(DiagnosticTrail.Entry[] events)
    {
        if (events.Any(e => e.Point == Probe.导入任务占用))
            yield return "已有旧数据导入或备份任务。等当前任务完成后再重试，不用删除旧数据。";
        var start = Array.FindLastIndex(events, e => e.Point == Probe.签到开始);
        var check = events.Skip(start + 1).Where(e => e.Point is >= Probe.无可用登录凭据 and <= Probe.签到结束
            or >= Probe.社区刷新登录 and <= Probe.签到记录写入失败).ToArray();
        if (start >= 0 || check.Length != 0)
        {
            var community = check.Where(e => e.Point is >= Probe.社区查询 and <= Probe.社区复查未知
                or >= Probe.社区刷新登录 and <= Probe.社区查询需登录).ToArray();
            if (check.Any(e => e.Point == Probe.签到记录写入失败))
                yield return "本机未能保存签到记录。请检查数据目录和剩余空间，已有签到结果不受影响。";
            if (check.Any(e => e.Point is Probe.无可用登录凭据 or Probe.无选中账号))
                yield return "签到未进入提交。先核对当前账号和批量签到的启用范围，不要清空账号。";
            if (check.Any(e => (e.Http ?? e.Error?.Http) == 429 || e.Ret == -500004 || e.Point == Probe.游戏本地限流))
                yield return "签到遇到限流。暂停连续重试，稍后在官方应用核实当天结果。";
            if (check.Any(e => e.Point == Probe.签到结束 && e.Error != null))
                yield return "签到流程提前结束。先核实当天状态，再决定是否重试，保留当前登录信息。";
            if (community.Any(e => e.Point == Probe.社区复查已签))
                yield return "社区复查已确认签到。该次无需重复提交，也不必因先前返回码重新登录。";
            if (community.Any(e => e.Point == Probe.社区状态未知))
                yield return "社区查询没有取得可用状态，该次尚未提交。先在米游社查看当日状态。";
            if (community.Any(e => e.Point == Probe.社区复查未知))
                yield return "有社区提交结果未确认。先在米游社核实当天状态，避免重复提交。";
            if (community.Any(e => e.Point == Probe.社区复查未签))
                yield return "有社区复查仍为未签。先在米游社完成当天签到，再核对社区登录状态。";
            if (community.Any(e => e.Point == Probe.社区刷新已恢复))
                yield return "自动刷新后已能查询社区状态。是否完成签到请看提交或复查结果。";
            if (community.Any(e => e.Point is Probe.社区凭据不全 or Probe.社区查询需登录))
                yield return "社区登录资料不全或状态查询未获授权。可在米游社手动签到，再在启动器中重新登录该账号。";
            if (community.Any(e => e.Ret is 1028 or 1034))
                yield return "社区遇到验证步骤。若最终仍未完成，请在米游社内确认。";
            if (check.Any(e => e.Error?.Kind == DiagnosticTrail.Kind.超时或取消))
                yield return "有请求被取消或超时。请先确认服务端是否已签到，避免重复提交。";
            if (check.Any(e => e.Point == Probe.云游戏凭据不全))
                yield return "云游戏缺少登录资料。可先关闭云游戏签到，保留其他签到项。";
            if (check.Any(e => e.Point is >= Probe.游戏角色 and <= Probe.游戏奖励 && e.Ret is -100 or 10001))
                yield return "游戏签到遇到登录响应。先看后续刷新与最终结果，仍失败时可用官方应用签到。";
            if (check.Any(e => (e.Http ?? e.Error?.Http) is >= 500 || e.Error?.Kind is DiagnosticTrail.Kind.网络 or DiagnosticTrail.Kind.套接字 or DiagnosticTrail.Kind.超时))
                yield return "签到链路出现网络或服务异常。先保留登录状态，稍后核实结果。";
        }

        var launchEvents = events.Skip(Array.FindLastIndex(events, e => e.Point == Probe.启动游戏) + 1).ToArray();
        var betterGI = launchEvents.LastOrDefault(e => e.Point is >= Probe.BetterGI未启用 and <= Probe.BetterGI启动失败);
        if (betterGI != null && BetterGIAdvice(betterGI.Point) is { } advice)
            yield return advice;
        if (launchEvents.Any(e => e.Point is Probe.未找到可用插件 or Probe.缺少启动组件))
            yield return "已转普通启动。检查所选模式的文件和版本兼容性，先保留配置。";
        var launch = events.LastOrDefault(e => e.Point is >= Probe.启动游戏 and <= Probe.游戏启动异常)?.Point;
        if (launch != null)
            yield return launch switch
            {
                Probe.游戏路径无效 or Probe.找不到游戏程序 or Probe.多个游戏程序 or Probe.游戏配置读取失败 =>
                    "游戏路径或配置检查未通过。先用官方启动器检查游戏文件，再重新选择游戏目录。",
                Probe.插件信任拦截 or Probe.插件冲突 =>
                    "本地插件检查阻止启动。先关闭「启用注入」，不必放宽信任或删除数据。",
                Probe.等待进程超时 or Probe.启动请求失败 or Probe.游戏启动异常 =>
                    "本次未能确认游戏正常启动。先检查是否已在运行，再试普通启动或官方启动器。",
                Probe.已检测到游戏进程 => "已检测到进程，不代表游戏已进入、插件已生效或达到目标帧率。",
                Probe.启动取消 => "本次启动已取消。",
                _ => "启动流程尚未记录最终结果。"
            };
        if (events.Any(e => e.Point == Probe.账号存储异常))
            yield return "账号存储出现异常。检查数据盘及目录权限，暂勿重置账号。";
        var fault = events.LastOrDefault(e => e.Error != null);
        if (fault?.Error != null && fault.Point is not (>= Probe.签到开始 and <= Probe.签到结束))
            yield return $"最近异常发生在「{fault.Point}」。{Advice(fault.Error.Issue).Action}";
    }

    internal static string Render(string summary, DiagnosticTrail.Entry[] events, string? checks = null,
        string? previous = null, LocalIssue? fatal = null, string? history = null)
    {
        var report = new StringBuilder();
        report.AppendLine($"【芙卡洛斯诊断 D1】{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC")
            .AppendLine($"构建 {DiagnosticTrail.Build:N}  .NET {Environment.Version}  会话始于 {Started:MM-dd HH:mm:ss} UTC")
            .AppendLine(summary);
        if (checks != null) report.AppendLine(checks);
        report.AppendLine("【临时处理建议，不自动执行】");
        if (fatal.HasValue) report.AppendLine(Advice(fatal.Value).Action);
        var advice = Suggestions(events).Distinct().ToArray();
        foreach (var line in advice) report.AppendLine(line);
        if (!fatal.HasValue && advice.Length == 0)
            report.AppendLine("本次未记录可进一步判断的失败。请补充出错前的操作、期望结果和实际现象。");

        report.AppendLine("【本次进程时间线】相对启动毫秒，保留启动节点和最近 32 条。批量签到可能涉及不同账号。");
        var verbose = events.Where(e => e.Error != null).TakeLast(3).ToHashSet();
        foreach (var item in events)
        {
            report.Append('+').Append(item.Milliseconds).Append("ms ").Append(item.Point);
            if (item.Ordinal.HasValue) report.Append(" #").Append(item.Ordinal);
            if (item.Http.HasValue) report.Append(" HTTP=").Append(item.Http);
            if (item.Ret.HasValue) report.Append(" retcode=").Append(item.Ret);
            if (item.Error != null)
                report.Append(' ').Append(DiagnosticTrail.Detail(item.Error, verbose.Contains(item)));
            report.AppendLine();
        }
        if (history != null) report.AppendLine("【本机签到记录 · 最近 8 条及分组统计】").AppendLine(history);
        if (previous != null) report.AppendLine("【七天内最近一次致命异常，可能与本次无关】").AppendLine(previous);
        report.Append("【结束】未包含账号、路径、请求内容或日志原文。");
        return report.ToString();
    }
}
