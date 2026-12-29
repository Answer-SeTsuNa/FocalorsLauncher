using System.Net;
using System.Text.Json;
using FufuLauncher.Constants;
using FufuLauncher.Helpers;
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

        Assert.True(result.Success);
        Assert.Equal(1, result.SuccessCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Equal(0, result.FailCount);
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

        AssertAlreadySigned(result);
        flow.AssertRequests("GET");
    }

    [Fact]
    public async Task AlreadySignedSubmissionCountsAsCompletedWithoutNewSignIn()
    {
        using var flow = new Flow(Unsigned, """{"retcode":1008}""");
        var result = await flow.RunAsync();

        AssertAlreadySigned(result);
        flow.AssertRequests("GET", "POST");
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
    [InlineData("{}", 0, 1)]
    public async Task RejectedSubmissionRechecksStatusAndDoesNotSubmitAgain(
        string status, int expectedSkipped, int expectedPending)
    {
        using var flow = new Flow(Unsigned, Expired, status);
        var result = await flow.RunAsync();

        Assert.Equal(expectedPending == 0, result.Success);
        Assert.Equal(0, result.SuccessCount);
        Assert.Equal(expectedSkipped, result.SkippedCount);
        Assert.Equal(0, result.FailCount);
        Assert.Equal(expectedPending, result.PendingCount);
        Assert.Equal(expectedPending == 0 ? "" : "Checkin_SignNotConfirmed", result.Message);
        flow.AssertRequests("GET", "POST", "GET");
    }

    [Theory]
    [InlineData(-100, false)]
    [InlineData(10001, false)]
    [InlineData(-100, true)]
    public async Task RefreshRebuildsTheSameAccountAndReadsBeforeAnySubmission(int code, bool signed)
    {
        using var flow = new Flow(JsonSerializer.Serialize(new { retcode = code }), signed ? Signed : Unsigned, Success);
        int refreshes = 0;
        LocalDiagnostics.Mark(Probe.签到开始);
        var result = await flow.RunAsync(() =>
        {
            refreshes++;
            flow.Current = Identity(web: "new_test_login");
            return Task.FromResult(true);
        });
        Assert.True(result.Success);
        Assert.Equal(code, result.QueryCode);
        Assert.Equal(CheckinRefresh.Restored, result.Refresh);
        Assert.Equal(1, refreshes);
        Assert.Contains("new_test_login", flow.Requests[1].Cookie);
        if (signed)
        {
            flow.AssertRequests("GET", "GET");
            AssertAlreadySigned(result);
        }
        else
        {
            flow.AssertRequests("GET", "GET", "POST");
            Assert.Equal(1, result.SuccessCount);
        }
        var events = LocalDiagnostics.Trace.Snapshot().Reverse().TakeWhile(e => e.Point != Probe.签到开始).Reverse().ToArray();
        var report = LocalDiagnostics.Render("测试", events);
        Assert.Contains("刷新后已能查询", report);
        Assert.DoesNotContain("未获授权", report);
        Assert.DoesNotContain("游戏启动", report);
        Assert.DoesNotContain("new_test_login", report);
    }

    [Fact]
    public async Task MissingWebLoginCanRecoverWithExistingAppLogin()
    {
        var identity = Identity();
        using var flow = new Flow(Signed)
        {
            Current = identity with { Cookies = new Dictionary<string, string> { ["stoken"] = "mock" } }
        };
        var result = await flow.RunAsync(() =>
        {
            flow.Current = identity;
            return Task.FromResult(true);
        });
        AssertAlreadySigned(result);
        Assert.Equal(CheckinRefresh.Restored, result.Refresh);
        flow.AssertRequests("GET");
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task FailedOrMismatchedRecoveryStopsAfterOneAttempt(bool accepted, bool differentAccount)
    {
        using var flow = new Flow(Expired, Expired, Unsigned, Success);
        int refreshes = 0;
        var result = await flow.RunAsync(() =>
        {
            refreshes++;
            if (differentAccount) flow.Current = Identity(uid: "654321");
            return Task.FromResult(accepted);
        });
        Assert.Equal(1, refreshes);
        Assert.Equal(CheckinRefresh.Failed, result.Refresh);
        Assert.Equal(differentAccount ? CheckinOutcome.LoginMissing : CheckinOutcome.QueryLogin, result.Observation);
        AssertFailed(result, "CheckinCommunity_LoginRequired");
        if (accepted && !differentAccount) flow.AssertRequests("GET", "GET");
        else flow.AssertRequests("GET");
    }

    [Fact]
    public async Task RejectedRefreshAndNetworkFailureNeverLeadToPost()
    {
        using var flow = new Flow(Expired, null, Success);
        var outcome = await flow.RunAsync(() => Task.FromResult(true));
        Assert.Equal(CheckinRefresh.Failed, outcome.Refresh);
        Assert.Equal(CheckinOutcome.QueryFailed, outcome.Observation);
        AssertFailed(outcome, "Checkin_GetStatusFailed");
        flow.AssertRequests("GET", "GET");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"retcode":-500004}""")]
    [InlineData("""{"retcode":1034}""")]
    [InlineData("""{"retcode":0,"data":{"is_signed":"false"}}""")]
    public async Task UncertainQueryOrRateLimitDoesNotRefreshOrSubmit(string? reply)
    {
        using var flow = new Flow(reply);
        int refreshes = 0;
        var result = await flow.RunAsync(() => Task.FromResult(++refreshes == 1));
        Assert.Equal(0, refreshes);
        Assert.Equal(CheckinOutcome.QueryFailed, result.Observation);
        Assert.Equal(CheckinRefresh.None, result.Refresh);
        flow.AssertRequests("GET");
    }

    [Theory]
    [InlineData(Expired, Unsigned, (int)CheckinOutcome.SubmitLogin)]
    [InlineData(Expired, Signed, (int)CheckinOutcome.Reconciled)]
    [InlineData(null, Signed, (int)CheckinOutcome.Reconciled)]
    [InlineData(null, Unsigned, (int)CheckinOutcome.Pending)]
    public async Task NoRenewalOrReplayAfterSubmission(string? reply, string final, int expected)
    {
        using var flow = new Flow(Unsigned, reply, final, final, final);
        int refreshes = 0;
        var result = await flow.RunAsync(() => Task.FromResult(++refreshes == 1));
        Assert.Equal(0, refreshes);
        Assert.Single(flow.Requests, r => r.Method == "POST");
        var history = CheckinHistory.Capture(Guid.NewGuid(), true,
            new UnifiedCheckinResult { CommunityResult = result }, DateTimeOffset.UtcNow);
        Assert.Equal((CheckinOutcome)expected, history.Community);
    }

    [Fact]
    public async Task DiagnosticTimelineDistinguishesReconciledSubmissionFromLoginFailure()
    {
        using var flow = new Flow(Unsigned, Expired, Signed);
        LocalDiagnostics.Mark(Probe.签到开始);
        var outcome = await flow.RunAsync();
        var items = LocalDiagnostics.Trace.Snapshot().Reverse().TakeWhile(e => e.Point != Probe.签到开始).Reverse().ToArray();
        AssertAlreadySigned(outcome);
        var report = LocalDiagnostics.Render("测试", items);
        Assert.Contains("社区提交 HTTP=200 retcode=-100", report);
        Assert.Contains("社区复查已签", report);
        Assert.Contains("无需重复提交", report);
        Assert.DoesNotContain("未获授权", report);
        Assert.DoesNotContain("v2_old_app", report);
        Assert.DoesNotContain("TEST_MID", report);
        Assert.DoesNotContain("123456", report);
        flow.AssertRequests("GET", "POST", "GET");
    }

    [Fact]
    public async Task RejectedSubmissionWaitsForEventualCommunityStatus()
    {
        using var flow = new Flow(Unsigned, Expired, Unsigned, Signed);
        var result = await flow.RunAsync();

        AssertAlreadySigned(result);
        flow.AssertRequests("GET", "POST", "GET", "GET");
    }

    [Theory]
    [InlineData(-100, Signed)]
    [InlineData(10001, Signed)]
    [InlineData(-100, Unsigned)]
    [InlineData(10001, Unsigned)]
    public async Task LoginErrorStopsAfterThirdStatusRead(int code, string finalStatus)
    {
        using var flow = new Flow(Unsigned, JsonSerializer.Serialize(new { retcode = code }),
            Unsigned, Unsigned, finalStatus);
        var result = await flow.RunAsync();

        if (finalStatus == Signed)
            AssertAlreadySigned(result);
        else
            AssertFailed(result, $"[{code}] CheckinCommunity_LoginRequired");
        flow.AssertRequests("GET", "POST", "GET", "GET", "GET");
    }

    [Theory]
    [InlineData(null, Signed)]
    [InlineData("not-json", Signed)]
    [InlineData(null, "{}")]
    [InlineData("not-json", "{}")]
    public async Task AmbiguousSubmissionUsesCommunityStatusWithoutResubmission(string? response, string status)
    {
        using var flow = new Flow(Unsigned, response, status);
        var result = await flow.RunAsync();

        if (status == Signed)
            AssertAlreadySigned(result);
        else
        {
            Assert.False(result.Success);
            Assert.Equal(1, result.PendingCount);
            Assert.Equal(0, result.FailCount + result.SkippedCount + result.SuccessCount);
            Assert.Equal("Checkin_SignNotConfirmed", result.Message);
        }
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

        Assert.False(result.Success);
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

    private static void AssertAlreadySigned(CheckinTypeResult result)
    {
        Assert.True(result.Success);
        Assert.Equal(1, result.SkippedCount);
        Assert.Equal(0, result.SuccessCount);
        Assert.Equal(0, result.FailCount);
        Assert.Empty(result.Message);
        Assert.Empty(result.Details);
    }

    private static void AssertFailed(CheckinTypeResult result, string message)
    {
        Assert.False(result.Success);
        Assert.Equal(1, result.FailCount);
        Assert.Equal(0, result.SuccessCount);
        Assert.Equal(0, result.SkippedCount);
        Assert.Equal(message, result.Message);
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
        public AccountContext Current { get; set; } = Identity();
        public List<(string Method, string Url, string Cookie)> Requests { get; } = [];

        public async Task<CheckinTypeResult> RunAsync(Func<Task<bool>>? refresh = null)
        {
            using var client = new HttpClient(this, disposeHandler: false);
            var identities = new AccountIdentityService { LoadIdentity = _ => Current };
            var service = new CommunityCheckinService(identities, client, new Settings(),
                (_, _) => throw new InvalidOperationException("Verification is disabled for this test."));
            var account = new AccountCredentials { ConfigPath = "cn_123456", Uid = "123456", Stuid = "123456" };
            return await service.ExecuteCheckinAsync(account, refresh);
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
