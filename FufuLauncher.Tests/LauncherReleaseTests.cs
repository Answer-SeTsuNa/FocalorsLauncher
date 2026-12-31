using System.Net;
using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LauncherReleaseTests
{
    private const string Tag = "/Answer-SeTsuNa/FocalorsLauncher/releases/tag/v1.2.12";
    private const string Asset = "https://release-assets.githubusercontent.com/example";
    private sealed class Handler(string tag, string? asset) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Head, request.Method);
            Assert.Null(request.Headers.Authorization);
            Assert.Equal(++Calls == 1 ? "https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases/latest"
                : "https://github.com/Answer-SeTsuNa/FocalorsLauncher/releases/download/v1.2.12/FocalorsLauncher-1.2.12-win-x64-setup.exe",
                request.RequestUri!.AbsoluteUri);
            var target = Calls == 1 ? tag : asset;
            var response = new HttpResponseMessage(target == null ? HttpStatusCode.NotFound : HttpStatusCode.Found);
            if (target != null) response.Headers.Location = new Uri(target, UriKind.RelativeOrAbsolute);
            return Task.FromResult(response);
        }
    }

    [Theory]
    [InlineData("1.2.9", 1)]
    [InlineData("1.2.11", 1)]
    [InlineData("1.2.12.0", 0)]
    [InlineData("1.2.12", 0)]
    [InlineData("1.2.13", -1)]
    public async Task CompareInstalledVersion(string installed, int sign)
    {
        using var handler = new Handler("https://github.com" + Tag, Asset);
        using var client = new HttpClient(handler);
        var release = await LauncherRelease.ReadAsync(default, client);
        Assert.Equal(sign, Math.Sign(release.CompareTo(Version.Parse(installed))));
        Assert.Equal("https://github.com" + Tag, release.Page);
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData(Tag + "-beta", Asset, 1)]
    [InlineData("https://example.org" + Tag, Asset, 1)]
    [InlineData(Tag, null, 2)]
    [InlineData(Tag, "https://example.org/example", 2)]
    public async Task UnpublishedOrUnrelatedLinksAreIgnored(string tag, string? asset, int calls)
    {
        using var handler = new Handler(tag, asset);
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => LauncherRelease.ReadAsync(default, client));
        Assert.Equal(calls, handler.Calls);
    }
}
