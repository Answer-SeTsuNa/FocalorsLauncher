using System.Net;
using System.Text.Json;
using FufuLauncher.Constants;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Models;
using FufuLauncher.Models.MiHoYo.Identity;
using FufuLauncher.Services;
using FufuLauncher.Services.MiHoYo;
using Xunit;
using AccountServer = FufuLauncher.Models.MiHoYo.Identity.ServerType;

namespace FufuLauncher.Tests;

public sealed class CommunityCheckinServiceTests
{
    private const string Signed = """{"retcode":0,"data":{"is_signed":true}}""";
    private const string Unsigned = """{"retcode":0,"data":{"is_signed":false}}""";
    private const string Expired = """{"retcode":-100}""";
    private const string Success = """{"retcode":0}""";

    [Fact]
    public async Task UnsignedCommunityUsesWebStatusThenAppSubmission()
    {
        using var flow = new Flow(Unsigned, Success);
        var result = await flow.RunAsync();

        Assert.Equal(1, result.SuccessCount);
        flow.AssertRequests("GET", "POST");
        Assert.Equal("ltuid=123456; ltoken=v2_old_web; account_id=123456; cookie_token=v2_cookie",
            flow.Requests[0].Cookie);
        Assert.Equal("stuid=123456;stoken=v2_old_app;mid=TEST_MID", flow.Requests[1].Cookie);
    }

    [Fact]
    public async Task SignedCommunitySkipsSubmission()
    {
        using var flow = new Flow(Signed);
        var result = await flow.RunAsync();

        Assert.Equal(1, result.SkippedCount);
        Assert.Equal(0, result.FailCount);
        flow.AssertRequests("GET");
    }

    [Theory]
    [InlineData(-100)]
    [InlineData(10001)]
    public async Task RejectedStatusStopsWithoutSubmitting(int code)
    {
        using var flow = new Flow(JsonSerializer.Serialize(new { retcode = code }));
        var result = await flow.RunAsync();

        Assert.Equal(1, result.FailCount);
        Assert.Equal("CheckinCommunity_LoginRequired", result.Message);
        flow.AssertRequests("GET");
    }

    [Theory]
    [InlineData(Signed, 1, 0)]
    [InlineData(Unsigned, 0, 1)]
    [InlineData("{}", 0, 1)]
    public async Task RejectedSubmissionRechecksOnceAndDoesNotSubmitAgain(
        string status, int expectedSkipped, int expectedFailures)
    {
        using var flow = new Flow(Unsigned, Expired, status);
        var result = await flow.RunAsync();

        Assert.Equal(expectedSkipped, result.SkippedCount);
        Assert.Equal(expectedFailures, result.FailCount);
        Assert.Equal(expectedFailures == 0 ? "" : "[-100] CheckinCommunity_LoginRequired", result.Message);
        flow.AssertRequests("GET", "POST", "GET");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-json")]
    [InlineData("""{"retcode":0,"data":{}}""")]
    public async Task UnavailableStatusStopsWithoutSubmitting(string? response)
    {
        using var flow = new Flow(response);
        var result = await flow.RunAsync();

        Assert.Equal(1, result.FailCount);
        Assert.Equal("Checkin_GetStatusFailed", result.Message);
        flow.AssertRequests("GET");
    }

    [Theory]
    [InlineData(1028)]
    [InlineData(1034)]
    public async Task DisabledVerificationDoesNotRetry(int code)
    {
        using var flow = new Flow(Unsigned, JsonSerializer.Serialize(new { retcode = code }));
        var result = await flow.RunAsync();

        Assert.Equal(1, result.FailCount);
        Assert.Contains("CheckinCommunity_VerificationDisabled", result.Message);
        flow.AssertRequests("GET", "POST");
    }

    [Fact]
    public async Task WebOnlyLoginCanCheckStatusButCannotSubmit()
    {
        using var flow = new Flow(Unsigned) { Current = Identity(app: "") };
        var result = await flow.RunAsync();

        Assert.Equal(1, result.FailCount);
        Assert.Equal("CheckinCommunity_LoginRequired", result.Message);
        flow.AssertRequests("GET");
    }

    private static AccountContext Identity(string uid = "123456", string app = "v2_old_app", string web = "v2_old_web")
    {
        var cookies = new Dictionary<string, string>
        {
            ["stuid"] = uid, ["stoken"] = app, ["mid"] = "TEST_MID",
            ["ltuid_v2"] = uid, ["ltoken_v2"] = web, ["ltmid_v2"] = "TEST_MID",
            ["account_id_v2"] = uid, ["cookie_token_v2"] = "v2_cookie", ["account_mid_v2"] = "TEST_MID"
        };
        return new AccountContext($"cn_{uid}", AccountServer.Cn, cookies, new AccountIdentity(uid, "TEST_MID"),
            new DeviceIdentity("device", "bbs", "fp", "test", "12", "test", DateTimeOffset.UnixEpoch),
            new UserAgent("mobile", "okhttp/4.0"));
    }

    // No network. Capture requests outside service exception handlers so unexpected calls fail assertions.
    private sealed class Flow(params string?[] replies) : HttpMessageHandler
    {
        public AccountContext Current { get; init; } = Identity();
        public List<(string Method, string Url, string Cookie)> Requests { get; } = [];

        public async Task<CheckinTypeResult> RunAsync()
        {
            using var client = new HttpClient(this, disposeHandler: false);
            var identities = new AccountIdentityService { LoadIdentity = _ => Current };
            var service = new CommunityCheckinService(identities, client, new Settings(),
                (_, _) => throw new InvalidOperationException("Verification is disabled for this test."));
            var account = new AccountCredentials { ConfigPath = "cn_123456", Uid = "123456", Stuid = "123456" };
            return await service.ExecuteCheckinAsync(account);
        }

        public void AssertRequests(params string[] methods)
        {
            Assert.Equal(methods, Requests.Select(r => r.Method));
            foreach (var (method, url, _) in Requests)
                Assert.Equal(method == "GET" ? ApiEndpoints.BbsSignStatusUrl : ApiEndpoints.BbsSignUrl, url);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var index = Requests.Count;
            var cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : "";
            Requests.Add((request.Method.Method, request.RequestUri!.AbsoluteUri, cookie));
            if (index >= replies.Length || replies[index] is not { } body) throw new HttpRequestException();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Settings : ILocalSettingsService
    {
        public Task<object?> ReadSettingAsync(string key) => Task.FromResult<object?>(key == "IsCaptchaPopupDisabled");
        public void StartBackgroundLoad() => throw new NotSupportedException();
        public Task SaveSettingAsync<T>(string key, T value) => throw new NotSupportedException();
        public Task<bool> TrySaveSettingAsync<T>(string key, T value) => throw new NotSupportedException();
        public Task RemoveSettingAsync(string key) => throw new NotSupportedException();
        public Task<bool> InvalidateAndReloadAsync() => throw new NotSupportedException();
    }
}
