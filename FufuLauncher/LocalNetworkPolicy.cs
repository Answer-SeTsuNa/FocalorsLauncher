using System.Net;

namespace FufuLauncher;

internal sealed class LocalNetworkPolicy(IWebProxy original) : IWebProxy
{
    // HttpClient can ignore proxy-resolution exceptions. Never delegate a forbidden
    // host to the OS and never allow it to resolve as a direct connection.
    private static readonly Uri NoRoute = new("http://127.0.0.1:0");
    public ICredentials? Credentials { get => original.Credentials; set => original.Credentials = value; }
    internal static bool IsVendor(Uri uri)
    {
        if (uri.Scheme == "offline") return true;
        var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        return host is "fufu.skin" or "fu1.fun" or "fufu.invalid"
            || host.EndsWith(".fufu.skin",StringComparison.Ordinal)
            || host.EndsWith(".fu1.fun",StringComparison.Ordinal)
            || host.EndsWith(".fufu.invalid",StringComparison.Ordinal);
    }
    private static bool Denied(Uri uri) => LocalProfile.Preview || IsVendor(uri);
    public Uri? GetProxy(Uri destination) => Denied(destination) ? NoRoute : original.GetProxy(destination);
    public bool IsBypassed(Uri host) => !Denied(host) && original.IsBypassed(host);
}

internal static class LocalFiles
{
    public static bool HasOnlineStore => false;
    public static string Resolve(string name) => Path.Combine(AppContext.BaseDirectory, "LocalFiles", name);
    public static Task<string> ReadAsync(string name) => File.ReadAllTextAsync(Resolve(name));
}
