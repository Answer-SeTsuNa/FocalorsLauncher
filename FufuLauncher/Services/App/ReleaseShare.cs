using System.Net.Http;
using System.Text.Json;
using FufuLauncher.Constants;

namespace FufuLauncher.Services;

// Only fetched on request. The share is a web page, never an installer URL.
internal sealed record ReleaseShare(Version Version, Uri? Link)
{
    internal enum Availability { Available, Unconfigured, DifferentRelease, OlderThanInstalled }

    internal Availability Check(LauncherRelease? published, Version? installed)
    {
        if (published != null && published.CompareTo(Version) != 0)
            return Availability.DifferentRelease;
        if (Link == null) return Availability.Unconfigured;
        if (installed != null && new LauncherRelease(Version).CompareTo(installed) < 0)
            return Availability.OlderThanInstalled;
        return Availability.Available;
    }

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    })
    {
        Timeout = TimeSpan.FromSeconds(10),
        MaxResponseContentBufferSize = 16 * 1024
    };

    internal static async Task<ReleaseShare> ReadAsync(CancellationToken token, HttpClient? client = null)
    {
        using var response = await (client ?? Client).GetAsync(ApiEndpoints.LauncherReleaseManifest, token);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token));
        var root = json.RootElement;
        if (!System.Version.TryParse(root.GetProperty("version").GetString(), out var version) || version.Build < 0)
            throw new JsonException("Invalid release version.");

        var raw = root.GetProperty("downloadUrl").GetString();
        if (raw == "") return new(version, null);
        if (string.IsNullOrWhiteSpace(raw) || raw.Any(char.IsWhiteSpace) || raw.Any(char.IsControl) ||
            raw.Contains('\\') || !Uri.TryCreate(raw, UriKind.Absolute, out var link) ||
            link.Scheme != Uri.UriSchemeHttps || link.UserInfo.Length != 0 ||
            link.HostNameType != UriHostNameType.Dns || !link.Host.Contains('.') || link.IsLoopback ||
            LocalNetworkPolicy.IsVendor(link))
            throw new JsonException("Invalid release share.");
        return new(version, link);
    }
}
