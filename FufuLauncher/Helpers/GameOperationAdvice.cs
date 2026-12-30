namespace FufuLauncher.Helpers;

internal static class GameOperationAdvice
{
    internal static string Describe(Exception error)
    {
        var issue = LocalDiagnostics.Remember(error);
        if (error is AggregateException { InnerExceptions.Count: > 1 })
            return "GameServer_RestoreIncomplete".GetLocalized();

        if (error is InvalidOperationException)
        {
            foreach (string key in new[] { "GameServer_CloseGameFirst", "GameServer_OperationInProgress",
                         "GameServer_ClientConversionRequired" })
            {
                string message = key.GetLocalized();
                if (error.Message == message) return message;
            }
        }

        return (issue switch
        {
            LocalIssue.Locked or LocalIssue.Permission => "GameServer_FilesLocked",
            LocalIssue.Missing or LocalIssue.Data => "GameServer_IncompleteAssets",
            LocalIssue.Disk => "GameServer_NotEnoughSpace",
            _ => "GameServer_RetryOperation"
        }).GetLocalized();
    }
}
