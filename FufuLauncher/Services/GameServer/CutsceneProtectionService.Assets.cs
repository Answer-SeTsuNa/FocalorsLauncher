/*
Copyright (c) FufuLauncher Dev Team. All rights reserved.
Licensed under the MIT License.
*/

using System.Security.AccessControl;
using System.Security.Principal;
using FufuLauncher.Constants;

namespace FufuLauncher.Services.GameServer;

internal static partial class CutsceneProtectionService
{
    private const string VideoFolder = "VideoAssets/StandaloneWindows64/";
    private const string AudioFolder = "AudioAssets/";
    private static readonly SecurityIdentifier EveryoneSid = new(WellKnownSidType.WorldSid, null);
    private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

    internal static IReadOnlyList<(string Directory, string LabelKey, string MatchingField)> VoiceLanguages { get; } =
    [
        ("Chinese", "Cutscene_VoiceChinese", "zh-cn"),
        ("English(US)", "Cutscene_VoiceEnglish", "en-us"),
        ("Japanese", "Cutscene_VoiceJapanese", "ja-jp"),
        ("Korean", "Cutscene_VoiceKorean", "ko-kr")
    ];

    private static readonly Dictionary<string, string> VoiceLanguageKeyMap =
        VoiceLanguages.ToDictionary(item => item.Directory, item => item.LabelKey, StringComparer.OrdinalIgnoreCase);

    internal static bool IsVideoFileName(string name) =>
        name.EndsWith(".usm", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(InvalidNameChars) < 0;

    internal static bool TryParseVoicePath(string relativePath, out string folder, out string labelKey)
    {
        folder = labelKey = string.Empty;
        int slash = relativePath.IndexOf('/');
        if (slash <= 0 || !relativePath.EndsWith(".pck", StringComparison.OrdinalIgnoreCase)
            || relativePath.IndexOfAny(InvalidNameChars, slash + 1) >= 0
            || !VoiceLanguageKeyMap.TryGetValue(relativePath[..slash], out string? key))
            return false;

        folder = relativePath[..slash];
        labelKey = key;
        return true;
    }

    // Use the same narrow set of paths as the resource cleaner. A missing file alone is never a marker.
    internal static bool ShouldPreserveCleanedAsset(string gameDir, bool isOversea, string assetName)
    {
        if (!assetName.EndsWith(".usm", StringComparison.OrdinalIgnoreCase)
            && !assetName.EndsWith(".pck", StringComparison.OrdinalIgnoreCase))
            return false;

        string path = assetName.Replace('\\', '/');
        string data = isOversea ? GameConstants.OS_DATA_DIR : GameConstants.CN_DATA_DIR;
        string prefix = data + "/StreamingAssets/";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        string relative = path[prefix.Length..];
        bool video = relative.StartsWith(VideoFolder, StringComparison.OrdinalIgnoreCase)
            && IsVideoFileName(relative[VideoFolder.Length..]);
        bool voice = relative.StartsWith(AudioFolder, StringComparison.OrdinalIgnoreCase)
            && TryParseVoicePath(relative[AudioFolder.Length..], out _, out _);
        if (!video && !voice)
            return false;

        string streamingPath = Path.Combine(gameDir, path);
        try
        {
            return IsStubbedAndLocked(streamingPath, File.GetAttributes(streamingPath));
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // A leftover Persistent marker must never mask damage to an existing StreamingAssets file.
            return IsStubbedAndLocked(Path.Combine(gameDir, data, "Persistent", relative));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    public static bool IsStubbedAndLocked(string path)
    {
        try
        {
            return File.Exists(path) && IsStubbedAndLocked(path, File.GetAttributes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static bool IsStubbedAndLocked(string path, FileAttributes attrs)
    {
        if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            return false;

        var info = new FileInfo(path);
        return info.Length == 0 && (attrs.HasFlag(FileAttributes.ReadOnly) || HasEveryoneDenyWriteRule(info));
    }

    private static bool HasEveryoneDenyWriteRule(FileInfo info)
    {
        FileSecurity security = info.GetAccessControl();
        AuthorizationRuleCollection rules = security.GetAccessRules(includeExplicit: true, includeInherited: false,
            typeof(SecurityIdentifier));
        foreach (FileSystemAccessRule rule in rules.OfType<FileSystemAccessRule>())
        {
            if (rule.AccessControlType == AccessControlType.Deny
                && rule.IdentityReference.Equals(EveryoneSid)
                && (rule.FileSystemRights & (FileSystemRights.WriteData | FileSystemRights.Write)) != 0)
            {
                return true;
            }
        }
        return false;
    }
}
