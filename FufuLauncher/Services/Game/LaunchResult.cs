using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public class LaunchResult
{
    // Only the launcher's explicit exit-after-launch behavior needs to wait.
    internal Task BetterGIStartup { get; set; } = Task.CompletedTask;

    public bool Success
    {
        get;
        set;
    }

    public bool Cancelled
    {
        get;
        set;
    }

    public string ErrorMessage
    {
        get;
        set;
    } = string.Empty;

    public string DetailLog
    {
        get;
        set;
    } = string.Empty;

    public IReadOnlyList<PluginDllConflict> PluginDllConflicts
    {
        get;
        set;
    } = Array.Empty<PluginDllConflict>();
}
