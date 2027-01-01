using System.Globalization;
using System.Text.Json;
using FufuLauncher.Data.Entities;

namespace FufuLauncher.Helpers;

internal static class UigfImport
{
    internal static bool KnownPool(string type) => type is "100" or "200" or "301" or "400" or "302" or "500";

    private static string Text(JsonElement node, string key, string fallback = "")
    {
        if (!node.TryGetProperty(key, out var value)) return fallback;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString()?.Trim() ?? fallback,
            JsonValueKind.Number => value.GetRawText(),
            _ => fallback
        };
    }

    private static string Id(JsonElement node, string key)
    {
        var value = Text(node, key);
        if (value.Length is 0 or > 32 || !value.All(char.IsAsciiDigit) || value.All(c => c == '0'))
            throw new InvalidDataException();
        return value;
    }

    internal static List<GachaLogEntity> Read(JsonElement root)
    {
        var info = root.GetProperty("info");
        var version = Text(info, "version", Text(info, "uigf_version")).TrimStart('v', 'V');
        var rows = new List<GachaLogEntity>();
        if (version.StartsWith("4.", StringComparison.Ordinal))
        {
            foreach (var group in root.GetProperty("hk4e").EnumerateArray())
                Append(group, group.GetProperty("list"));
        }
        else if (version.StartsWith("3.", StringComparison.Ordinal) || version.StartsWith("2.", StringComparison.Ordinal))
            Append(info, root.GetProperty("list"));
        else throw new NotSupportedException();
        return rows;

        void Append(JsonElement group, JsonElement list)
        {
            if (list.GetArrayLength() == 0) return;
            var uid = Id(group, "uid");
            if (!int.TryParse(Text(group, "timezone", "8"), out var zone) || zone is < -12 or > 14)
                throw new InvalidDataException();
            var lang = Text(group, "lang", "zh-cn");
            foreach (var entry in list.EnumerateArray())
            {
                if (Text(entry, "uid", uid) != uid ||
                    !DateTime.TryParseExact(Text(entry, "time"), "yyyy-MM-dd HH:mm:ss",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ||
                    (Text(entry, "item_id").Length == 0 && Text(entry, "name").Length == 0))
                    throw new InvalidDataException();
                rows.Add(new GachaLogEntity
                {
                    Uid = uid, Id = Id(entry, "id"), GachaType = Id(entry, "gacha_type"),
                    ItemId = Text(entry, "item_id"), Name = Text(entry, "name"),
                    Time = time.AddHours(8 - zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    ItemType = Text(entry, "item_type"), RankType = Text(entry, "rank_type"),
                    Count = Text(entry, "count", "1"), Lang = Text(entry, "lang", lang)
                });
            }
        }
    }

    // Key by role as well as wish ID. Do not silently resolve two different
    // wishes with the same key, either inside one file or against the archive.
    internal static List<GachaLogEntity> NewRows(IEnumerable<GachaLogEntity> existing,
        IEnumerable<GachaLogEntity> incoming)
    {
        var known = existing.ToDictionary(x => (x.Uid, x.Id));
        var additions = new List<GachaLogEntity>();
        foreach (var row in incoming)
        {
            if (string.IsNullOrWhiteSpace(row.Uid) || string.IsNullOrWhiteSpace(row.Id))
                throw new InvalidDataException();
            if (known.TryAdd((row.Uid, row.Id), row)) additions.Add(row);
            else ValidateDuplicate(known[(row.Uid, row.Id)], row);
        }
        return additions;
    }

    internal static void ValidateDuplicate(GachaLogEntity old, GachaLogEntity row)
    {
        // A legacy export may use the shared character banner type 301 for 400.
        static string Pool(string type) => type == "400" ? "301" : type;
        if (Pool(old.GachaType) != Pool(row.GachaType) || (old.Time ?? "") != (row.Time ?? "") ||
            (!string.IsNullOrEmpty(old.ItemId) && !string.IsNullOrEmpty(row.ItemId) && old.ItemId != row.ItemId) ||
            (string.IsNullOrEmpty(old.ItemId) && string.IsNullOrEmpty(row.ItemId) &&
             !string.IsNullOrEmpty(old.Name) && !string.IsNullOrEmpty(row.Name) &&
             old.Lang == row.Lang && old.Name != row.Name))
            throw new InvalidDataException();
    }
}
