using System.Text.Json;

namespace FufuLauncher.Views;

// Headless tests use the injected captcha callback, never a WinUI window.
internal static class MiyousheVerificationWindow
{
    public static Task<JsonElement?> ShowOnMainThreadAsync(JsonElement parameters, string? sessionId) =>
        throw new InvalidOperationException("Inject the verification callback in tests.");
}
