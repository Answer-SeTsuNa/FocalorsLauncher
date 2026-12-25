using System.IO.Compression;
using System.Security.Cryptography;

namespace FufuLauncher.Helpers;

internal static class UiResourceRecovery
{
    private const string MainName = "FufuLauncher.pri";
    private const int MaxSize = 32 * 1024 * 1024;

    internal static void EnsureForProcess()
    {
        if (Environment.ProcessPath is not { } exe) return;
        var version = typeof(UiResourceRecovery).Assembly.GetName().Version?.ToString(3);
        if (version != null) Ensure(exe, version);
    }

    // A shell link can have any name. Only the actual apphost filename matters to WinUI.
    internal static void Ensure(string exe, string version)
    {
        try
        {
            var directory = Path.GetDirectoryName(exe)!;
            var target = Path.ChangeExtension(exe, ".pri");
            var canonical = Path.GetFileName(target).Equals(MainName, StringComparison.OrdinalIgnoreCase);
            // Never overwrite a different application's PRI when an EXE has been renamed.
            if (!canonical && File.Exists(target)) return;

            using var zip = ZipFile.OpenRead(Path.Combine(directory, "LocalFiles", "WinUI.zip"));
            if (zip.Entries.Count != 1) return;
            var entry = zip.Entries[0];
            var expected = Path.GetFileNameWithoutExtension(entry.Name);
            if (entry.Length is <= 0 or > MaxSize || expected.Length != 64 ||
                entry.FullName != $"{version}/{expected}.pri") return;
            if (File.Exists(target))
            {
                var file = new FileInfo(target);
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return;
                if (file.Length == entry.Length)
                {
                    using var current = file.OpenRead();
                    if (Convert.ToHexString(SHA256.HashData(current)) == expected) return;
                }
            }

            using var input = entry.Open();
            var bytes = new byte[(int)entry.Length];
            input.ReadExactly(bytes);
            if (input.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != expected) return;

            // Only publish a complete file on the same volume, even on interrupted writes.
            string temp = Path.Combine(directory, $".focalors-{Guid.NewGuid():N}.tmp");
            var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (output) output.Write(bytes);
                File.Move(temp, target, overwrite: canonical);
            }
            finally { File.Delete(temp); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Missing backups and read-only installations must not block a healthy installation.
            System.Diagnostics.Debug.WriteLine($"WinUI resource recovery unavailable: {ex.GetType().Name}");
        }
    }
}
