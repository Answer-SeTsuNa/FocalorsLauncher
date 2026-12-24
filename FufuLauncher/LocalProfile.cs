using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using FufuLauncher.Helpers;

namespace FufuLauncher;

internal static class LocalProfile
{
    internal static bool Preview => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_RECT"));
    internal static string Home => Preview && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME"))
        ? Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME")!
        : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    internal static string Root => Path.Combine(Home, Preview ? "FufuLauncher.Local.Preview" : "FufuLauncher.Local");
    internal static string Backups => Path.Combine(Home, "FufuLauncher.Backups");
    internal static string Original => Path.Combine(Home, "FufuLauncher");
    static string CurrentData()
    {
        return MigrationSource.Resolve(Original);
    }

    static void CopyTree(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
        {
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("数据中含有链接，已停止迁移以保护原始数据。");
            var dest = Path.Combine(to, Path.GetFileName(file));
            File.Copy(file, dest);
            // File.Copy preserves read-only. Only the private copy must be writable for rollback.
            var attributes = File.GetAttributes(dest);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(dest, attributes & ~FileAttributes.ReadOnly);
            using var a = File.OpenRead(file);
            using var b = File.OpenRead(dest);
            if (!SHA256.HashData(a).SequenceEqual(SHA256.HashData(b))) throw new InvalidDataException("复制校验失败。");
        }
        foreach (var sub in Directory.EnumerateDirectories(from))
        {
            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("数据目录含有链接，无法自动迁移。");
            CopyTree(sub, Path.Combine(to, Path.GetFileName(sub)));
        }
    }

    static void EnsureIdle()
    {
        // Dedicated fixture homes never share the production profile.
        if (Preview && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_PROFILE_HOME"))) return;
        foreach (var proc in Process.GetProcessesByName("FufuLauncher"))
        {
            using (proc)
            {
                if (proc.Id != Environment.ProcessId && !proc.HasExited)
                    throw new MigrationBusyException();
            }
        }
    }

    // Windows user protection keeps the snapshots out of the application release.
    static void Backup(string data)
    {
        Directory.CreateDirectory(Backups);
        var path = Path.Combine(Backups, $"data-{DateTime.Now:yyyyMMdd-HHmmss-fff}.dpapi");
        using var buffer = new MemoryStream();
        ZipFile.CreateFromDirectory(data, buffer, CompressionLevel.Fastest, false);
        var plain = buffer.ToArray();
        var protectedBytes = ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
        File.WriteAllBytes(path,protectedBytes);
        var check = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
        if (!plain.AsSpan().SequenceEqual(check)) throw new InvalidDataException("无法验证本地备份。");
        CryptographicOperations.ZeroMemory(plain);
        CryptographicOperations.ZeroMemory(check);
    }

    internal static void CreateFreshProfile()
    {
        EnsureIdle();
        // An empty independent root prevents retrying the broken legacy path on restart.
        // Normal onboarding creates data/settings; legacy files are never changed here.
        Directory.CreateDirectory(Root);
    }

    internal static void Prepare(bool backupOnly, string? selectedDirectory = null)
    {
        if (Preview && !backupOnly && Environment.GetEnvironmentVariable("FUFU_PREVIEW_IMPORT") != "1") return;
        if (!backupOnly && Directory.Exists(Root)) return;
        EnsureIdle();
        var data = selectedDirectory == null ? CurrentData() : MigrationSource.Resolve(Original, selectedDirectory);
        if (!Directory.Exists(data))
        {
            if (backupOnly || selectedDirectory != null) throw new DirectoryNotFoundException();
            return;
        }
        if (!File.Exists(Path.Combine(data,"LocalSettings.db")))
            throw new FileNotFoundException();
        var stage = Path.Combine(Home,"FufuLauncher.Migration." + Guid.NewGuid().ToString("N"));
        if (Path.GetFullPath(stage).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(data)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("数据目录指向父级目录，不能安全迁移。");
        var staged = Path.Combine(stage,"Data");
        Exception? failure = null;
        try
        {
            CopyTree(data,staged);
            EnsureIdle();
            Backup(staged);
            if (backupOnly) return;
            var settings = Directory.CreateDirectory(Path.Combine(stage,"Settings"));
            File.WriteAllText(Path.Combine(settings.FullName,"paths.json"), JsonSerializer.Serialize(new {
                DataDir=Path.Combine(Root,"Data"), CacheDir=Path.Combine(Root,"Cache")
            }));
            File.WriteAllText(Path.Combine(stage,"migration.txt"), DateTimeOffset.Now.ToString("O"));
            EnsureIdle();
            Directory.Move(stage,Root);
        }
        catch (Exception ex)
        {
            failure = ex;
            throw;
        }
        finally
        {
            try
            {
                if (Directory.Exists(stage)) Directory.Delete(stage,true);
            }
            catch (Exception cleanup) when (failure != null && cleanup is IOException or UnauthorizedAccessException)
            {
                // Preserve the original issue so the user gets the correct recovery action.
                failure.Data["CleanupPending"] = true;
            }
        }
    }
}
