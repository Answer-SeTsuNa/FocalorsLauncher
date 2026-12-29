using Windows.ApplicationModel.DataTransfer;

namespace FufuLauncher.Helpers;

internal static class DiagnosticClipboard
{
    internal static bool TryCopy(string report)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(report);
            if (!Clipboard.SetContentWithOptions(package, new ClipboardContentOptions
                { IsAllowedInHistory = false, IsRoamable = false })) return false;
            Clipboard.Flush();
            return true;
        }
        catch (Exception) { return false; }
    }
}
