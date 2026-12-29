/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Net;
using System.Text;
using System.Text.Json;
using FufuLauncher.Constants;
using FufuLauncher.Constants.MiHoYo;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using FufuLauncher.Models.MiHoYo.Identity;
using FufuLauncher.Models.Miyoushe;
using FufuLauncher.Services.MiHoYo;
using FufuLauncher.Services.MiHoYo.Networking;
using FufuLauncher.Services.Miyoushe;
using FufuLauncher.Views;

namespace FufuLauncher.Services;

public class CommunityCheckinService : ICommunityCheckinService
{
    private const int AlreadySignedCode = 1008;
    private readonly AccountIdentityService _accountIdentityService;
    private readonly HttpClient _httpClient;
    private readonly ILocalSettingsService _settings;
    private readonly Func<JsonElement, string?, Task<JsonElement?>> _showCaptcha;

    public CommunityCheckinService(AccountIdentityService accountIdentityService, ILocalSettingsService settings)
        : this(accountIdentityService, new HttpClient(new HttpClientHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
        }) { Timeout = TimeSpan.FromSeconds(30) }, settings, MiyousheVerificationWindow.ShowOnMainThreadAsync)
    {
    }

    internal CommunityCheckinService(AccountIdentityService accountIdentityService, HttpClient httpClient,
        ILocalSettingsService settings, Func<JsonElement, string?, Task<JsonElement?>> showCaptcha)
    {
        _accountIdentityService = accountIdentityService;
        _httpClient = httpClient;
        _settings = settings;
        _showCaptcha = showCaptcha;
    }

    private readonly record struct SignStatus(bool? IsSigned, int? Code = null, bool Missing = false)
    {
        public bool RequiresLogin => Missing || (Code is int code && MiyousheCheckinGame.IsLoginExpired(code));
    }

    private static bool Matches(AccountCredentials account, AccountContext context) =>
        context.ServerType == Models.MiHoYo.Identity.ServerType.Cn && context.AccountId == account.ConfigPath &&
        !string.IsNullOrWhiteSpace(account.Stuid) && context.Stuid == account.Stuid;

    public async Task<CheckinTypeResult> ExecuteCheckinAsync(AccountCredentials account,
        Func<Task<bool>>? refreshWebLogin = null)
    {
        var result = new CheckinTypeResult { TypeName = "CheckinCommunity_Title".GetLocalized(), Executed = true };

        try
        {
            var identity = await _accountIdentityService.BuildAsync(account.ConfigPath);
            if (!Matches(account, identity)) return LoginUnavailable(result);
            var status = await GetSignInStatusAsync(identity.Cookies);
            result.QueryCode = status.Code;
            // Only a rejected read (or missing web login) can initiate renewal. Never
            // replay a submission to resolve an ambiguous response.
            if (status.RequiresLogin && refreshWebLogin != null &&
                !string.IsNullOrWhiteSpace(identity.Stoken) && !string.IsNullOrWhiteSpace(identity.Mid))
            {
                LocalDiagnostics.Mark(Probe.社区刷新登录);
                result.Refresh = CheckinRefresh.Failed;
                try
                {
                    if (await refreshWebLogin())
                    {
                        identity = await _accountIdentityService.BuildAsync(account.ConfigPath);
                        if (!Matches(account, identity)) return LoginUnavailable(result);
                        status = await GetSignInStatusAsync(identity.Cookies);
                        if (status.IsSigned.HasValue) result.Refresh = CheckinRefresh.Restored;
                    }
                }
                finally
                {
                    LocalDiagnostics.Mark(result.Refresh == CheckinRefresh.Restored
                        ? Probe.社区刷新已恢复 : Probe.社区刷新未恢复);
                }
            }
            LocalDiagnostics.Mark(status.IsSigned switch
            {
                true => Probe.社区已签, false => Probe.社区未签,
                _ => status.RequiresLogin ? Probe.社区查询需登录 : Probe.社区状态未知
            });
            if (status.IsSigned == true)
            {
                result.Success = true;
                result.SkippedCount = 1;
                return result;
            }

            if (status.IsSigned == null)
            {
                result.Observation = status.RequiresLogin ? CheckinOutcome.QueryLogin : CheckinOutcome.QueryFailed;
                result.FailCount = 1;
                result.Message = (status.RequiresLogin ? "CheckinCommunity_LoginRequired" : "Checkin_GetStatusFailed").GetLocalized();
                return result;
            }

            string? stoken = identity.Stoken;
            string mid = identity.Mid;
            if (string.IsNullOrWhiteSpace(stoken) || string.IsNullOrWhiteSpace(mid))
                return LoginUnavailable(result);

            string stokenCookie = $"stuid={account.Stuid};stoken={stoken};mid={mid}";
            var response = await SignAsync(identity, stokenCookie);
            if (response.Code is 1028 or 1034)
            {
                LocalDiagnostics.Mark(Probe.社区校验);
                response = await VerifyAndRetryAsync(identity, stokenCookie, response.Aigis);
            }

            var (code, message, _) = response;
            result.SubmitCode = code;
            // A missing reply or login error doesn't tell us whether the POST took effect.
            // Only re-read this account's community status. Never resubmit to resolve ambiguity.
            if (code is null || MiyousheCheckinGame.IsLoginExpired(code.Value))
            {
                var confirmed = await ReconcileSignedStatusAsync(identity.Cookies);
                LocalDiagnostics.Mark(confirmed switch
                {
                    true => Probe.社区复查已签, false => Probe.社区复查未签, _ => Probe.社区复查未知
                });
                if (confirmed == true)
                {
                    result.Observation = CheckinOutcome.Reconciled;
                    code = AlreadySignedCode;
                }
                else if (confirmed == null || code == null)
                {
                    result.PendingCount = 1;
                    result.Message = "Checkin_SignNotConfirmed".GetLocalized();
                    return result;
                }
                else result.Observation = CheckinOutcome.SubmitLogin;
            }

            if (code is 1028 or 1034) result.Observation = CheckinOutcome.Verification;
            result.Success = code is 0 or AlreadySignedCode;
            result.Message = code switch
            {
                0 or AlreadySignedCode => "",
                1028 or 1034 => message ?? "CheckinCommunity_VerificationFailed".GetLocalized(),
                int error when MiyousheCheckinGame.IsLoginExpired(error) =>
                    FormatSignFailure(error, "CheckinCommunity_LoginRequired".GetLocalized()),
                int error => FormatSignFailure(error, message),
                _ => "Status_RequestFailed".GetLocalized()
            };

            if (code == AlreadySignedCode) result.SkippedCount = 1;
        }
        catch (Exception ex)
        {
            result.Message = "Status_RequestFailed".GetLocalized();
            LocalDiagnostics.Trace.Add(Probe.社区签到异常, ex);
            DebugLog.Info(nameof(CommunityCheckinService), $"Community check-in failed ({ex.GetType().Name})");
        }

        if (!result.Success) result.FailCount = 1;
        else if (result.SkippedCount == 0) result.SuccessCount = 1;
        if (result.Message.Length > 0) result.Details.Add(result.Message);
        return result;
    }

    private static CheckinTypeResult LoginUnavailable(CheckinTypeResult result)
    {
        LocalDiagnostics.Mark(Probe.社区凭据不全);
        result.Observation = CheckinOutcome.LoginMissing;
        result.FailCount = 1;
        result.Message = "CheckinCommunity_LoginRequired".GetLocalized();
        return result;
    }

    private static string FormatSignFailure(int code, string? message) =>
        $"[{code}] {message}".TrimEnd();

    private async Task<bool?> ReconcileSignedStatusAsync(IReadOnlyDictionary<string, string> cookies)
    {
        // Bound the entire reconciliation, including network time, even in a batch.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        try
        {
            foreach (var delayMs in new[] { 0, 250, 750 })
            {
                await Task.Delay(delayMs, budget.Token);
                var status = await GetSignInStatusAsync(cookies, budget.Token);
                if (status.IsSigned != false) return status.IsSigned;
            }
        }
        catch (OperationCanceledException) when (budget.IsCancellationRequested) { return null; }

        return false;
    }

    private async Task<SignStatus> GetSignInStatusAsync(
        IReadOnlyDictionary<string, string> cookies, CancellationToken cancellationToken = default)
    {
        var pairs = new List<string>();
        foreach (var name in new[] { "ltuid", "ltoken", "account_id", "cookie_token" })
        {
            var value = cookies.GetValueOrDefault(name + "_v2");
            if (string.IsNullOrEmpty(value)) value = cookies.GetValueOrDefault(name);
            if (!string.IsNullOrEmpty(value)) pairs.Add($"{name}={value}");
        }

        if (pairs.Count == 0)
        {
            return new(null, Missing: true);
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiEndpoints.BbsSignStatusUrl);
            request.Headers.Referrer = new Uri(ApiEndpoints.MiyousheGenshinTavernUrl);
            request.Headers.Add(HeaderNames.Origin, ApiEndpoints.MiyousheWebBase);
            request.Headers.UserAgent.ParseAdd(UserAgents.WindowsBbs295);
            request.Headers.Add(HeaderNames.RpcClientType, ClientTypes.Web);
            request.Headers.Add(HeaderNames.Cookie, string.Join("; ", pairs));
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                LocalDiagnostics.Mark(Probe.社区查询, (int)response.StatusCode);
                return new(null);
            }

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("retcode", out var retcode) || retcode.ValueKind != JsonValueKind.Number ||
                !retcode.TryGetInt32(out var code))
                return new(null);

            LocalDiagnostics.Mark(Probe.社区查询, (int)response.StatusCode, code);
            if (code != 0 || !root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("is_signed", out var signed))
                return new(null, code);

            return signed.ValueKind switch
            {
                JsonValueKind.True => new(true, code),
                JsonValueKind.False => new(false, code),
                _ => new(null, code)
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            LocalDiagnostics.Trace.Add(Probe.社区查询, ex);
            DebugLog.Info(nameof(CommunityCheckinService), $"Unable to read community check-in status ({ex.GetType().Name})");
            return new(null);
        }
    }

    private async Task<SignResponse> VerifyAndRetryAsync(AccountContext identity, string cookie, string? rawAigis)
    {
        var disabled = await _settings.ReadSettingAsync("IsCaptchaPopupDisabled");
        if (bool.TryParse(disabled?.ToString(), out bool isDisabled) && isDisabled)
            return new(1034, "CheckinCommunity_VerificationDisabled".GetLocalized());

        try
        {
            string header, proof;
            if (!string.IsNullOrEmpty(rawAigis))
            {
                var aigis = MiyousheAigisChallenge.Parse(rawAigis);
                if (aigis == null) return new(1034, "CheckinCommunity_VerificationUnavailable".GetLocalized());
                var answer = await _showCaptcha(aigis.Parameters, aigis.SessionId);
                if (answer == null) return new(1034, "CheckinCommunity_VerificationCancelled".GetLocalized());
                header = HeaderNames.RpcAigis;
                proof = aigis.CreateProof(answer.Value);
            }
            else
            {
                var parameters = await RequestVerificationAsync(identity, cookie, ApiEndpoints.BbsCreateVerificationUrl);
                if (parameters.Text("gt").Length == 0)
                    return new(1034, "CheckinCommunity_VerificationUnavailable".GetLocalized());
                var answer = await _showCaptcha(parameters, null);
                if (answer == null) return new(1034, "CheckinCommunity_VerificationCancelled".GetLocalized());
                var verified = await RequestVerificationAsync(identity, cookie,
                    ApiEndpoints.BbsVerifyVerificationUrl, answer.Value.GetRawText());
                header = HeaderNames.RpcChallenge;
                proof = verified.Text("challenge");
                if (proof.Length == 0) return new(1034, "CheckinCommunity_VerificationFailed".GetLocalized());
            }

            return await SignAsync(identity, cookie, header, proof);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
                                   or InvalidOperationException)
        {
            LocalDiagnostics.Trace.Add(Probe.社区校验, ex);
            DebugLog.Info(nameof(CommunityCheckinService), $"Verification interrupted ({ex.GetType().Name})");
            return new(1034, "CheckinCommunity_VerificationFailed".GetLocalized());
        }
    }

    private async Task<JsonElement> RequestVerificationAsync(AccountContext identity, string cookie, string url,
        string? body = null)
    {
        using var request = CreateAppRequest(identity, cookie, url, body);
        using var response = await _httpClient.SendAsync(request);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var retcode = json.RootElement.Get("retcode");
        return retcode.ValueKind == JsonValueKind.Number && retcode.TryGetInt32(out int code) && code == 0
            ? json.RootElement.Get("data").Clone()
            : default;
    }

    private static HttpRequestMessage CreateAppRequest(AccountContext identity, string cookie, string url, string? body)
    {
        var uri = new Uri(url);
        var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, uri);
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        request.Headers.Referrer = new Uri(ApiEndpoints.AppMihoyoBase);
        request.Headers.UserAgent.ParseAdd(identity.UserAgent.OkHttp);
        request.Headers.Add(HeaderNames.Cookie, cookie);
        request.Headers.Add(HeaderNames.DS, SignatureHelper.GetDsX6(uri.Query.TrimStart('?'), body ?? ""));
        request.Headers.Add(HeaderNames.RpcClientType, "2");
        request.Headers.Add(HeaderNames.RpcAppVersion, HeaderVersions.BbsCn);
        request.Headers.Add(HeaderNames.RpcChannel, Channels.MiyousheLuodi);
        MiHoYoHeaderFactory.ApplyDeviceIdentityHeaders(request, identity.Device, identity.Device.BbsDeviceId);
        request.Headers.Add(HeaderNames.RpcH265Supported, "1");
        request.Headers.Add(HeaderNames.RpcVerifyKey, GenshinApiEndpoints.PassportAppId);
        return request;
    }

    private async Task<SignResponse> SignAsync(AccountContext identity, string cookie,
        string? verificationHeader = null, string? proof = null)
    {
        var body = JsonSerializer.Serialize(new { gids = GenshinApiEndpoints.GenshinCommunityId });
        using var request = CreateAppRequest(identity, cookie, ApiEndpoints.BbsSignUrl, body);
        request.Headers.Add(HeaderNames.RpcCsmSource, "discussion");
        if (verificationHeader != null) request.Headers.Add(verificationHeader, proof);

        try
        {
            return await SendSignRequestAsync(request);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            LocalDiagnostics.Trace.Add(Probe.社区提交, ex);
            DebugLog.Info(nameof(CommunityCheckinService), $"Community submission unconfirmed ({ex.GetType().Name})");
            return new(null, null);
        }
    }

    private async Task<SignResponse> SendSignRequestAsync(HttpRequestMessage request)
    {
        using var response = await _httpClient.SendAsync(request);
        if (response.Headers.TryGetValues(HeaderNames.RpcAigis, out var aigis))
        {
            LocalDiagnostics.Mark(Probe.社区提交, (int)response.StatusCode);
            return new(1034, null, aigis.FirstOrDefault());
        }

        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("retcode", out var retcode) ||
            retcode.ValueKind != JsonValueKind.Number ||
            !retcode.TryGetInt32(out var code))
            return new(null, null);

        LocalDiagnostics.Mark(Probe.社区提交, (int)response.StatusCode, code);
        var message = root.TryGetProperty("message", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
        return new(code, code is 1028 or 1034 ? null : message);
    }

    private sealed record SignResponse(int? Code, string? Message, string? Aigis = null);
}
