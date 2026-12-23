namespace FufuLauncher;

// Keep the public build separate from the upstream and personal V4 profiles.
internal static class LocalProfile
{
    internal static bool Preview => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("FUFU_TEST_RECT"));
    internal static string Name => Preview ? "FufuLauncher.Community.Preview" : "FufuLauncher.Community";
    internal static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
}
