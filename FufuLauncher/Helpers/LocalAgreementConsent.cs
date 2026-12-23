using System.Security.Cryptography;
using System.Text;
using FufuLauncher.Contracts.Services;

namespace FufuLauncher.Helpers;

public static class LocalAgreementConsent
{
    public const string SettingKey = "LocalV4AgreementAcceptedRevision";

    public static string GetRevision(string? baseDirectory = null)
    {
        var directory = Path.Combine(baseDirectory ?? AppContext.BaseDirectory, "LocalFiles");
        var texts = new[] { "CN-UserAgreement.txt", "EN-UserAgreement.txt" }
            .Select(name => File.ReadAllText(Path.Combine(directory, name), Encoding.UTF8)
                .TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Trim())
            .ToArray();
        if (texts.Any(text => text.Length < 80))
            throw new IOException("本地协议文件缺失或内容不完整。");
        return "local-v4:" + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join("\0", texts))));
    }

    public static async Task<bool> IsAcceptedAsync(ILocalSettingsService settings, string? baseDirectory = null)
    {
        try
        {
            var saved = await settings.ReadSettingAsync(SettingKey);
            return saved is string revision &&
                string.Equals(revision, GetRevision(baseDirectory), StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static Task<bool> SaveAcceptedAsync(ILocalSettingsService settings, string? baseDirectory = null) =>
        settings.TrySaveSettingAsync(SettingKey, GetRevision(baseDirectory));
}
