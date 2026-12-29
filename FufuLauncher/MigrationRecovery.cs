using FufuLauncher.Helpers;

namespace FufuLauncher;

// Keep the profile gate on one thread and release it before the window asks for input.
internal static class MigrationRecovery
{
    internal static MigrationAdvice? TryPrepare(bool backupOnly = false, string? selected = null, bool fresh = false)
    {
        if (!backupOnly && !fresh && Directory.Exists(LocalProfile.Root)) return null;
        bool locked = false;
        try
        {
            var name = LocalProfile.Preview && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME"))
                ? @"Local\FufuLauncher.ProfileMigration.Preview" : @"Local\FufuLauncher.ProfileMigration";
            using var gate = new Mutex(false, name);
            try { locked = gate.WaitOne(TimeSpan.FromSeconds(3)); }
            catch (AbandonedMutexException) { locked = true; }
            if (!locked)
            {
                LocalDiagnostics.Mark(Probe.导入任务占用);
                return new("正在处理旧数据", "正在导入或备份，请等待完成后再点「重试」，无需重复打开。", false);
            }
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
            LocalDiagnostics.Remember(ex, Probe.旧数据导入);
            var advice = MigrationAdvice.Describe(ex);
            if (!locked)
                return new("暂时无法开始导入", "请退出其他启动器，稍后再点「重试」。如果仍无法打开，请重新登录 Windows。", false);
            if (fresh)
                return new("暂时无法创建新配置", "请检查系统盘的可用空间，并确认当前 Windows 账户能写入本地文件夹，再点「重试」。", false);
            if (ex.Data.Contains("CleanupPending"))
                advice = advice with { Action = advice.Action + " 部分临时文件暂未清理。" };
            return advice;
        }
    }
}
