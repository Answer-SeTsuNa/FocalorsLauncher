using FufuLauncher.Contracts.Services;
using FufuLauncher.Helpers;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalAgreementConsentTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "FufuConsent-" + Guid.NewGuid().ToString("N"));
    private readonly Settings _settings = new();

    public LocalAgreementConsentTests()
    {
        Directory.CreateDirectory(Path.Combine(_directory, "LocalFiles"));
        File.WriteAllText(Path.Combine(_directory, "LocalFiles/CN-UserAgreement.txt"), new string('中', 100));
        File.WriteAllText(Path.Combine(_directory, "LocalFiles/EN-UserAgreement.txt"), new string('A', 100));
    }

    private void WriteAgreements(string cnTitle, string enTitle, string revision = "1.0")
    {
        File.WriteAllText(Path.Combine(_directory, "LocalFiles/CN-UserAgreement.txt"),
            $"{cnTitle}\n用户协议与免责声明　修订版 {revision}\n" + new string('中', 100));
        File.WriteAllText(Path.Combine(_directory, "LocalFiles/EN-UserAgreement.txt"),
            $"{enTitle}\nUser Agreement and Disclaimer · Revision {revision}\n" + new string('A', 100));
    }

    private void WriteCurrent(string revision = "1.0") =>
        WriteAgreements("芙卡洛斯启动器（离线本地版）", "Focalors Launcher · Offline Local Edition", revision);

    [Theory]
    [InlineData("芙芙启动器 · 本地独立版 V4", "FufuLauncher · Local Edition V4")]
    [InlineData("芙卡洛斯启动器 V4", "Focalors Launcher V4")]
    [InlineData("芙卡洛斯启动器 V1.1（芙芙启动器1.7.3.0 · 离线本地版）", "Focalors Launcher · Offline Local Edition V1.1")]
    [InlineData("芙卡洛斯启动器 V1.1.3（芙芙启动器1.7.3.0 · 离线本地版）", "Focalors Launcher · Offline Local Edition V1.1.3")]
    public async Task OnlyTitleChangeRetainsLocalConsent(string cn, string en)
    {
        WriteAgreements(cn, en);
        await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory);
        WriteCurrent();
        Assert.True(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
        WriteCurrent("1.1");
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Theory]
    [InlineData("CN-UserAgreement.txt")]
    [InlineData("EN-UserAgreement.txt")]
    public async Task PreviousAcceptanceDoesNotCoverNewTerms(string file)
    {
        WriteAgreements("芙卡洛斯启动器 V4", "Focalors Launcher V4");
        await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory);
        WriteCurrent();
        File.AppendAllText(Path.Combine(_directory, "LocalFiles", file), " revised");
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Fact]
    public async Task UnknownTitleIsNotIgnored()
    {
        WriteAgreements("其他软件", "Other launcher");
        await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory);
        WriteCurrent();
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Fact]
    public async Task OriginalAcceptanceCannotSkipLocalDisclaimer()
    {
        await _settings.SaveSettingAsync("UserAgreementAccepted", true);
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Fact]
    public async Task AcceptedRevisionIsRetained()
    {
        Assert.True(await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory));
        Assert.True(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Theory]
    [InlineData("CN-UserAgreement.txt")]
    [InlineData("EN-UserAgreement.txt")]
    public async Task ChangedDisclaimerRequiresNewAcceptance(string file)
    {
        await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory);
        File.AppendAllText(Path.Combine(_directory, "LocalFiles", file), " revised");
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Fact]
    public async Task MissingDisclaimerFailsClosed()
    {
        await LocalAgreementConsent.SaveAcceptedAsync(_settings, _directory);
        File.Delete(Path.Combine(_directory, "LocalFiles/CN-UserAgreement.txt"));
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    [Fact]
    public async Task BooleanOrMalformedLocalRecordIsNotAcceptance()
    {
        await _settings.SaveSettingAsync(LocalAgreementConsent.SettingKey, true);
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
        await _settings.SaveSettingAsync(LocalAgreementConsent.SettingKey, "old-local-revision");
        Assert.False(await LocalAgreementConsent.IsAcceptedAsync(_settings, _directory));
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private sealed class Settings : ILocalSettingsService
    {
        private readonly Dictionary<string, object?> _values = new();
        public void StartBackgroundLoad() { }
        public Task<object?> ReadSettingAsync(string key) => Task.FromResult(_values.GetValueOrDefault(key));
        public Task SaveSettingAsync<T>(string key, T value) { _values[key] = value; return Task.CompletedTask; }
        public Task<bool> TrySaveSettingAsync<T>(string key, T value) { _values[key] = value; return Task.FromResult(true); }
        public Task RemoveSettingAsync(string key) { _values.Remove(key); return Task.CompletedTask; }
        public Task<bool> InvalidateAndReloadAsync() => Task.FromResult(true);
    }
}
