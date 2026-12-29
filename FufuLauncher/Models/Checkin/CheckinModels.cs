/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using FufuLauncher.Helpers;
using FufuLauncher.Messages;

namespace FufuLauncher.Models;

public class UnifiedCheckinResult
{
    private IEnumerable<CheckinTypeResult> ExecutedResults =>
        new[] { GameResult, CommunityResult, CloudGameResult }.Where(r => r.Executed);

    public bool HasNewCheckinResults => ExecutedResults.Any(r => !r.Success || r.SuccessCount > 0 || r.FailCount > 0);

    public bool OverallSuccess => NotificationType == NotificationType.Success;

    private bool HasPending => ExecutedResults.Any(r => r.PendingCount > 0);
    private bool HasFailure => ExecutedResults.Any(r => r.FailCount > 0 || (!r.Success && r.PendingCount == 0));

    public NotificationType NotificationType
    {
        get
        {
            // Merging by type alone loses partial successes across accounts.
            // A null item was skipped (e.g. an unsupported region), not completed.
            var completed = AccountResults.Any(a => a.Items.Any(i => i.Success == true));
            if (HasPending) return NotificationType.Warning;
            if (HasFailure) return completed ? NotificationType.Warning : NotificationType.Error;
            return completed ? NotificationType.Success : NotificationType.Information;
        }
    }

    public string Title => NotificationType switch
    {
        NotificationType.Success => "Checkin_Complete".GetLocalized(),
        NotificationType.Warning when !HasFailure => "Checkin_PendingTitle".GetLocalized(),
        NotificationType.Warning => "Checkin_PartialFailed".GetLocalized(),
        NotificationType.Information => "Account_DailyCheckin".GetLocalized(),
        _ => "Account_CheckinFailed".GetLocalized()
    };

    public string CardSummary => AccountResults is [{ Items: { Count: 1 or 2 } items }]
        ? string.Join(Environment.NewLine, items.Select(i => $"{i.TypeName} {i.Status}"))
        : SummaryMessage;

    internal string BuildSummary()
    {
        if (!ExecutedResults.Any()) return "Checkin_NotEnabled".GetLocalized();
        if (HasPending) return "Checkin_SignNotConfirmed".GetLocalized();
        var completed = AccountResults.Count(a => a.Items.Any(i => i.Success == true) &&
                                                  a.Items.All(i => i.Success != false));
        var failed = AccountResults.Count(a => a.Items.Any(i => i.Success == false));
        return NotificationType switch
        {
            NotificationType.Information => "Status_Skipped".GetLocalized(),
            NotificationType.Success => string.Format("Checkin_AllAccountsSuccess".GetLocalized(), completed),
            NotificationType.Warning when completed > 0 && failed > 0 =>
                string.Format("Checkin_PartialSuccess".GetLocalized(), completed, failed),
            NotificationType.Warning => string.Format("Checkin_SuccessFailCount".GetLocalized(),
                AccountResults.Sum(a => a.Items.Count(i => i.Success == true)),
                AccountResults.Sum(a => a.Items.Count(i => i.Success == false))),
            _ => failed > 0 ? string.Format("Checkin_AllFailed".GetLocalized(), failed)
                : "Checkin_ExecuteFailed".GetLocalized()
        };
    }

    public CheckinTypeResult GameResult
    {
        get;
        set;
    } = new() { TypeName = "Checkin_GameCheckin".GetLocalized() };

    public CheckinTypeResult CommunityResult
    {
        get;
        set;
    } = new() { TypeName = "Checkin_CommunityCheckin".GetLocalized() };

    public CheckinTypeResult CloudGameResult
    {
        get;
        set;
    } = new() { TypeName = "CheckinCloud_Title".GetLocalized() };

    public string SummaryMessage
    {
        get;
        set;
    } = "";

    public string GameSignDays
    {
        get;
        set;
    } = "";

    public string GameRewardItem
    {
        get;
        set;
    } = "";

    public List<AccountCheckinDetail> AccountResults
    {
        get;
        set;
    } = new();

    public string GetDetailedSummary()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var account in AccountResults)
        {
            if (AccountResults.Count > 1) sb.AppendLine($"[{account.Nickname}]");
            foreach (var item in account.Items)
            {
                string status = item.Status;
                string extra = string.IsNullOrEmpty(item.Message) || item.Message == status || item.Message == SummaryMessage
                    ? "" : $" - {item.Message}";
                sb.AppendLine($"  {item.TypeName}: {status}{extra}");
            }
        }

        sb.AppendLine(SummaryMessage);
        return sb.ToString().TrimEnd();
    }
}

public class CheckinTypeResult
{
    // Structured evidence only. Never persist Message, Details or any account data.
    internal CheckinOutcome? Observation { get; set; }
    internal CheckinRefresh Refresh { get; set; }
    internal int? QueryCode { get; set; }
    internal int? SubmitCode { get; set; }

    public string TypeName
    {
        get;
        set;
    } = "";

    public bool Executed
    {
        get;
        set;
    }

    public bool Success
    {
        get;
        set;
    }

    public string Message
    {
        get;
        set;
    } = "";

    public int SuccessCount
    {
        get;
        set;
    }

    public int FailCount
    {
        get;
        set;
    }

    public int SkippedCount
    {
        get;
        set;
    }

    public int PendingCount { get; set; }

    public List<string> Details
    {
        get;
        set;
    } = new();

    public string GetSummary()
    {
        var countMsg = SuccessCount > 0 ? string.Format("Checkin_AccountsSuccess".GetLocalized(), SuccessCount) : "";
        var failMsg = FailCount > 0 ? string.Format("Checkin_AccountsFailed".GetLocalized(), FailCount) : "";
        var sep = string.IsNullOrEmpty(countMsg) || string.IsNullOrEmpty(failMsg) ? "" : "，";
        var msg = string.Join("，", new[] { countMsg, failMsg }.Where(s => !string.IsNullOrEmpty(s)));
        if (!string.IsNullOrEmpty(Message)) msg += $" | {Message}";
        return msg;
    }
}

public sealed record CheckinItem(string TypeName, bool? Success, string Message, bool Pending = false)
{
    public string Status => Success switch
    {
        true => "Status_Completed".GetLocalized(),
        false => "Status_Failure".GetLocalized(),
        null when Pending => "Checkin_Pending".GetLocalized(),
        null => "Status_Skipped".GetLocalized()
    };
}

public class AccountCheckinDetail
{
    public string Nickname
    {
        get;
        set;
    } = "";

    public List<CheckinItem> Items
    {
        get;
        set;
    } = new();
}

public class AccountCredentials
{
    internal Guid CheckinSeries { get; init; }

    public string Uid
    {
        get;
        set;
    } = "";

    public string Cookie
    {
        get;
        set;
    } = "";

    public string Stuid
    {
        get;
        set;
    } = "";

    public string Nickname
    {
        get;
        set;
    } = "";

    public string ConfigPath
    {
        get;
        set;
    } = "";

    public string CloudComboToken
    {
        get;
        set;
    } = "";

}
