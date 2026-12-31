using System.Net;
using System.Net.Http;
using System.Text.Json;
using FufuLauncher.Services;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class ReleaseShareTests
{
    private sealed class Handler(string url, HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal("https://focalors-update.pages.dev/update.json", request.RequestUri!.AbsoluteUri);
            Assert.Equal(HttpMethod.Get, request.Method);
            return Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { version = "1.2.11", downloadUrl = url }))
            });
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://pan.example.org/s/Ab-C_D?a=a&b=2#doc")]
    public async Task ReadsPublicReleaseWithoutFollowingShare(string url)
    {
        using var client = new HttpClient(new Handler(url, HttpStatusCode.OK));
        var share = await ReleaseShare.ReadAsync(default, client);
        Assert.Equal(new Version(1, 2, 11), share.Version);
        Assert.Equal(url == "" ? null : url, share.Link?.OriginalString);
    }

    [Theory]
    [InlineData("http://example.org/")]
    [InlineData("https://a:b@example.org/")]
    [InlineData("file:///C:/tmp")]
    [InlineData("https://localhost/")]
    [InlineData("https://fufu.skin/share")]
    [InlineData("https://cdn.fu1.fun./share")]
    [InlineData("https://files.fufu.skin/share")]
    [InlineData("https://example.org/ https://other.example.org/")]
    public async Task RejectsInvalidShares(string url)
    {
        using var client = new HttpClient(new Handler(url, HttpStatusCode.OK));
        await Assert.ThrowsAsync<JsonException>(() => ReleaseShare.ReadAsync(default, client));
    }

    [Fact]
    public async Task UnavailableIsDifferentFromEmpty()
    {
        using var client = new HttpClient(new Handler("", HttpStatusCode.ServiceUnavailable));
        await Assert.ThrowsAsync<HttpRequestException>(() => ReleaseShare.ReadAsync(default, client));
    }

    [Theory]
    [InlineData(null, "1.2.12", true, "OlderThanInstalled")]
    [InlineData(null, "1.2.11.0", true, "Available")]
    [InlineData(null, "1.2.10", true, "Available")]
    [InlineData("1.2.11", "1.2.12", true, "OlderThanInstalled")]
    [InlineData("1.2.12", "1.2.10", true, "DifferentRelease")]
    [InlineData("1.2.12", "1.2.10", false, "DifferentRelease")]
    [InlineData("1.2.11.0", "1.2.10", false, "Unconfigured")]
    [InlineData("1.2.11", "1.2.10", true, "Available")]
    public void CheckBeforeOfferingOrCopyingLink(string? github, string installed, bool hasLink, string expected)
    {
        var share = new ReleaseShare(new Version(1, 2, 11), hasLink ? new Uri("https://pan.example.org/share") : null);
        var release = github == null ? null : new LauncherRelease(Version.Parse(github));
        Assert.Equal(expected, share.Check(release, Version.Parse(installed)).ToString());
    }
}
