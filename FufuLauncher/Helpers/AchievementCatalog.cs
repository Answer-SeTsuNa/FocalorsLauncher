using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FufuLauncher.Helpers;

internal static class AchievementCatalog
{
    internal const int BundledCount = 1924;

    internal sealed class RateLimit(HttpStatusCode status, DateTimeOffset? retry)
        : HttpRequestException("Catalog request throttled.", null, status)
    {
        internal DateTimeOffset? RetryAfter { get; } = retry;
    }

    internal static async Task<string> DownloadAsync(HttpClient client, Uri uri)
    {
        using var response = await client.GetAsync(uri);
        var status = response.StatusCode;
        var now = DateTimeOffset.UtcNow;
        var retryAfter = response.Headers.RetryAfter;
        var retry = retryAfter?.Date ?? (now + retryAfter?.Delta);
        bool quotaExhausted = response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
            && remaining.Contains("0");
        if (status == HttpStatusCode.TooManyRequests ||
            (status == HttpStatusCode.Forbidden && (quotaExhausted || retryAfter != null)))
        {
            if (!retry.HasValue && response.Headers.TryGetValues("X-RateLimit-Reset", out var reset)
                && long.TryParse(reset.FirstOrDefault(), out var seconds) && seconds is > 0 and <= 253402300799)
                retry = DateTimeOffset.FromUnixTimeSeconds(seconds);
            throw new RateLimit(status, retry > now ? retry : null);
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    // Keep the last usable file even if a page scrape or a network listing looks valid but is truncated.
    internal static HashSet<int> Ids(JsonArray groups)
    {
        var ids = new HashSet<int>();
        foreach (var group in groups)
        {
            if (group?["achievements"] is not JsonArray items) throw new InvalidDataException();
            foreach (var item in items)
            {
                if (item?["id"] is not JsonValue number || !number.TryGetValue<int>(out int id) ||
                    id <= 0 || !ids.Add(id) || string.IsNullOrWhiteSpace(item["title"]?.GetValue<string>()))
                    throw new InvalidDataException();
            }
        }
        if (ids.Count == 0) throw new InvalidDataException();
        return ids;
    }

    internal static void Save(string file, JsonArray groups, int minimum = BundledCount)
    {
        var ids = Ids(groups);
        if (ids.Count < minimum) throw new InvalidDataException();
        if (File.Exists(file))
        {
            var current = JsonNode.Parse(File.ReadAllText(file)) as JsonArray ?? throw new InvalidDataException();
            if (!ids.IsSupersetOf(Ids(current))) throw new InvalidDataException();
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(groups, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        LocalSnapshots.WriteAtomic(file, bytes);
    }
}
