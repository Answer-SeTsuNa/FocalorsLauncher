using FufuLauncher.Models;
using System.Text.Json;

namespace FufuLauncher.Helpers;

internal static class InventoryCache
{
    internal static InventoryData Parse(string json)
    {
        var data = JsonSerializer.Deserialize<InventoryData>(json);
        if (data?.Items == null || data.Items.Any(x => x == null || x.Id <= 0 || x.TargetCount < 0 || x.OwnedCount < 0) ||
            data.Items.DistinctBy(x => x.Id).Count() != data.Items.Count)
            throw new InvalidDataException();
        _ = DateTimeOffset.FromUnixTimeSeconds(data.LastUpdateTime);
        return data;
    }

    internal static List<InventoryItemModel> Merge(List<InventoryItemModel> previous, List<InventoryItemModel> incoming)
    {
        if (incoming.Count == 0) throw new InvalidDataException();
        var targets = previous.Where(item => item.TargetCount > 0).ToDictionary(item => item.Id);
        var result = new List<InventoryItemModel>();
        var seen = new HashSet<int>();
        foreach (var item in incoming)
        {
            if (item.Id <= 0 || item.OwnedCount < 0 || !seen.Add(item.Id))
                throw new InvalidDataException();
            if (targets.Remove(item.Id, out var old)) item.TargetCount = old.TargetCount;
            if (item.OwnedCount > 0 || item.TargetCount > 0) result.Add(item);
        }
        foreach (var old in targets.Values)
        {
            result.Add(new InventoryItemModel
            {
                Id = old.Id, Name = old.Name, Category = old.Category, IconUrl = old.IconUrl,
                TargetCount = old.TargetCount, StockUnknown = true
            });
        }
        return result;
    }

    // Snapshot only user choices. Never restore an old online stock count or timestamp.
    internal static byte[]? ReadTargets(string source, bool preserveUnreadable)
    {
        InventoryData data;
        try { data = Parse(File.ReadAllText(source)); }
        catch (Exception e) when (preserveUnreadable && InvalidCache(e))
        {
            // A corrupt file must not prevent recovery. Keep a separate copy
            // beside the original, never copy its raw bytes into the archive.
            File.Copy(source, source + "." + Guid.NewGuid().ToString("N") + ".unreadable");
            return null;
        }
        var items = data.Items.Where(item => item.TargetCount > 0)
            .Select(item => new { item.Id, item.TargetCount, item.Name });
        return JsonSerializer.SerializeToUtf8Bytes(new { Items = items });
    }

    private static bool InvalidCache(Exception error) =>
        error is JsonException or InvalidDataException or ArgumentOutOfRangeException;

    internal static void RestoreTargets(string source, Stream input, Stream output, bool preserved = false)
    {
        using var reader = new StreamReader(input, leaveOpen: true);
        var targets = Parse(reader.ReadToEnd()).Items.Where(x => x.TargetCount > 0).ToDictionary(x => x.Id);
        var data = !preserved && File.Exists(source) ? Parse(File.ReadAllText(source)) : new InventoryData();
        foreach (var item in data.Items)
            item.TargetCount = targets.Remove(item.Id, out var saved) ? saved.TargetCount : 0;
        data.Items.RemoveAll(x => x.StockUnknown && x.TargetCount == 0);
        foreach (var saved in targets.Values)
            data.Items.Add(new InventoryItemModel
            {
                Id = saved.Id, TargetCount = saved.TargetCount, Name = saved.Name ?? "", StockUnknown = true
            });
        JsonSerializer.Serialize(output, data);
    }

    internal static void Save(string path, List<InventoryItemModel> items, long lastUpdateTime)
    {
        var data = new InventoryData { Items = items, LastUpdateTime = lastUpdateTime };
        LocalSnapshots.WriteAtomic(path, JsonSerializer.SerializeToUtf8Bytes(data));
    }
}
