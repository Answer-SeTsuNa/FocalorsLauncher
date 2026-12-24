using System.Text.Json;

namespace FufuLauncher.Helpers;

public sealed class MigrationSourceException : IOException
{
    public MigrationSourceException(string message, Exception? inner = null) : base(message, inner) { }
}

internal sealed class MigrationBusyException : IOException { }

internal sealed record MigrationAdvice(string Reason, string Action, bool AllowFresh = true, bool AllowLocation = false)
{
    internal static MigrationAdvice Describe(Exception error)
    {
        bool source = error is MigrationSourceException;
        Exception cause = error.InnerException ?? error;
        int code = cause.HResult & 0xFFFF;
        if (cause is MigrationBusyException)
            return new("另一个启动器还在运行", "请从任务栏右下角的托盘退出其他芙芙或芙卡洛斯启动器，再点「重试」。", false);
        if (cause is IOException && code is 32 or 33)
            return new("其他程序正在使用旧版文件", "请在任务栏右下角右击旧版启动器图标，选择「退出」。\n关闭其他占用旧版文件的程序后，点「重试」。");
        if (cause is UnauthorizedAccessException or System.Security.SecurityException || cause is IOException && code == 5)
            return new("启动器没有权限读写部分文件", "请先退出旧版启动器，再点「重试」。\n若仍无法导入，请检查当前账户是否有权读取旧数据和保存新配置。");
        if (cause is IOException && code is 39 or 112)
            return new("可用磁盘空间不足", "导入时需要为旧数据创建安全副本。请先清理系统盘上的其他文件，再点「重试」。", false);
        if (cause is FileNotFoundException)
            return new("旧版数据缺少必要文件", "请等旧数据复制或同步完成后，再点「重试」。\n如果有完整备份，也可以选择备份文件夹。", true, true);
        if (cause is DirectoryNotFoundException or DriveNotFoundException)
            return new("暂时找不到旧版数据", "如果旧数据在移动硬盘上，请接好硬盘再点「重试」。\n如果移动过文件夹，请点「指定旧数据位置」。", true, true);
        if (source)
            return new("无法识别旧版保存的数据位置", "请确认旧版数据仍在这台电脑上。如果知道它现在存放在哪里，也可以指定新位置。", true, true);
        if (cause is System.Security.Cryptography.CryptographicException)
            return new("暂时无法保护旧数据的备份", "请确认正在使用自己的 Windows 账户，重新登录 Windows 后再试。");
        if (cause is PathTooLongException)
            return new("旧数据中有文件的路径太长", "可以将旧数据完整复制到路径较短的文件夹，再指定该位置。", true, true);
        if (cause is InvalidDataException)
            return new("无法确认旧数据副本是否完整", "请关闭旧版启动器，确认旧数据已完整同步且没有链接到其他位置，再点「重试」。");
        return new("这次没能导入旧版数据", "请退出旧版启动器，确认数据所在的磁盘已连接且有足够空间，再点「重试」。");
    }
}

public static class MigrationSource
{
    public static string Resolve(string original, string? selectedDirectory = null)
    {
        try
        {
            string? path = selectedDirectory;
            if (path == null)
            {
                var config = Path.Combine(original, "Settings", "paths.json");
                if (!File.Exists(config))
                {
                    path = Path.Combine(original, "Data");
                    if (!Directory.Exists(path)) return path;
                }
                else
                {
                    using var document = JsonDocument.Parse(File.ReadAllText(config));
                    path = document.RootElement.GetProperty("DataDir").GetString();
                }
            }
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
                throw new ArgumentException("无法识别旧版数据位置。");
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.Directory) == 0)
                    throw new DirectoryNotFoundException();
            }
            catch (FileNotFoundException) { throw new DirectoryNotFoundException(); }
            if ((File.GetAttributes(Path.Combine(path, "LocalSettings.db")) & FileAttributes.Directory) != 0)
                throw new FileNotFoundException();
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or
            KeyNotFoundException or InvalidOperationException or ArgumentException or NotSupportedException)
        {
            throw new MigrationSourceException("暂时无法读取旧版数据。", ex);
        }
    }
}
