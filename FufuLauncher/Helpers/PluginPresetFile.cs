using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace FufuLauncher.Helpers;

using Sections = Dictionary<string, Dictionary<string, string>>;

/// <summary>Portable settings contain values only. Never accept filenames, IDs, plugin metadata or code.</summary>
internal static class PluginPresetFile
{
    internal const int MaxNameLength = 48;
    internal const int MaxBytes = 256 * 1024;
    private const string Format = "FocalorsLauncher.Preset";
    private const string Plugin = "FuFuPlugin";
    private const int Version = 1;
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    internal sealed record Import(string Name, Sections Settings, int ImportedCount);

    internal static bool IsValidName(string? name) => !string.IsNullOrWhiteSpace(name) &&
        name.Trim().Length <= MaxNameLength && !name.Any(UnsafeCharacter);

    private static bool UnsafeCharacter(char c) => char.IsControl(c) ||
        char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or
            UnicodeCategory.ParagraphSeparator;

    internal static string UniqueName(string? name, IEnumerable<string> existing)
    {
        var stem = IsValidName(name) ? name!.Trim() : "默认预设";
        var names = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(stem)) return stem;
        for (int i = 2; ; i++)
        {
            var suffix = $" ({i})";
            var length = Math.Min(stem.Length, MaxNameLength - suffix.Length);
            if (char.IsHighSurrogate(stem[length - 1])) length--;
            var candidate = stem[..length].TrimEnd() + suffix;
            if (!names.Contains(candidate)) return candidate;
        }
    }

    // Only entries before the developer section in the bundled template can cross the file boundary.
    internal static Sections Defaults(Sections template)
    {
        var result = new Sections(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, section) in template)
        {
            if (key.Equals("DEV", StringComparison.OrdinalIgnoreCase)) break;
            if (key.Equals("General", StringComparison.OrdinalIgnoreCase)) continue;
            if (!section.ContainsKey("Type") || !section.ContainsKey("Value")) continue;
            result.Add(key, new Dictionary<string, string>(section, StringComparer.OrdinalIgnoreCase));
        }
        if (result.Count == 0) throw new InvalidDataException("缺少本地默认设置。");
        return result;
    }

    internal static byte[] Export(string name, Sections data, Sections template)
    {
        if (!IsValidName(name)) throw new InvalidDataException("预设名称无效。");
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (section, definition) in Defaults(template))
        {
            if (data.TryGetValue(section, out var entry) && entry.TryGetValue("Value", out var value))
                settings[section] = CheckedValue(section, definition["Type"], value);
        }
        if (settings.Count == 0) throw new InvalidDataException("没有可导出的设置。");
        var content = JsonSerializer.SerializeToUtf8Bytes(new
        {
            format = Format, version = Version, plugin = Plugin, name = name.Trim(), settings
        }, WriteOptions);
        if (content.Length > MaxBytes) throw new InvalidDataException("预设文件过大。");
        return content;
    }

    internal static Import Read(string path, Sections template)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length is <= 0 or > MaxBytes) throw new InvalidDataException("文件大小无效。");
        var bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);
        return Parse(bytes, template);
    }

    internal static Import Parse(ReadOnlyMemory<byte> bytes, Sections template)
    {
        if (bytes.Length is <= 0 or > MaxBytes) throw new InvalidDataException("文件大小无效。");
        if (bytes.Span.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 3 });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 5 ||
            !root.TryGetProperty("format", out var format) || format.ValueKind != JsonValueKind.String || !format.ValueEquals(Format) ||
            !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out int number) || number != Version ||
            !root.TryGetProperty("plugin", out var plugin) || plugin.ValueKind != JsonValueKind.String || !plugin.ValueEquals(Plugin) ||
            !root.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || !IsValidName(name.GetString()) ||
            !root.TryGetProperty("settings", out var settings) || settings.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("不支持的预设格式。");

        var result = Defaults(template);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in settings.EnumerateObject())
        {
            if (!seen.Add(property.Name) || !result.TryGetValue(property.Name, out var definition) ||
                property.Value.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("预设包含重复或不支持的设置。");
            definition["Value"] = CheckedValue(property.Name, definition["Type"], property.Value.GetString()!);
        }
        if (seen.Count == 0) throw new InvalidDataException("预设为空。");
        return new Import(name.GetString()!.Trim(), result, seen.Count);
    }

    private static string CheckedValue(string section, string type, string value)
    {
        if (value is null || value.Length > 512 || value.Any(UnsafeCharacter))
            throw new InvalidDataException("无效的设置值。");
        var key = section.ToUpperInvariant();
        if (type.Equals("bool", StringComparison.OrdinalIgnoreCase))
        {
            if (value is "0" or "1") return value;
            if (bool.TryParse(value, out bool flag)) return flag ? "1" : "0";
            throw new InvalidDataException("开关值无效。");
        }
        if (key == "CUSTOMTITLETEXT" && type.Equals("string", StringComparison.OrdinalIgnoreCase)) return value;

        var valid = type.ToLowerInvariant() switch
        {
            "key" => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var k) && k is >= 1 and <= 255,
            "int" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) &&
                key switch
                {
                    "RAINBOWDAMAGEMODE" => i is 0 or 1,
                    "RAINBOWFIXEDCOLORIDX" => i is >= 0 and <= 7,
                    "TARGETFPS" => i is >= 1 and <= 100000,
                    _ => true
                },
            "float" or "string" => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)
                && float.IsFinite(f) && key switch
                {
                    "CAMERAOFFSETX" => f is >= -5 and <= 5,
                    "CAMERAOFFSETY" => f is >= -1.5f and <= 5,
                    "CAMERAOFFSETZ" => f is >= -3 and <= 5,
                    "RENDERSCALEVALUE" => f >= 0.01f,
                    _ => true
                },
            _ => false
        };
        if (!valid) throw new InvalidDataException("数值格式或范围不正确。");
        return value.Trim();
    }

    // Ignore inactive/retired sections and keep the installed plugin's metadata intact.
    internal static Sections ValuesForIni(Sections data, Sections installed)
    {
        var updates = new Sections(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, current) in installed)
        {
            if (key.Equals("DEV", StringComparison.OrdinalIgnoreCase)) break;
            if (key.Equals("General", StringComparison.OrdinalIgnoreCase) ||
                !current.TryGetValue("Value", out var currentValue) ||
                !data.TryGetValue(key, out var source) || source == null ||
                !source.TryGetValue("Value", out var value) || currentValue == value) continue;
            if (value == null || value.Any(UnsafeCharacter)) throw new InvalidDataException("无效的设置值。");
            updates[key] = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Value"] = value };
        }
        return updates;
    }

    internal static bool MergeEditedValues(Sections preset, Sections before, Sections after)
    {
        bool changed = false;
        foreach (var (key, update) in ValuesForIni(after, before))
        {
            var value = update["Value"];
            if (!preset.TryGetValue(key, out var section) || section == null)
                preset[key] = section = new(StringComparer.OrdinalIgnoreCase);
            if (section.GetValueOrDefault("Value") == value) continue;
            section["Value"] = value;
            changed = true;
        }
        return changed;
    }

    internal static void ApplyAndRecord(string iniPath, string directory, string id, Action apply)
        => WithIniRollback(iniPath, () =>
        {
            apply();
            WriteActiveId(directory, id);
        });

    // Both switching presets and editing one value must leave the INI and its JSON in sync.
    internal static void WithIniRollback(string iniPath, Action operation)
    {
        var previous = File.ReadAllBytes(iniPath);
        try
        {
            operation();
        }
        catch
        {
            if (!File.Exists(iniPath) || !previous.AsSpan().SequenceEqual(File.ReadAllBytes(iniPath)))
                WriteAtomic(iniPath, previous);
            throw;
        }
    }

    internal static string ReplaceIniValue(string line, string value)
    {
        int start = line.IndexOf('=') + 1;
        while (start < line.Length && char.IsWhiteSpace(line[start])) start++;
        int end = line.Length;
        while (end > start && char.IsWhiteSpace(line[end - 1])) end--;
        return line[..start] + value + line[end..];
    }

    // A preset round trip should not add a BOM, reformat unrelated lines or append a blank line.
    internal static byte[] EncodeIni(byte[] original, IReadOnlyList<string> lines)
    {
        using var reader = new StreamReader(new MemoryStream(original), new UTF8Encoding(false), true);
        var text = reader.ReadToEnd();
        var encoding = reader.CurrentEncoding;
        var result = new StringBuilder(text.Length);
        var newline = Environment.NewLine;
        int pos = 0;
        for (int i = 0; i < lines.Count; i++)
        {
            result.Append(lines[i]);
            int next = text.AsSpan(pos).IndexOfAny('\r', '\n');
            if (next >= 0)
            {
                pos += next;
                int length = text[pos] == '\r' && pos + 1 < text.Length && text[pos + 1] == '\n' ? 2 : 1;
                newline = text.Substring(pos, length);
                pos += length;
            }
            if (i < lines.Count - 1 || text.EndsWith('\n') || text.EndsWith('\r'))
                result.Append(newline);
        }
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(result.ToString())];
    }

    internal static void WriteAtomic(string path, byte[] content)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(content);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, fullPath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static void WriteJson<T>(string path, T data) =>
        WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(data, WriteOptions));

    internal static void WriteActiveId(string directory, string id) =>
        WriteJson(Path.Combine(directory, "active_state.json"), new { ActiveId = id });
}
