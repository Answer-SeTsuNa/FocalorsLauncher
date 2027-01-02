namespace FufuLauncher.Helpers;

// Listing targets must not create INIs, change DLL state or run the manager's trust/version checks.
internal static class PluginConfigCatalog
{
    internal sealed record Target(string Folder, string BinaryPath, string ConfigPath, string Name,
        string Developer, string Description, DateTime Modified);

    internal static FileInfo? FindConfig(DirectoryInfo directory) =>
        directory.EnumerateFiles("config.ini").FirstOrDefault() ?? directory.EnumerateFiles("*.ini").FirstOrDefault();

    internal static FileInfo? FindBinary(DirectoryInfo directory) =>
        directory.EnumerateFiles("*.dll").FirstOrDefault() ??
        directory.EnumerateFiles("*.dll.disabled").FirstOrDefault() ??
        directory.EnumerateFiles("*.disabled").FirstOrDefault();

    internal static IReadOnlyList<Target> Scan(string root)
    {
        var result = new List<Target>();
        var plugins = new DirectoryInfo(root);
        if (!IsLocal(plugins)) return result;

        foreach (var dir in plugins.GetDirectories())
        {
            try
            {
                if (!IsLocal(dir) || FindConfig(dir) is not { } config || !IsLocal(config) ||
                    FindBinary(dir) is not { } binary || !IsLocal(binary)) continue;

                var info = ReadInfo(config.FullName);
                result.Add(new Target(dir.Name, binary.FullName, config.FullName,
                    string.IsNullOrWhiteSpace(info.Name) ? dir.Name : info.Name,
                    info.Developer ?? "", info.Description ?? "", binary.LastWriteTime));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A removed or unreadable plugin shouldn't hide its neighbors.
            }
        }
        return result;
    }

    private static bool IsLocal(FileSystemInfo file) =>
        file.Exists && !file.Attributes.HasFlag(FileAttributes.ReparsePoint);

    internal static bool IsAvailable(Target target)
    {
        var binary = new FileInfo(target.BinaryPath);
        return binary.Directory is { Parent: { } root } dir && IsLocal(root) && IsLocal(dir) &&
               IsLocal(binary) && IsLocal(new FileInfo(target.ConfigPath));
    }

    internal static (string? Name, string? Developer, string? Description) ReadInfo(string? configPath)
    {
        if (string.IsNullOrEmpty(configPath) || !File.Exists(configPath)) return (null, null, null);

        string? name = null;
        string? dev = null;
        string? desc = null;

        try
        {
            bool inGeneralSection = false;
            foreach (var line in File.ReadLines(configPath))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                {
                    inGeneralSection = trimmed.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (!inGeneralSection) continue;
                var parts = trimmed.Split('=', 2);
                if (parts.Length != 2) continue;
                var key = parts[0].Trim();
                var val = parts[1].Trim();
                if (key.Equals("Name", StringComparison.OrdinalIgnoreCase)) name = val;
                else if (key.Equals("Developer", StringComparison.OrdinalIgnoreCase)) dev = val;
                else if (key.Equals("Description", StringComparison.OrdinalIgnoreCase)) desc = val;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, null, null);
        }

        return (name, dev, desc);
    }
}
