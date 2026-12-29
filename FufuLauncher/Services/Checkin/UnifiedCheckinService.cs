/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Diagnostics;
using System.Text.Json;
using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using FufuLauncher.Models;
using MihoyoBBS;
using AccountServerType = FufuLauncher.Models.MiHoYo.Identity.ServerType;

namespace FufuLauncher.Services;

public class UnifiedCheckinService : IUnifiedCheckinService
{
    private readonly ILocalSettingsService _localSettingsService;
    private readonly IHoyoverseCheckinService _gameCheckinService;
    private readonly ICommunityCheckinService _communityCheckinService;
    private readonly ICloudGameCheckinService _cloudGameCheckinService;
    private readonly AccountManager _accountManager;
    private readonly IHoyolabRoleResolverService _hoyolabRoleResolverService;
    private readonly MiyousheGameCheckinService _miyousheGameCheckinService;
    private readonly SemaphoreSlim _executionGate = new(1);

    public UnifiedCheckinService(
        ILocalSettingsService localSettingsService,
        IHoyoverseCheckinService gameCheckinService,
        ICommunityCheckinService communityCheckinService,
        ICloudGameCheckinService cloudGameCheckinService,
        AccountManager accountManager,
        IHoyolabRoleResolverService hoyolabRoleResolverService,
        MiyousheGameCheckinService miyousheGameCheckinService)
    {
        _localSettingsService = localSettingsService;
        _gameCheckinService = gameCheckinService;
        _communityCheckinService = communityCheckinService;
        _cloudGameCheckinService = cloudGameCheckinService;
        _accountManager = accountManager;
        _hoyolabRoleResolverService = hoyolabRoleResolverService;
        _miyousheGameCheckinService = miyousheGameCheckinService;
    }

    public async Task<UnifiedCheckinResult> ExecuteAllCheckinsAsync(IProgress<string>? progress = null, bool automatic = false)
    {
        await _executionGate.WaitAsync();
        try
        {
            LocalDiagnostics.Mark(Probe.签到开始);
            var result = await ExecuteAllCoreAsync(progress, automatic);
            LocalDiagnostics.RecordCheckin(result);
            return result;
        }
        catch (Exception error)
        {
            LocalDiagnostics.Trace.Add(Probe.签到结束, error);
            throw;
        }
        finally
        {
            _executionGate.Release();
        }
    }

    private async Task<UnifiedCheckinResult> ExecuteAllCoreAsync(IProgress<string>? progress, bool automatic)
    {
        var result = new UnifiedCheckinResult();

        var store = new CheckinSettingsStore(_localSettingsService);
        var defaults = await store.LoadDefaultsAsync();
        var isBatchCheckinEnabled = await store.ReadBoolAsync("IsBatchCheckinEnabled", false);


        var allEntries = _accountManager.GetAllAccounts();
        var credentialsList = new List<AccountCredentials>();
        foreach (var entry in allEntries)
        {
            var cookies = await _accountManager.LoadCookiesAsync(entry.Id);
            if (cookies == null || cookies.Count == 0)
                continue;

            string cookieStr = string.Join("; ", cookies.Select(kv => $"{kv.Key}={kv.Value}"));


            string cloudTokenKey = $"CloudComboToken_{entry.Stuid}";
            var cloudTokenObj = await _localSettingsService.ReadSettingAsync(cloudTokenKey);
            string cloudComboToken = cloudTokenObj?.ToString() ?? "";

            credentialsList.Add(new AccountCredentials
            {
                Uid = entry.Stuid,
                Cookie = cookieStr,
                Stuid = entry.Stuid,
                Nickname = entry.Nickname ?? string.Format("Checkin_DefaultUser".GetLocalized(), entry.Stuid),
                ConfigPath = entry.Id,
                CheckinSeries = entry.CheckinSeries,
                CloudComboToken = cloudComboToken
            });
        }

        if (credentialsList.Count == 0)
        {
            LocalDiagnostics.Mark(Probe.无可用登录凭据);
            result.SummaryMessage = "Checkin_NoBoundAccount".GetLocalized();
            result.GameResult.Executed = true;
            return result;
        }

        var disabledUids = await LoadDisabledUidsAsync();
        List<AccountCredentials> activeAccounts;
        if (isBatchCheckinEnabled)
        {
            activeAccounts = CheckinSettingsStore.ApplyOrder(
                credentialsList.Where(a => !disabledUids.Contains(a.Uid)),
                await store.LoadOrderAsync(), a => a.ConfigPath);
        }
        else
        {
            var activeId = _accountManager.ActiveAccountId;
            activeAccounts = credentialsList.Where(a => a.ConfigPath == activeId).ToList();
        }

        if (activeAccounts.Count == 0)
        {
            LocalDiagnostics.Mark(Probe.无选中账号);
            result.SummaryMessage = isBatchCheckinEnabled
                ? "Checkin_AllDisabled".GetLocalized()
                : "Checkin_AccountNotFound".GetLocalized();
            result.GameResult.Message = result.SummaryMessage;
            result.GameResult.Executed = true;
            return result;
        }

        for (int i = 0; i < activeAccounts.Count; i++)
        {
            var account = activeAccounts[i];
            var options = isBatchCheckinEnabled
                ? await store.LoadAccountAsync(account.ConfigPath) ?? defaults
                : defaults;
            LocalDiagnostics.Trace.Add(Probe.签到项, ordinal: i + 1);
            var accountResult = await ExecuteAccountCheckinsAsync(account, options, disabledUids, progress);
            // Persist one typed result per login, before merging accounts. Never pass
            // credentials, messages or role details to the history writer.
            if (IsSameLogin(account) && (accountResult.GameResult.Executed || accountResult.CommunityResult.Executed))
            {
                var observation = CheckinHistory.Capture(account.CheckinSeries, automatic, accountResult, DateTimeOffset.UtcNow);
                await CheckinHistory.RecordAsync(observation);
            }
            MergeResult(result.GameResult, accountResult.GameResult);
            MergeResult(result.CommunityResult, accountResult.CommunityResult);
            MergeResult(result.CloudGameResult, accountResult.CloudGameResult);
            result.AccountResults.AddRange(accountResult.AccountResults);
            if (!string.IsNullOrEmpty(accountResult.GameSignDays))
            {
                result.GameSignDays = accountResult.GameSignDays;
                result.GameRewardItem = accountResult.GameRewardItem;
            }

            if (i < activeAccounts.Count - 1 && (accountResult.GameResult.Executed ||
                                                 accountResult.CommunityResult.Executed ||
                                                 accountResult.CloudGameResult.Executed))
                await Task.Delay(Random.Shared.Next(2000, 5000));
        }

        result.SummaryMessage = result.BuildSummary();
        DebugLog.Info("UnifiedCheckinService", $"[UnifiedCheckin] {result.SummaryMessage}");
        return result;
    }

    private static void MergeResult(CheckinTypeResult target, CheckinTypeResult source)
    {
        if (!source.Executed) return;
        target.Success = !target.Executed ? source.Success : target.Success && source.Success;
        target.Executed = true;
        target.SuccessCount += source.SuccessCount;
        target.FailCount += source.FailCount;
        target.SkippedCount += source.SkippedCount;
        target.PendingCount += source.PendingCount;
        target.Details.AddRange(source.Details);
        target.Message = target.PendingCount > 0 ? "Checkin_SignNotConfirmed".GetLocalized()
            : string.Format("Checkin_SuccessFailCount".GetLocalized(), target.SuccessCount, target.FailCount);
    }

    private async Task<UnifiedCheckinResult> ExecuteAccountCheckinsAsync(AccountCredentials credentials,
        CheckinOptions options, HashSet<string> disabledUids, IProgress<string>? progress)
    {
        var result = new UnifiedCheckinResult();
        var activeAccounts = new List<AccountCredentials> { credentials };
        var gameEnabled = options.IsGameCheckinEnabled;
        var communityEnabled = options.IsCommunityCheckinEnabled;
        var cloudGameEnabled = options.IsCloudGameCheckinEnabled;
        var enabledGames = options.GetEnabledGames();
        void Report(string msg) => progress?.Report(msg);

        async Task<string?> RefreshForGameAsync()
        {
            result.GameResult.Refresh = CheckinRefresh.Failed;
            var updated = await RefreshCheckinCookieAsync(credentials);
            if (!string.IsNullOrEmpty(updated)) result.GameResult.Refresh = CheckinRefresh.Updated;
            return updated;
        }

        if (gameEnabled)
        {
            var gameSw = Stopwatch.StartNew();
            result.GameResult.Executed = true;
            try
            {
                foreach (var account in activeAccounts)
                {
                    Report($"[{account.Nickname}] {"Checkin_GameCheckinProgress".GetLocalized()}");
                    try
                    {
                        bool isOs = account.ConfigPath.StartsWith("os_");
                        string signResult;
                        bool success;
                        bool newlySigned = false;

                        if (isOs)
                        {
                            var rolesResult = await _hoyolabRoleResolverService.ResolveRolesAsync(account.Cookie);
                            if (!rolesResult.HasRoles)
                            {
                                signResult = rolesResult.Message;
                                success = false;
                            }
                            else
                            {
                                var os = new HoyolabCheckinService();
                                await os.InitializeAsync(account.Cookie,
                                    rolesResult.Roles.Select(ToOsAccountItem).ToList());
                                var osSignResult = await os.SignAccountWithResultAsync(account.Cookie, disabledUids);
                                signResult = osSignResult.Message;
                                success = osSignResult.Success;
                                newlySigned = osSignResult.NewlySignedCount > 0;
                                result.GameSignDays = HoyolabCheckinService.LastSignDays.ToString();
                                result.GameRewardItem = HoyolabCheckinService.LastRewardItem;
                            }
                        }
                        else
                        {
                            var roleResults = await _miyousheGameCheckinService.ExecuteAsync(account, disabledUids,
                                RefreshForGameAsync, progress, enabledGames);
                            success = roleResults.All(r => r.Success != false);
                            if (success && roleResults.Any(r => r.Success == true) && !roleResults.Any(r => r.NewlySigned))
                                result.GameResult.Observation = CheckinOutcome.Already;
                            if (!success && roleResults.Any(r => r.NewlySigned))
                                result.GameResult.Observation = CheckinOutcome.Partial;
                            if (!success) result.GameResult.FailCount++;
                            else if (roleResults.Any(r => r.NewlySigned)) result.GameResult.SuccessCount++;
                            else result.GameResult.SkippedCount++;
                            result.AccountResults.Add(new AccountCheckinDetail
                            {
                                Nickname = account.Nickname,
                                Items =
                                {
                                    new("Checkin_GameCheckin".GetLocalized(),
                                        success ? roleResults.Any(r => r.Success == true) ? true : null : false,
                                        MiyousheRoleCheckinResult.GetFailureSummary(roleResults))
                                }
                            });
                            var genshinResult =
                                roleResults.FirstOrDefault(r => r.GameBiz == "hk4e_cn" && r.Success == true);
                            if (genshinResult != null)
                            {
                                result.GameSignDays = genshinResult.SignDays.ToString();
                                result.GameRewardItem = genshinResult.RewardItem;
                            }

                            continue;
                        }

                        if (!success) result.GameResult.FailCount++;
                        else if (newlySigned) result.GameResult.SuccessCount++;
                        else result.GameResult.SkippedCount++;

                        result.AccountResults.Add(new AccountCheckinDetail
                        {
                            Nickname = account.Nickname,
                            Items =
                            {
                                new("Checkin_GameCheckin".GetLocalized(), success,
                                    success ? "Status_Completed".GetLocalized() : signResult)
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        LocalDiagnostics.Trace.Add(Probe.游戏签到异常, ex);
                        DebugLog.Info(nameof(UnifiedCheckinService), $"Game check-in failed ({ex.GetType().Name})");
                        result.GameResult.FailCount++;
                        result.AccountResults.Add(new AccountCheckinDetail
                        {
                            Nickname = account.Nickname,
                            Items = { new("Checkin_GameCheckin".GetLocalized(), false, "Checkin_ExecuteFailed".GetLocalized()) }
                        });
                    }
                }

                result.GameResult.Success = result.GameResult.FailCount == 0;
                result.GameResult.Message = string.Format("Checkin_SuccessFailCount".GetLocalized(),
                    result.GameResult.SuccessCount, result.GameResult.FailCount);
            }
            catch (Exception ex)
            {
                LocalDiagnostics.Trace.Add(Probe.游戏签到异常, ex);
                result.GameResult.Success = false;
                result.GameResult.FailCount++;
                result.GameResult.Message = string.Format("CheckinGame_Exception".GetLocalized(), ex.Message);
                AddAccountFailure(result, credentials, "Checkin_GameCheckin", "Checkin_ExecuteFailed".GetLocalized());
                DebugLog.Info("UnifiedCheckinService", $"[UnifiedCheckin] Game check-in error: {ex.Message}");
            }

            gameSw.Stop();
            DebugLog.Info("UnifiedCheckinService",
                $"[UnifiedCheckin] Game check-in took {gameSw.ElapsedMilliseconds}ms");
        }


        if (communityEnabled)
        {
            var communitySw = Stopwatch.StartNew();
            result.CommunityResult.Executed = true;
            try
            {
                foreach (var account in activeAccounts)
                {
                    if (account.ConfigPath.StartsWith("os_"))
                    {
                        result.CommunityResult.Observation = CheckinOutcome.Skipped;
                        Report($"[{account.Nickname}] {"Checkin_OSAccountSkippedCommunity".GetLocalized()}");
                        var acct = result.AccountResults.FirstOrDefault(a => a.Nickname == account.Nickname);
                        if (acct != null)
                            acct.Items.Add(new("Checkin_CommunityCheckin".GetLocalized(), null,
                                "Checkin_OSAccountSkipped".GetLocalized()));
                        else
                            result.AccountResults.Add(new AccountCheckinDetail
                            {
                                Nickname = account.Nickname,
                                Items =
                                {
                                    new("Checkin_CommunityCheckin".GetLocalized(), null,
                                        "Checkin_OSAccountSkipped".GetLocalized())
                                }
                            });
                        continue;
                    }

                    Report($"[{account.Nickname}] {"Checkin_CommunityCheckinProgress".GetLocalized()}");
                    // Game and community run in sequence. A game refresh already
                    // used the one web login renewal allowed for this account.
                    Func<Task<bool>>? refresh = result.GameResult.Refresh == CheckinRefresh.None
                        ? async () => !string.IsNullOrEmpty(await RefreshCheckinCookieAsync(account))
                        : null;
                    var communityResult = await _communityCheckinService.ExecuteCheckinAsync(account, refresh);

                    result.CommunityResult.Observation = communityResult.Observation;
                    result.CommunityResult.Refresh = communityResult.Refresh;
                    result.CommunityResult.QueryCode = communityResult.QueryCode;
                    result.CommunityResult.SubmitCode = communityResult.SubmitCode;
                    result.CommunityResult.SuccessCount += communityResult.SuccessCount;
                    result.CommunityResult.FailCount += communityResult.FailCount;
                    result.CommunityResult.SkippedCount += communityResult.SkippedCount;
                    result.CommunityResult.PendingCount += communityResult.PendingCount;
                    result.CommunityResult.Details.AddRange(communityResult.Details);

                    bool completed = communityResult.Success || communityResult.SkippedCount > 0;
                    bool pending = communityResult.PendingCount > 0;
                    if (!completed && !pending && communityResult.FailCount == 0) result.CommunityResult.FailCount++;
                    var detail = result.AccountResults.FirstOrDefault(a => a.Nickname == account.Nickname);
                    var item = new CheckinItem("Checkin_CommunityCheckin".GetLocalized(),
                        pending ? null : completed, communityResult.Message, pending);
                    if (detail != null)
                        detail.Items.Add(item);
                    else
                        result.AccountResults.Add(new AccountCheckinDetail
                        {
                            Nickname = account.Nickname,
                            Items = { item }
                        });
                }

                result.CommunityResult.Success = result.CommunityResult.FailCount == 0 && result.CommunityResult.PendingCount == 0;
                result.CommunityResult.Message = result.CommunityResult.PendingCount > 0
                    ? "Checkin_SignNotConfirmed".GetLocalized()
                    : result.CommunityResult.Success
                        ? "Checkin_AllDone".GetLocalized()
                        : string.Format("Checkin_CountFailed".GetLocalized(), result.CommunityResult.FailCount);
            }
            catch (Exception ex)
            {
                LocalDiagnostics.Trace.Add(Probe.社区签到异常, ex);
                result.CommunityResult.Success = false;
                result.CommunityResult.FailCount++;
                result.CommunityResult.Message = string.Format("CheckinCommunity_Exception".GetLocalized(), ex.Message);
                AddAccountFailure(result, credentials, "Checkin_CommunityCheckin", "Checkin_ExecuteFailed".GetLocalized());
                DebugLog.Info("UnifiedCheckinService", $"[UnifiedCheckin] Community check-in error: {ex.Message}");
            }

            communitySw.Stop();
            DebugLog.Info("UnifiedCheckinService",
                $"[UnifiedCheckin] Community check-in took {communitySw.ElapsedMilliseconds}ms");
        }


        if (cloudGameEnabled)
        {
            var cloudSw = Stopwatch.StartNew();
            result.CloudGameResult.Executed = true;
            try
            {
                bool hasAnyCredential = activeAccounts.Any(a => !string.IsNullOrEmpty(a.CloudComboToken));
                if (!hasAnyCredential)
                {
                    LocalDiagnostics.Mark(Probe.云游戏凭据不全);
                    result.CloudGameResult.Success = false;
                    result.CloudGameResult.FailCount++;
                    result.CloudGameResult.Message = "Checkin_NoCloudCredential".GetLocalized();
                    AddAccountFailure(result, credentials, "Checkin_CloudGameCheckin",
                        "Checkin_NotConfiguredCredential".GetLocalized());
                }
                else
                {
                    foreach (var account in activeAccounts)
                    {
                        if (account.ConfigPath.StartsWith("os_"))
                        {
                            result.CloudGameResult.SkippedCount++;
                            continue;
                        }

                        if (string.IsNullOrEmpty(account.CloudComboToken))
                        {
                            result.CloudGameResult.SkippedCount++;
                            var cd = result.AccountResults.FirstOrDefault(a => a.Nickname == account.Nickname);
                            if (cd != null)
                                cd.Items.Add(new("Checkin_CloudGameCheckin".GetLocalized(), null,
                                    "Checkin_NotConfiguredCredential".GetLocalized()));
                            continue;
                        }

                        Report($"[{account.Nickname}] {"Checkin_CloudGameCheckinProgress".GetLocalized()}");
                        var cloudResult =
                            await _cloudGameCheckinService.ExecuteCheckinAsync(account.Uid, account.CloudComboToken);
                        result.CloudGameResult.SuccessCount += cloudResult.SuccessCount;
                        result.CloudGameResult.FailCount += cloudResult.FailCount;
                        result.CloudGameResult.SkippedCount += cloudResult.SkippedCount;
                        result.CloudGameResult.Details.AddRange(cloudResult.Details);

                        bool success = cloudResult.Success;
                        if (!success && cloudResult.FailCount == 0) result.CloudGameResult.FailCount++;
                        string itemMessage = success ? "Status_Completed".GetLocalized() : cloudResult.Message;
                        var cdd = result.AccountResults.FirstOrDefault(a => a.Nickname == account.Nickname);
                        if (cdd != null)
                            cdd.Items.Add(new("Checkin_CloudGameCheckin".GetLocalized(), success, itemMessage));
                        else
                            result.AccountResults.Add(new AccountCheckinDetail
                            {
                                Nickname = account.Nickname,
                                Items =
                                {
                                    new("Checkin_CloudGameCheckin".GetLocalized(), success, itemMessage)
                                }
                            });
                    }

                    result.CloudGameResult.Success = result.CloudGameResult.FailCount == 0;
                    result.CloudGameResult.Message = result.CloudGameResult.Success
                        ? "Checkin_AllDone".GetLocalized()
                        : string.Format("Checkin_CountFailed".GetLocalized(), result.CloudGameResult.FailCount);
                }
            }
            catch (Exception ex)
            {
                LocalDiagnostics.Trace.Add(Probe.云游戏签到, ex);
                result.CloudGameResult.Success = false;
                result.CloudGameResult.FailCount++;
                result.CloudGameResult.Message = string.Format("CheckinCloud_Exception".GetLocalized(), ex.Message);
                AddAccountFailure(result, credentials, "Checkin_CloudGameCheckin", "Checkin_ExecuteFailed".GetLocalized());
                DebugLog.Info("UnifiedCheckinService", $"[UnifiedCheckin] Cloud game check-in error: {ex.Message}");
            }

            cloudSw.Stop();
            DebugLog.Info("UnifiedCheckinService",
                $"[UnifiedCheckin] Cloud game check-in took {cloudSw.ElapsedMilliseconds}ms");
        }

        return result;
    }

    private static void AddAccountFailure(UnifiedCheckinResult result, AccountCredentials account,
        string typeKey, string message)
    {
        var detail = result.AccountResults.FirstOrDefault();
        if (detail == null)
        {
            detail = new AccountCheckinDetail { Nickname = account.Nickname };
            result.AccountResults.Add(detail);
        }

        detail.Items.Add(new(typeKey.GetLocalized(), false, message));
    }

    private bool IsSameLogin(AccountCredentials account) =>
        account.CheckinSeries != Guid.Empty && _accountManager.GetAllAccounts().Any(
            entry => entry.Id == account.ConfigPath && entry.CheckinSeries == account.CheckinSeries);

    private async Task<string?> RefreshCheckinCookieAsync(AccountCredentials account)
    {
        if (!IsSameLogin(account)) return null;
        var cookies = await _accountManager.LoadCookiesAsync(account.ConfigPath);
        if (cookies == null || MiHoYo.AccountCookieIdentity.GetUid(cookies) != account.Stuid) return null;
        using var refreshService = new TokenRefreshService();

        var refreshed = await refreshService.RefreshCookieAsync(cookies, AccountServerType.Cn, forceRefresh: true);
        if (refreshed == null || !IsSameLogin(account) || MiHoYo.AccountCookieIdentity.GetUid(refreshed) != account.Stuid)
            return null;
        if (!await _accountManager.UpdateCookiesAsync(account.ConfigPath, cookies, refreshed))
        {
            refreshed = await _accountManager.LoadCookiesAsync(account.ConfigPath);
            if (refreshed == null || MiHoYo.AccountCookieIdentity.GetUid(refreshed) != account.Stuid) return null;
        }
        if (!IsSameLogin(account)) return null;
        account.Cookie = string.Join("; ", refreshed.Select(kv => $"{kv.Key}={kv.Value}"));
        return account.Cookie;
    }

    private async Task<HashSet<string>> LoadDisabledUidsAsync()
    {
        var disabledUidsJson = await _localSettingsService.ReadSettingAsync("CheckinDisabledUids");
        if (disabledUidsJson != null)
        {
            try
            {
                var list = JsonSerializer.Deserialize<List<string>>(disabledUidsJson.ToString() ?? "[]");
                if (list != null) return new HashSet<string>(list);
            }
            catch
            {
            }
        }

        return new HashSet<string>();
    }

    private static OsAccountItem ToOsAccountItem(GameRoleInfo role)
    {
        return new OsAccountItem
        {
            GameUid = role.game_uid,
            Region = role.region,
            Nickname = role.nickname
        };
    }
}
