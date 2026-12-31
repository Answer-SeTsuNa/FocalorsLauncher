using System.Net;
using System.Net.Http;
using FufuLauncher.Constants;

namespace FufuLauncher.Services;

internal sealed record LauncherRelease(Version Version)
{
    internal const string LatestPage = ProjectRepositories.Home + "/releases/latest";
    private const string TagPrefix = ProjectRepositories.Home + "/releases/tag/v";
    internal string Page => TagPrefix + Version;

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    });

    internal int CompareTo(Version installed)
    {
        static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));
        return Normalize(Version).CompareTo(Normalize(installed));
    }

    // GitHub selects the latest public release. Do not follow redirects or fetch the installer.
    internal static async Task<LauncherRelease> ReadAsync(CancellationToken token, HttpClient? client = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        async Task<Uri> Redirect(string url)
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            request.Headers.UserAgent.ParseAdd("FocalorsLauncher");
            using var response = await (client ?? Client).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode != HttpStatusCode.Found || response.Headers.Location is not { } target)
                throw new HttpRequestException("Release unavailable.");
            return new Uri(request.RequestUri!, target);
        }

        var page = (await Redirect(LatestPage)).AbsoluteUri;
        if (!page.StartsWith(TagPrefix, StringComparison.Ordinal) ||
            !System.Version.TryParse(page.AsSpan(TagPrefix.Length), out var version) || version.Build < 0 ||
            page != TagPrefix + version)
            throw new HttpRequestException("Invalid release tag.");

        var asset = await Redirect(ProjectRepositories.Home +
            $"/releases/download/v{version}/FocalorsLauncher-{version}-win-x64-setup.exe");
        if (asset.Scheme != Uri.UriSchemeHttps || asset.Host != "release-assets.githubusercontent.com")
            throw new HttpRequestException("No published Windows installer.");
        return new(version);
    }
}
