using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FufuLauncher.Models;

namespace FufuLauncher.Helpers;

// Append only: these enums are part of the v1 local file format.
internal enum CheckinOutcome
{
    Disabled, Submitted, Already, Skipped, Partial, Failed, Pending, Reconciled,
    LoginMissing, QueryLogin, QueryFailed, SubmitLogin, Verification
}

internal enum CheckinRefresh { None, Updated, Restored, Failed }

// The account list predates the journal. Bad optional metadata must not make an
// otherwise valid account list unreadable. An empty key starts a fresh series.
internal sealed class CheckinSeriesConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String && reader.TryGetGuid(out var value)) return value;
        reader.Skip();
        return Guid.Empty;
    }

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}

// The random observation key changes on a new login. It is never shown or copied.
// No fields accept arbitrary strings, exception text, user IDs or session material.
internal sealed record CheckinObservation(Guid Series, DateTimeOffset Utc, bool Automatic,
    CheckinOutcome Game, CheckinOutcome Community, CheckinRefresh GameRefresh, CheckinRefresh CommunityRefresh,
    int? QueryCode, int? SubmitCode)
{
    [JsonIgnore]
    internal DateTime Local => Utc.ToOffset(TimeSpan.FromHours(8)).DateTime;
}

internal static class CheckinHistory
{
    internal const string FileName = "CheckinHistory.v1.json";
    internal const int Days = 90;
    internal const int Limit = 1024;
    private const int MaxBytes = 512 * 1024;

    private static CheckinOutcome Outcome(CheckinTypeResult result, bool community)
    {
        if (!result.Executed) return CheckinOutcome.Disabled;
        if (result.Observation is { } observed) return observed;
        if (result.PendingCount > 0) return CheckinOutcome.Pending;
        if (result.FailCount > 0 || !result.Success) return CheckinOutcome.Failed;
        if (result.SuccessCount > 0) return CheckinOutcome.Submitted;
        return community && result.SkippedCount > 0 ? CheckinOutcome.Already : CheckinOutcome.Skipped;
    }

    // Only known branches are useful across launches. Unknown service
    // values stay in the existing volatile timeline.
    private static int? KnownCode(int? code) => code is 0 or 1008 or 1028 or 1034 or -100 or 10001 or -500004 ? code : null;

    internal static CheckinObservation Capture(Guid series, bool automatic, UnifiedCheckinResult result, DateTimeOffset now) =>
        new(series, now.ToUniversalTime(), automatic, Outcome(result.GameResult, false), Outcome(result.CommunityResult, true),
            result.GameResult.Refresh, result.CommunityResult.Refresh,
            KnownCode(result.CommunityResult.QueryCode), KnownCode(result.CommunityResult.SubmitCode));

    private static string CheckedPath(string root)
    {
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new DirectoryNotFoundException();
        var path = Path.Combine(root, FileName);
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException();
        return path;
    }

    private static bool Valid(CheckinObservation? item, DateTimeOffset now) => item != null &&
        item.Series != Guid.Empty && item.Utc.Offset == TimeSpan.Zero && item.Utc <= now &&
        item.Local.Date >= now.ToOffset(TimeSpan.FromHours(8)).Date.AddDays(1 - Days) &&
        Enum.IsDefined(item.Game) && Enum.IsDefined(item.Community) &&
        Enum.IsDefined(item.GameRefresh) && Enum.IsDefined(item.CommunityRefresh) &&
        KnownCode(item.QueryCode) == item.QueryCode && KnownCode(item.SubmitCode) == item.SubmitCode;

    private static CheckinObservation[] Load(string path, DateTimeOffset now)
    {
        if (!File.Exists(path)) return [];
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length is <= 0 or > MaxBytes) throw new InvalidDataException();
        var records = JsonSerializer.Deserialize<CheckinObservation[]>(file) ?? throw new InvalidDataException();
        return records.Where(x => Valid(x, now)).OrderBy(x => x.Utc).TakeLast(Limit).ToArray();
    }

    // The unified check-in gate serializes writers. Diagnostics must never
    // turn a successful sign-in into a failure.
    internal static Task RecordAsync(CheckinObservation item) => Task.Run(() =>
    {
        try
        {
            if (TryAppend(LocalProfile.Root, item, DateTimeOffset.UtcNow)) return;
        }
        catch (Exception) { }
        LocalDiagnostics.Mark(Probe.签到记录写入失败);
    });

    internal static bool TryAppend(string root, CheckinObservation item, DateTimeOffset now)
    {
        try
        {
            if (!Valid(item, now)) return false;
            string path = CheckedPath(root);
            CheckinObservation[] old;
            try { old = Load(path, now); }
            catch (Exception e) when (e is JsonException or InvalidDataException)
            {
                // Preserve the damaged file locally without ever including it in a report.
                File.Move(path, path + ".damaged", overwrite: true);
                old = [];
            }
            var rows = old.Append(item).TakeLast(Limit).ToArray();
            LocalSnapshots.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(rows));
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static (string View, string Report) Read(string root, DateTimeOffset now)
    {
        try
        {
            var rows = Load(CheckedPath(root), now);
            if (rows.Length == 0) return ("还没有签到记录。下次自动或手动签到后，可在这里查看结果。", "暂无记录");
            return (Format(rows, compact: false), Format(rows, compact: true));
        }
        catch (Exception)
        {
            return ("暂时无法读取签到记录。请检查本地数据目录后重试，签到功能仍可使用。", "记录暂时不可读");
        }
    }

    private static string Describe(CheckinOutcome result) => result switch
    {
        CheckinOutcome.Disabled => "未执行", CheckinOutcome.Submitted => "提交成功",
        CheckinOutcome.Already => "此前已签", CheckinOutcome.Skipped => "已跳过",
        CheckinOutcome.Partial => "部分成功", CheckinOutcome.Pending => "待确认",
        CheckinOutcome.Reconciled => "复查已签", CheckinOutcome.LoginMissing => "登录资料不全",
        CheckinOutcome.QueryLogin => "查询需登录", CheckinOutcome.QueryFailed => "查询失败",
        CheckinOutcome.SubmitLogin => "提交需登录", CheckinOutcome.Verification => "需要验证",
        _ => "失败"
    };

    private static string RefreshText(CheckinRefresh refresh) => refresh switch
    {
        CheckinRefresh.Updated => "（已刷新）",
        CheckinRefresh.Restored => "（刷新后查询成功）",
        CheckinRefresh.Failed => "（刷新未恢复）",
        _ => ""
    };

    private static string Format(CheckinObservation[] rows, bool compact)
    {
        var text = new StringBuilder();
        var newestFirst = Enumerable.Reverse(rows);
        var groups = newestFirst.GroupBy(x => x.Series).ToArray();
        var labels = groups.Select((g, i) => (g.Key, Number: i + 1)).ToDictionary(x => x.Key, x => x.Number);
        string Label(Guid key) => groups.Length > 1 ? $"第{labels[key]}组 " : "";
        text.AppendLine($"近 {Days} 天 · 北京时间 · 仅统计本机提交成功的天数");
        if (!compact && rows.Any(row => row.Game == CheckinOutcome.Already || row.Community == CheckinOutcome.Already))
            text.AppendLine("「此前已签」表示当天已完成，本次未重复提交。");
        if (groups.Length > 1) text.AppendLine("不同账号或重新登录后分组统计，最近使用的排在前面。");
        foreach (var group in groups.Take(compact ? 3 : groups.Length))
        {
            var signed = group.Where(x => x.Community == CheckinOutcome.Submitted).ToArray();
            static int CountDays(IEnumerable<CheckinObservation> items) => items.Select(x => x.Local.Date).Distinct().Count();
            var start = group.Last().Local.Date;
            var end = group.First().Local.Date;
            var period = start == end ? $"{start:yyyy-MM-dd}" : $"{start:yyyy-MM-dd} 至 {end:yyyy-MM-dd}";
            if (!compact) text.AppendLine();
            text.AppendLine($"{Label(group.Key)}{period} · 有记录 {CountDays(group)} 天");
            text.AppendLine($"游戏 {CountDays(group.Where(x => x.Game == CheckinOutcome.Submitted))} 天 · 社区 {CountDays(signed)} 天（自动 {CountDays(signed.Where(x => x.Automatic))} 天）");
            if (signed.Length > 0)
            {
                var span = (signed[0].Local.Date - start).Days;
                text.AppendLine($"最近社区提交成功 {signed[0].Local:MM-dd HH:mm}" +
                    (span > 0 ? $" · 距首条记录 {span} 天" : ""));
            }
            if (group.LastOrDefault(x => x.Community == CheckinOutcome.SubmitLogin) is { } first)
                text.AppendLine($"首次社区提交需登录 {first.Local:MM-dd HH:mm}");
        }
        if (compact && groups.Length > 3) text.AppendLine("更多分组见本机签到记录。");
        text.AppendLine();
        foreach (var row in newestFirst.Take(compact ? 8 : Limit))
        {
            text.Append($"{row.Local:MM-dd HH:mm} {Label(row.Series)}{(row.Automatic ? "自动" : "手动")} · ");
            text.Append($"游戏{Describe(row.Game)}{RefreshText(row.GameRefresh)} · 社区{Describe(row.Community)}{RefreshText(row.CommunityRefresh)}");
            if (compact && row.QueryCode is not (null or 0)) text.Append($" 查询 {row.QueryCode}");
            if (compact && row.SubmitCode is not (null or 0)) text.Append($" 提交 {row.SubmitCode}");
            text.AppendLine();
        }
        return text.ToString().TrimEnd();
    }
}
