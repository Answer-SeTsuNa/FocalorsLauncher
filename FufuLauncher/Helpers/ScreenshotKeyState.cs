namespace FufuLauncher.Helpers;

internal sealed class ScreenshotKeyState
{
    private bool _armed;

    // A press that began in another app (or as a system shortcut) stays ignored
    // until the user releases the key while the game is in the foreground.
    public bool Update(bool focused, bool pressed, bool modifiersMatch, bool systemShortcut)
    {
        bool fire = _armed && focused && pressed && modifiersMatch && !systemShortcut;
        _armed = focused && !pressed;
        return fire;
    }

    public static bool IsSystemShortcut(int key, bool control, bool alt) =>
        key is 0x5B or 0x5C || // Win
        (alt && key is 0x09 or 0x1B or 0x73) || // Alt+Tab, Alt+Esc, Alt+F4
        (control && key == 0x1B); // Ctrl+Esc
}
