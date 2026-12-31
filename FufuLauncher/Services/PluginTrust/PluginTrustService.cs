using System.Security.Cryptography;
using System.Text;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public enum PluginTrustState { Official, InvalidOfficial, Trusted, Untrusted, Changed, Invalid }

public sealed record PluginTrustInfo(string FilePath, string Fingerprint, PluginTrustState State)
{
    internal bool IsLite => string.Equals(Path.GetFileName(Path.GetDirectoryName(FilePath)),
        PluginInjectionResolver.LitePluginFolderName, StringComparison.OrdinalIgnoreCase);
    internal string OfficialName => IsLite ? "轻量插件" : "主插件";
    public bool Allowed => State is PluginTrustState.Official or PluginTrustState.Trusted;
    public string Message => State switch
    {
        PluginTrustState.InvalidOfficial => $"{OfficialName}或配套文件的签名缺失或不匹配。请用可信的完整安装包修复后重试。",
        PluginTrustState.Invalid => "无法核对插件文件。请在「插件管理」检查文件夹和读取权限，移除链接或重复文件后重试。",
        PluginTrustState.Untrusted => "发现尚未信任的第三方插件。请在「插件管理」确认来源或停用该插件。",
        PluginTrustState.Changed => "第三方插件文件已变化。请在「插件管理」重新确认来源或停用该插件。",
        PluginTrustState.Official => $"{OfficialName}本地签名验证通过",
        _ => "已信任此版本"
    };
}

// This lease keeps verified files open without write/delete sharing through the launch handoff.
internal sealed class PluginTrustLease : IDisposable
{
    private readonly List<FileStream> _files = new();
    internal List<PluginTrustInfo> Reviews { get; } = new();
    internal PluginTrustInfo? Blocked => Reviews.FirstOrDefault(item =>
        item.State is PluginTrustState.Invalid or PluginTrustState.InvalidOfficial)
        ?? Reviews.FirstOrDefault(item => !item.Allowed);

    internal FileStream Open(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _files.Add(stream);
        return stream;
    }

    public void Dispose()
    {
        foreach (var stream in _files) stream.Dispose();
        _files.Clear();
    }
}

public sealed class PluginTrustService
{
    private const string CompanionSuffix = ".focalors-off";
    private const string MainDirectory = PluginInjectionResolver.MainPluginFolderName;
    private const string MainFile = PluginInjectionResolver.MainPluginDllName;
    private const string LiteDirectory = PluginInjectionResolver.LitePluginFolderName;
    private const string LiteFile = PluginInjectionResolver.LitePluginDllName;
    internal const string LiteRole = "Plugins/" + LiteDirectory + "/" + LiteFile;
    private static bool IsOfficialFolder(string folder) => Names.Equals(folder, MainDirectory) || Names.Equals(folder, LiteDirectory);
    internal const string MainRole = "Plugins/" + MainDirectory + "/" + MainFile;
    internal const string LoaderRole = "Launcher.dll";
    internal const string HelperRole = "Launcher_2.exe";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> CodeExtensions = new(Names)
        { ".dll", ".exe", ".asi", ".lua", ".ps1", ".cmd", ".bat", ".js", ".py", ".pyd", ".node" };
    private readonly string _base, _plugins, _records;
    private readonly byte[]? _publicKey;
    private readonly object _gate = new();
    private static readonly Lazy<PluginTrustService> Instance = new(() => new PluginTrustService(
        AppContext.BaseDirectory, Path.Combine(LocalProfile.Root, "Settings"), ReadPublicKey()));
    public static PluginTrustService Current => Instance.Value;

    internal PluginTrustService(string appDirectory, string settingsDirectory, byte[]? publicKey)
    {
        _base = Path.GetFullPath(appDirectory);
        _plugins = Path.Combine(_base, "Plugins");
        _records = Path.Combine(settingsDirectory, "PluginTrust");
        _publicKey = publicKey?.ToArray();
    }

    private static byte[]? ReadPublicKey()
    {
        try
        {
            using var stream = typeof(PluginTrustService).Assembly.GetManifestResourceStream(
                "FocalorsLauncher.OfficialPluginPublicKey");
            if (stream == null) return null;
            using var reader = new StreamReader(stream);
            return Convert.FromBase64String(reader.ReadToEnd().Trim());
        }
        catch (Exception) { return null; }
    }

    private static bool Parked(string path) =>
        path.EndsWith(".dll" + CompanionSuffix, StringComparison.OrdinalIgnoreCase);

    private static string EnabledName(string name)
    {
        if (Parked(name)) return name[..^CompanionSuffix.Length];
        if (!name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)) return name;
        var stem = name[..^".disabled".Length];
        return stem.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? stem : stem + ".dll";
    }

    private static void CheckEntry(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Linked plugin path");
    }

    private string FolderFor(string filePath)
    {
        var relative = Path.GetRelativePath(_plugins, Path.GetFullPath(filePath));
        var pieces = relative.Split(Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(relative) || pieces.Length < 2 ||
            pieces.Any(part => part is "" or "." or ".." || part.Contains(':') ||
                               part.EndsWith(' ') || part.EndsWith('.')))
            throw new IOException("Invalid plugin path");
        return pieces[0];
    }

    private static IEnumerable<string> CodeFiles(string directory)
    {
        var pending = new Stack<string>();
        pending.Push(directory);
        while (pending.TryPop(out var current))
        {
            CheckEntry(current);
            foreach (var entry in new DirectoryInfo(current).EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    entry.Name.EndsWith(' ') || entry.Name.EndsWith('.'))
                    throw new IOException("Unsafe plugin entry");
                if (entry is DirectoryInfo) pending.Push(entry.FullName);
                else if (CodeExtensions.Contains(entry.Extension) || Names.Equals(entry.Extension, ".disabled") || Parked(entry.Name))
                    yield return entry.FullName;
            }
        }
    }

    private bool VerifyOfficial(string path, string role, PluginTrustLease lease)
    {
        if (_publicKey == null) return false;
        try
        {
            var signature = Path.Combine(_base, role) + ".sig";
            CheckEntry(path);
            CheckEntry(signature);
            var file = lease.Open(path);
            using var sig = File.OpenRead(signature);
            if (file.Length == 0 || sig.Length != 384) return false;
            var bytes = new byte[384];
            sig.ReadExactly(bytes);
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(_publicKey, out var read);
            if (read != _publicKey.Length || rsa.KeySize != 3072) return false;
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes("FocalorsLauncher.Plugin.v1\n" + role + "\n"));
            var buffer = new byte[81920];
            int count;
            while ((count = file.Read(buffer)) > 0) sha.AppendData(buffer, 0, count);
            return rsa.VerifyHash(sha.GetHashAndReset(), bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        }
        catch (Exception) { return false; }
    }

    internal bool VerifyLoader(PluginTrustLease lease) =>
        VerifyOfficial(Path.Combine(_base, LoaderRole), LoaderRole, lease);

    public PluginTrustInfo Inspect(string filePath)
    {
        using var lease = new PluginTrustLease();
        try
        {
            CheckEntry(_plugins);
            var folder = FolderFor(filePath);
            var files = CodeFiles(Path.Combine(_plugins, folder)).ToArray();
            return InspectFolder(Path.GetFullPath(filePath), folder, files, lease);
        }
        catch (Exception) { return Invalid(filePath); }
    }

    private static PluginTrustInfo Invalid(string path) => new(path, "", PluginTrustState.Invalid);
    private static PluginTrustInfo Rejected(string path) => new(path, "", PluginTrustState.InvalidOfficial);

    private PluginTrustInfo InspectFolder(string path, string folder, string[] files, PluginTrustLease lease)
    {
        if (!files.Contains(path, Names)) return Invalid(path);
        if (IsOfficialFolder(folder))
        {
            var role = Names.Equals(folder, LiteDirectory) ? LiteRole : MainRole;
            if (files.Length != 1 || Parked(path) || !Names.Equals(EnabledName(path), Path.GetFullPath(Path.Combine(_base, role))) ||
                !VerifyOfficial(path, role, lease) || !VerifyLoader(lease) ||
                !VerifyOfficial(Path.Combine(_base, HelperRole), HelperRole, lease))
                return Rejected(path);
            return new(path, "", PluginTrustState.Official);
        }

        // Folder and role are derived from the filesystem, never from a plugin-provided INI.
        var entries = new SortedDictionary<string, string>(Names);
        foreach (var file in files)
        {
            var name = Path.GetFileName(EnabledName(file));
            if (Names.Equals(name, MainFile) || Names.Equals(name, LiteFile) || Names.Equals(name, LoaderRole) || Names.Equals(name, HelperRole))
                return Rejected(path);
            var relative = Path.GetRelativePath(_plugins, EnabledName(file)).Replace('\\', '/');
            if (!entries.TryAdd(relative.ToUpperInvariant(), file)) return Invalid(path);
        }
        using var aggregate = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (relative, file) in entries)
        {
            var stream = lease.Open(file);
            if (stream.Length == 0) return Invalid(path);
            aggregate.AppendData(Encoding.UTF8.GetBytes(relative + "\0"));
            aggregate.AppendData(SHA256.HashData(stream));
        }
        var fingerprint = Convert.ToHexString(aggregate.GetHashAndReset());
        var known = ReadTrust(folder);
        var state = known == null ? PluginTrustState.Untrusted :
            known == fingerprint ? PluginTrustState.Trusted : PluginTrustState.Changed;
        return new(path, fingerprint, state);
    }

    // Collect every active DLL, including helpers the primary selection does not enumerate.
    // An approved component must never implicitly authorize a different plugin.
    internal PluginTrustLease CheckActive(string? target = null, bool useExe = false)
    {
        var lease = new PluginTrustLease();
        try
        {
            CheckEntry(_plugins);
            var found = target == null;
            var requested = target == null ? null : Path.GetFullPath(target);
            foreach (var entry in new DirectoryInfo(_plugins).EnumerateFileSystemInfos())
            {
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked plugin");
                if (entry is not DirectoryInfo)
                {
                    if (CodeExtensions.Contains(entry.Extension)) lease.Reviews.Add(Invalid(entry.FullName));
                    continue;
                }
                var files = CodeFiles(entry.FullName).ToArray();
                var active = files.Where(p => p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToArray();
                if (active.Length == 0) continue;
                if (active.Contains(requested, Names)) found = true;
                var primary = active.FirstOrDefault(p => Names.Equals(Path.GetDirectoryName(p), entry.FullName))
                              ?? active[0];
                if (!Names.Equals(FolderFor(primary), entry.Name)) throw new IOException("Ambiguous plugin");
                lease.Reviews.Add(InspectFolder(primary, entry.Name, files, lease));
            }
            if (!found) lease.Reviews.Add(Invalid(target!));
            if (!lease.Reviews.Any(r => r.State == PluginTrustState.Official) &&
                (!VerifyLoader(lease) || (useExe && !VerifyOfficial(Path.Combine(_base, HelperRole), HelperRole, lease))))
                lease.Reviews.Add(Rejected(LoaderRole));
        }
        catch (Exception) { lease.Reviews.Add(Invalid(target ?? "")); }
        return lease;
    }

    // A single plugin can ship several DLLs. Mark only the companions that were active
    // at the time of disabling. Never reactivate unrelated, manually disabled files.
    internal string SetEnabled(string filePath, bool enable)
    {
        lock (_gate)
        {
            CheckEntry(_plugins);
            var path = Path.GetFullPath(filePath);
            var folder = FolderFor(path);
            var root = Path.Combine(_plugins, folder);
            var files = CodeFiles(root).ToArray();
            var active = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            if (!files.Contains(path, Names) || !Names.Equals(root, Path.GetDirectoryName(path)) ||
                (!active && !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Invalid plugin selection");

            if (enable && !Inspect(path).Allowed)
                throw new IOException("Plugin approval required");

            var target = enable ? EnabledName(path) : active ? path + ".disabled" : path;
            var moves = new List<(string Source, string Target)>();
            if (!IsOfficialFolder(folder))
            {
                foreach (var other in files.Where(file => !Names.Equals(file, path)))
                {
                    if (enable && Parked(other)) moves.Add((other, EnabledName(other)));
                    if (!enable && other.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        moves.Add((other, other + CompanionSuffix));
                }
            }
            if (!Names.Equals(path, target)) moves.Add((path, target));
            if (moves.Any(move => Path.Exists(move.Target))) throw new IOException("Plugin destination exists");

            int applied = 0;
            try
            {
                foreach (var move in moves)
                {
                    File.Move(move.Source, move.Target);
                    applied++;
                }
            }
            catch
            {
                while (applied > 0)
                {
                    var move = moves[--applied];
                    try { File.Move(move.Target, move.Source); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw;
            }
            return target;
        }
    }

    // Stored separately from the plugin folder. A copied config, old policy or manifest cannot grant consent.
    private string RecordPath(string folder) => Path.Combine(_records,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant()))) + ".dpapi");

    private byte[] Scope(string folder) => Encoding.UTF8.GetBytes("FocalorsLauncher.UserTrust.v1\0" +
        Path.TrimEndingDirectorySeparator(_plugins).ToUpperInvariant() + "\0" + folder.ToUpperInvariant());

    private string? ReadTrust(string folder)
    {
        try
        {
            var path = RecordPath(folder);
            if (!File.Exists(path)) return null;
            CheckEntry(_records);
            CheckEntry(path);
            using var file = File.OpenRead(path);
            if (file.Length is <= 0 or > 8192) return "";
            var encrypted = new byte[file.Length];
            file.ReadExactly(encrypted);
            return Convert.ToHexString(ProtectedData.Unprotect(encrypted, Scope(folder), DataProtectionScope.CurrentUser));
        }
        catch (Exception) { return ""; }
    }

    public bool Approve(PluginTrustInfo reviewed)
    {
        if (reviewed.State is not (PluginTrustState.Untrusted or PluginTrustState.Changed)) return false;
        lock (_gate)
        {
            try
            {
                using var lease = new PluginTrustLease();
                CheckEntry(_plugins);
                var folder = FolderFor(reviewed.FilePath);
                var files = CodeFiles(Path.Combine(_plugins, folder)).ToArray();
                var fresh = InspectFolder(Path.GetFullPath(reviewed.FilePath), folder, files, lease);
                if (fresh != reviewed) return false;
                Directory.CreateDirectory(_records);
                CheckEntry(_records);
                var path = RecordPath(folder);
                var encrypted = ProtectedData.Protect(Convert.FromHexString(fresh.Fingerprint), Scope(folder),
                    DataProtectionScope.CurrentUser);
                var tmp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        stream.Write(encrypted);
                    File.Move(tmp, path, true);
                }
                finally { File.Delete(tmp); }
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    public bool Revoke(PluginTrustInfo reviewed)
    {
        lock (_gate)
        {
            try
            {
                var folder = FolderFor(reviewed.FilePath);
                if (IsOfficialFolder(folder)) return false;
                if (!Directory.Exists(_records)) return true;
                CheckEntry(_records);
                File.Delete(RecordPath(folder));
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
