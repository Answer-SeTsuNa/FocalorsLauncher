using FufuLauncher.Models.MiHoYo.Identity;

namespace FufuLauncher.Services.MiHoYo;

// Tests supply PassportClient's device callback without loading Windows device services.
public sealed class AccountIdentityService
{
    internal Func<string, AccountContext>? LoadIdentity { get; init; }

    public Task<AccountContext> BuildAsync(string accountId, CancellationToken token = default) =>
        Task.FromResult(LoadIdentity?.Invoke(accountId)
            ?? throw new InvalidOperationException("Inject the account context in tests."));

    internal Task<DeviceIdentity> GetDeviceAsync(CancellationToken token = default) =>
        throw new InvalidOperationException("Inject the device callback in tests.");
}
