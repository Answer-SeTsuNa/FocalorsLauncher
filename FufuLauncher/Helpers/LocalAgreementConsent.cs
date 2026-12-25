using System.Security.Cryptography;
using System.Text;
using FufuLauncher.Contracts.Services;

namespace FufuLauncher.Helpers;

public static class LocalAgreementConsent
{
    public const string SettingKey = "LocalV4AgreementAcceptedRevision";

    private const string ChineseTitle = "芙卡洛斯启动器（离线本地版）";
    private const string EnglishTitle = "Focalors Launcher · Offline Local Edition";

    private static readonly (string Chinese, string English)[] PreviousTitles =
    {
        ("芙卡洛斯启动器 V1.1.3（芙芙启动器1.7.3.0 · 离线本地版）", "Focalors Launcher · Offline Local Edition V1.1.3"),
        ("芙卡洛斯启动器 V1.1（芙芙启动器1.7.3.0 · 离线本地版）", "Focalors Launcher · Offline Local Edition V1.1"),
        ("芙卡洛斯启动器 V4", "Focalors Launcher V4"),
        ("芙芙启动器 · 本地独立版 V4", "FufuLauncher · Local Edition V4")
    };

    private static (string Chinese, string English) ReadTexts(string? baseDirectory)
    {
        var directory = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, "LocalFiles");
        var texts = new[] { "CN-UserAgreement.txt", "EN-UserAgreement.txt" }
            .Select(name => File.ReadAllText(Path.Combine(directory, name), Encoding.UTF8)
                .TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Trim())
            .ToArray();
        if (texts.Any(text => text.Length < 80))
            throw new IOException("本地协议文件缺失或内容不完整。");
        return (texts[0], texts[1]);
    }

    private static string Revision(string chinese, string english) =>
        "local-v4:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chinese + "\0" + english)));

    public static string GetRevision(string? baseDirectory = null)
    {
        var (chinese, english) = ReadTexts(baseDirectory);
        return Revision(chinese, english);
    }

    public static async Task<bool> IsAcceptedAsync(ILocalSettingsService settings, string? baseDirectory = null)
    {
        try
        {
            var saved = await settings.ReadSettingAsync(SettingKey);
            if (saved is not string revision) return false;
            var (chinese, english) = ReadTexts(baseDirectory);
            if (revision == Revision(chinese, english)) return true;

            // Recreate the old full-text fingerprint with just the first lines restored.
            // Both revision lines and every subsequent clause must still match.
            if (!chinese.StartsWith(ChineseTitle + "\n", StringComparison.Ordinal) ||
                !english.StartsWith(EnglishTitle + "\n", StringComparison.Ordinal)) return false;
            var cnBody = chinese[ChineseTitle.Length..];
            var enBody = english[EnglishTitle.Length..];
            return PreviousTitles.Any(title =>
                revision == Revision(title.Chinese + cnBody, title.English + enBody));
        }
        catch
        {
            return false;
        }
    }

    public static Task<bool> SaveAcceptedAsync(ILocalSettingsService settings, string? baseDirectory = null) =>
        settings.TrySaveSettingAsync(SettingKey, GetRevision(baseDirectory));
}
