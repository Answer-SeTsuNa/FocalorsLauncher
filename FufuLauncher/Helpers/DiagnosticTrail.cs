using System.Diagnostics;
using System.Net.Sockets;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace FufuLauncher.Helpers;

// Only typed evidence crosses the boundary. Never store an exception, its text, an
// HTTP body, account identifiers, command lines, plugin names or path strings.
internal enum Probe
{
    启动, 界面资源, 旧数据导入, 导入任务占用, 界面初始化, 数据目录, 数据备份恢复, 服务初始化, 设置加载, 插件初始化,
    资源检查, 语言和主题, 账号初始化, 主窗口, 激活窗口, 启动完成, 界面异常, 进程异常, 后台任务, 本地操作,
    账号存储异常, 配置保存, 校验组件, 手动备份, 请求恢复, 备份失败, 恢复失败,
    签到开始, 签到项, 无可用登录凭据, 无选中账号, 游戏角色, 游戏状态, 游戏提交, 游戏奖励, 游戏刷新登录, 游戏本地限流, 游戏签到异常,
    社区查询, 社区状态未知, 社区已签, 社区未签, 社区凭据不全, 社区提交, 社区校验, 社区复查已签, 社区复查未签,
    社区复查未知, 社区签到异常, 云游戏凭据不全, 云游戏签到, 签到结束,
    启动游戏, 游戏路径无效, 找不到游戏程序, 多个游戏程序, 游戏配置读取失败, 插件开关关闭, 未找到可用插件, 缺少启动组件, 插件冲突, 插件信任拦截,
    普通启动, 带插件启动, 启动请求失败, 等待游戏进程, 已检测到游戏进程, 等待进程超时, 启动取消, 游戏启动异常,
    // Append only. Previous crash files store the numeric phase.
    社区刷新登录, 社区刷新未恢复, 社区刷新已恢复, 社区查询需登录, 签到记录写入失败,
    BetterGI未启用, BetterGI等待启动, BetterGI启动取消, BetterGI已运行, BetterGI协议未注册, BetterGI启动请求已发送, BetterGI启动失败
}

internal sealed class DiagnosticTrail
{
    internal const int Limit = 32;
    private const int StartupLimit = 18;
    private readonly object _sync = new();
    private readonly long _start = Stopwatch.GetTimestamp();
    private readonly List<Entry> _startup = new();
    private readonly Queue<Entry> _recent = new();
    private bool _ready;
    private static readonly Module Module = typeof(DiagnosticTrail).Module;
    internal static readonly Guid Build = Module.ModuleVersionId;
    internal enum Kind { 无, IO, 权限, 网络, 超时或取消, 超时, 套接字, SQLite, JSON, COM, 数据格式, 取消, 参数, 空引用, 操作无效, 其他 }
    internal sealed record Site(int Token, int Offset);
    internal sealed record Fault(Kind Kind, LocalIssue Issue, int HResult, int? Sqlite, int? Http, Site[] Sites);
    internal sealed record Entry(long Milliseconds, Probe Point, int? Http, int? Ret, Fault? Error, int? Ordinal);
    internal sealed record Crash(Guid Build, DateTime Utc, Probe Phase, Probe Source, Fault Error);
    private static Kind Classify(Exception e) => e switch
    {
        UnauthorizedAccessException => Kind.权限,
        InvalidDataException => Kind.数据格式,
        IOException => Kind.IO,
        TimeoutException => Kind.超时,
        TaskCanceledException => Kind.超时或取消,
        OperationCanceledException => Kind.取消,
        HttpRequestException => Kind.网络,
        SocketException => Kind.套接字,
        SqliteException => Kind.SQLite,
        JsonException => Kind.JSON,
        System.Runtime.InteropServices.COMException => Kind.COM,
        ArgumentException => Kind.参数,
        NullReferenceException => Kind.空引用,
        InvalidOperationException => Kind.操作无效,
        _ => Kind.其他
    };

    private static Site[] Frames(Exception e)
    {
        var sites = new List<Site>();
        try
        {
            foreach (var frame in new StackTrace(e, false).GetFrames())
            {
                if (frame.GetMethod() is not { } method || method.Module != Module) continue;
                sites.Add(new Site(method.MetadataToken, frame.GetILOffset()));
                if (sites.Count == 4) break;
            }
        }
        catch (Exception) { }
        return sites.ToArray();
    }

    private static Fault Describe(Exception error)
    {
        var e = error;
        int? http = null;
        for (int i = 0; i < 8; i++)
        {
            if (e is HttpRequestException { StatusCode: { } status }) http = (int)status;
            if (e is SqliteException || e.InnerException == null) break;
            e = e.InnerException;
        }
        var frames = Frames(e);
        if (frames.Length == 0 && e != error) frames = Frames(error);
        return new(Classify(e), LocalDiagnostics.Identify(error), e.HResult,
            (e as SqliteException)?.SqliteExtendedErrorCode, http, frames);
    }

    internal void Add(Probe point, Exception? error = null, int? http = null, int? ret = null, int? ordinal = null)
    {
        try
        {
            var fault = error == null ? null : Describe(error);
            lock (_sync)
            {
                var item = new Entry((long)Stopwatch.GetElapsedTime(_start).TotalMilliseconds, point,
                    http is >= 100 and <= 599 ? http : null,
                    ret is >= -999999 and <= 999999 ? ret : null, fault, ordinal is > 0 and <= 999 ? ordinal : null);
                if (!_ready && _startup.Count < StartupLimit) _startup.Add(item);
                else
                {
                    if (_recent.Count >= Limit) _recent.Dequeue();
                    _recent.Enqueue(item);
                }
                if (point == Probe.启动完成) _ready = true;
            }
        }
        catch (Exception) { /* A probe cannot fail a user operation. */ }
    }

    internal Entry[] Snapshot()
    {
        lock (_sync) return _startup.Concat(_recent).ToArray();
    }

    private static string FormatSite(Site site)
    {
        try
        {
            // Resolve symbols only from this exact application build, never from a log.
            if ((site.Token >> 24) != 6 || Module.ResolveMethod(site.Token) is not { } method) return "";
            string symbol = $"{method.DeclaringType?.FullName}.{method.Name}".Replace("FufuLauncher.", "");
            return symbol[..Math.Min(110, symbol.Length)] + (site.Offset >= 0 ? $"+IL_{site.Offset:X4}" : "");
        }
        catch (Exception) { return ""; }
    }

    internal static string Detail(Fault f, bool frames = true)
    {
        var stack = frames ? string.Join(" ← ", f.Sites.Take(4).Select(FormatSite).Where(s => s.Length > 0)) : "";
        return $"{LocalDiagnostics.Advice(f.Issue).Code} {f.Kind} HRESULT=0x{f.HResult:X8}" +
            (f.Sqlite is int db ? $" SQLite={db & 255}/{db}" : "") +
            (f.Http is >= 100 and <= 599 ? $" HTTP={f.Http}" : "") +
            (stack.Length > 0 ? "\n  " + stack : "");
    }

    // One crash only. Never create a profile before the migration decision.
    private static string HistoryPath(string root)
    {
        if (!Directory.Exists(root) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new DirectoryNotFoundException();
        string path = Path.Combine(root, "LastFailure.v1.json");
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException();
        return path;
    }

    internal void SaveCrash(string root, Probe source, Exception error)
    {
        try
        {
            var phase = Snapshot().LastOrDefault()?.Point ?? Probe.启动;
            var entry = new Crash(Build, DateTime.UtcNow, phase, source, Describe(error));
            var path = HistoryPath(root);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    JsonSerializer.Serialize(file, entry);
                File.Move(temp, path, true);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception) { }
    }

    internal static string? Previous(string root)
    {
        try
        {
            using var file = File.OpenRead(HistoryPath(root));
            if (file.Length is < 1 or > 4096) return null;
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            var c = JsonSerializer.Deserialize<Crash>(bytes);
            if (c?.Error?.Sites == null || !Enum.IsDefined(c.Phase) || !Enum.IsDefined(c.Source) ||
                !Enum.IsDefined(c.Error.Kind) || !Enum.IsDefined(c.Error.Issue) || c.Error.Sites.Any(x => x == null) ||
                c.Utc.Kind != DateTimeKind.Utc || c.Utc > DateTime.UtcNow || c.Utc < DateTime.UtcNow.AddDays(-7)) return null;
            var same = c.Build == Build;
            return $"{c.Utc:MM-dd HH:mm:ss} UTC {(same ? "同构建" : "其他构建")} 最后节点={c.Phase} {c.Source} " +
                Detail(c.Error, same) + "\n当时建议　" + LocalDiagnostics.Advice(c.Error.Issue).Action;
        }
        catch (Exception) { return null; }
    }
}
