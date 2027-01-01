using Microsoft.VisualBasic.FileIO;

namespace FufuLauncher.Helpers;

internal readonly record struct AchievementProgress(int Current, int Max, bool Completed, long Timestamp)
{
    // UIAF uses seconds. Some exported files contain milliseconds. Treat impossible dates as unknown.
    public static long NormalizeTimestamp(long value)
    {
        if (value <= 0) return 0;
        if (value is >= 1_000_000_000_000 and <= 9_999_999_999_999) return value / 1000;
        return value <= DateTimeOffset.MaxValue.ToUnixTimeSeconds() ? value : 0;
    }

    // Full progress can still be explicitly marked incomplete in the source.
    internal static int UiafStatus(bool completed) => completed ? 3 : 1;

    internal AchievementProgress Merge(AchievementProgress incoming, long now)
    {
        bool completed = Completed || incoming.Completed;
        long time = NormalizeTimestamp(Timestamp);
        if (incoming.Completed && time == 0)
        {
            time = NormalizeTimestamp(incoming.Timestamp);
            if (time == 0 && incoming.Timestamp == 0 && !Completed) time = now;
        }

        return new(Math.Max(Current, incoming.Current), Max > 0 ? Max : Math.Max(Max, incoming.Max),
            completed, completed ? time : 0);
    }
}

// Import uses a detached snapshot. No XAML-bound objects are read on the parsing thread.
internal sealed class AchievementImportBatch(IReadOnlyDictionary<int, AchievementProgress> original, long now)
{
    internal Dictionary<int, AchievementProgress> Changes { get; } = new();
    internal List<int> UnknownIds { get; } = [];
    internal int Scanned { get; private set; }
    internal int Failed { get; private set; }
    internal int Skipped { get; private set; }
    internal int Existing => Scanned - Failed - Skipped - Changes.Count;
    internal bool HasContent { get; private set; }

    internal void Add(int id, AchievementProgress incoming)
    {
        Scanned++;
        if (!original.TryGetValue(id, out var stored))
        {
            Failed++;
            if (UnknownIds.Count < 3) UnknownIds.Add(id);
            return;
        }

        if (incoming.Current < 0 || incoming.Max < 0)
        {
            Failed++;
            return;
        }

        var basis = Changes.GetValueOrDefault(id, stored);
        var merged = basis.Merge(incoming, now);
        if (merged != basis)
            Changes[id] = merged;
        else if (!incoming.Completed && !stored.Completed && incoming.Current == 0)
            Skipped++;
    }

    internal void ReadDelimited(Stream stream)
    {
        using var parser = new TextFieldParser(stream, System.Text.Encoding.UTF8, true, true)
        {
            HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = true
        };
        // The first non-empty row, including a possible header, selects TSV or CSV.
        var first = parser.PeekChars(4096);
        if (first is null) return;
        parser.SetDelimiters(first.Contains('\t') ? "\t" : ",");
        while (!parser.EndOfData)
        {
            HasContent = true;
            string[]? fields;
            try { fields = parser.ReadFields(); }
            catch (MalformedLineException) { Scanned++; Failed++; continue; }
            if (fields is null) break;
            if (!int.TryParse(fields[0], out int id))
            {
                if (Scanned == 0 && fields[0].Contains("ID", StringComparison.OrdinalIgnoreCase)) continue;
                Scanned++;
                Failed++;
                continue;
            }

            if (fields.Length < 7 || !TryProgress(fields[5], out int current) || !TryProgress(fields[6], out int max))
            {
                Scanned++;
                Failed++;
                continue;
            }

            bool? completed = fields[1].Trim().ToLowerInvariant() switch
            {
                "已完成" or "completed" or "true" => true,
                "未完成" or "incomplete" or "false" or "" => false,
                _ => null
            };
            if (completed is null) { Scanned++; Failed++; continue; }
            Add(id, new(current, max, completed.Value, 0));
        }
    }

    private static bool TryProgress(string field, out int value)
    {
        value = 0;
        return string.IsNullOrWhiteSpace(field) || int.TryParse(field, out value);
    }
}
