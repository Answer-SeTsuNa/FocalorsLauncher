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
