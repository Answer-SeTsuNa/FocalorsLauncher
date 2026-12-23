using Microsoft.Web.WebView2.Core;
using System.Runtime.CompilerServices;
namespace FufuLauncher;

internal static class LocalWebPolicy
{
    private static readonly ConditionalWeakTable<CoreWebView2,object> Attached = new();
    private static bool Block(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && LocalNetworkPolicy.IsVendor(uri);

    public static void Attach(CoreWebView2? core)
    {
        if (core is null || Attached.TryGetValue(core, out _)) return;
        core.NavigationStarting += (_, e) => { if (Block(e.Uri)) e.Cancel = true; };
        core.NewWindowRequested += (_, e) => { if (Block(e.Uri)) e.Handled = true; };
        foreach (var domain in new[] { "fu1.fun", "fufu.skin", "fufu.invalid" })
            core.AddWebResourceRequestedFilter("*" + domain + "*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (sender, args) =>
        {
            if (Block(args.Request.Uri))
                args.Response = sender.Environment.CreateWebResourceResponse(null, 403, "Local only", "");
        };
        Attached.Add(core, new object());
    }
}
