namespace FufuLauncher.Helpers;

/// <summary>Files represented by a loaded settings page, including the active preset selection.</summary>
internal sealed class PluginSettingsFiles
{
    private readonly Dictionary<string, (long Length, long Written)> _files = new(StringComparer.OrdinalIgnoreCase);

    private void Record(FileInfo file) =>
        _files[file.FullName] = (file.Exists ? file.Length : -1, file.LastWriteTimeUtc.Ticks);

    public static PluginSettingsFiles? Capture(string ini, string dll, string presets, string? legacySubfolder)
    {
        try
        {
            var config = new FileInfo(ini);
            if (!config.Exists) return null;
            var files = new PluginSettingsFiles();
            files.Record(config);
            files.Record(new FileInfo(dll));
            foreach (var preset in new DirectoryInfo(presets).EnumerateFiles("*.json"))
                files.Record(preset);
            if (legacySubfolder != null)
            {
                var legacy = new DirectoryInfo(Path.Combine(presets, legacySubfolder));
                if (legacy.Exists)
                    foreach (var preset in legacy.EnumerateFiles("*.json"))
                        files.Record(preset);
            }
            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A normal reload can show the existing recovery UI.
            return null;
        }
    }

    public bool Matches(PluginSettingsFiles? current) =>
        current != null && current._files.Count == _files.Count &&
        _files.All(pair => current._files.TryGetValue(pair.Key, out var stamp) && stamp == pair.Value);

    // Only advance the files saved by this page. Leave unrelated external edits visible.
    public void RecordSave(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.Exists && _files.ContainsKey(file.FullName)) Record(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _files.Clear();
        }
    }
}
