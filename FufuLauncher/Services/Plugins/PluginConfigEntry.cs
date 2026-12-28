/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Text;

namespace FufuLauncher.Services;

internal static class PluginConfigEntry
{
    // Only fill missing local metadata. Keep the author's DLL choice and other INI sections.
    public static void EnsureConfigFileEntry(string pluginDir, string? dllFileName = null)
    {
        if (!Directory.Exists(pluginDir)) return;

        var configPath = Path.Combine(pluginDir, "config.ini");
        var exists = File.Exists(configPath);
        var lines = exists ? File.ReadAllLines(configPath, Encoding.UTF8).ToList() : new List<string>();
        var general = lines.FindIndex(line => line.Trim().Equals("[General]", StringComparison.OrdinalIgnoreCase));
        int emptyEntry = -1;
        int end = general + 1;
        if (general >= 0)
        {
            for (; end < lines.Count; end++)
            {
                var line = lines[end].Trim();
                if (line.StartsWith('[') && line.EndsWith(']')) break;
                var separator = line.IndexOf('=');
                if (separator < 1 || !line[..separator].Trim().Equals("File", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!string.IsNullOrWhiteSpace(line[(separator + 1)..])) return;
                if (emptyEntry < 0) emptyEntry = end;
            }
        }

        var dllName = string.IsNullOrWhiteSpace(dllFileName)
            ? Path.GetFileName(Directory.EnumerateFiles(pluginDir, "*.dll").FirstOrDefault())
            : dllFileName;
        if (string.IsNullOrWhiteSpace(dllName)) return;
        var entry = $"File = {dllName}";
        if (!exists)
            lines.AddRange(["[General]", $"Name = {new DirectoryInfo(pluginDir).Name}", entry]);
        else if (general < 0)
            lines.InsertRange(0, ["[General]", entry, ""]);
        else if (emptyEntry >= 0)
            lines[emptyEntry] = entry;
        else
            lines.Insert(end, entry);

        File.WriteAllLines(configPath, lines, Encoding.UTF8);
    }
}
