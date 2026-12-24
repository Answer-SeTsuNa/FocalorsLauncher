using FufuLauncher.Helpers;

namespace FufuLauncher;

// Keep the profile gate on one thread and release it before the window asks for input.
internal static class MigrationRecovery
{
    internal static MigrationAdvice? TryPrepare(bool backupOnly = false, string? selected = null, bool fresh = false)
    {
        bool locked = false;
        try
        {
            using var gate = new Mutex(false, @"Local\FufuLauncher.ProfileMigration");
            try { locked = gate.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { locked = true; }
            if (!locked) throw new MigrationBusyException();
            try
            {
                if (fresh) LocalProfile.CreateFreshProfile();
                else LocalProfile.Prepare(backupOnly, selected);
                return null;
            }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var advice = MigrationAdvice.Describe(ex);
            if (!locked && ex is not MigrationBusyException)
                return new("暂时无法开始导入", "请退出其他启动器，稍后再点「重试」。如果仍无法打开，请重新登录 Windows。", false);
            if (fresh && ex is not MigrationBusyException)
                return new("暂时无法创建新配置", "请检查系统盘的可用空间，并确认当前 Windows 账户能写入本地文件夹，再点「重试」。", false);
            if (ex.Data.Contains("CleanupPending"))
                advice = advice with { Action = advice.Action + " 部分临时文件暂未清理。" };
            return advice;
        }
    }
}
