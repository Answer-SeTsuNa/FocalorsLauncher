using System.Net;
using Xunit;

namespace FufuLauncher.Tests;

public sealed class LocalNetworkPolicyTests
{
    [Theory]
    [InlineData("https://fufu.skin/")]
    [InlineData("https://API.FUFU.SKIN./")]
    [InlineData("http://mirror.fu1.fun/")]
    [InlineData("https://fu1.fun/")]
    [InlineData("https://static.fufu.invalid/")]
    [InlineData("offline://desktop/")]
    public void RetiredHostsNeverReachSystemProxyOrUseDirectConnections(string address)
    {
        var policy = new LocalNetworkPolicy(new UnexpectedProxy());
        var uri = new Uri(address);
        Assert.True(LocalNetworkPolicy.IsVendor(uri));
        Assert.False(policy.IsBypassed(uri));
        Assert.Equal(new Uri("http://127.0.0.1:0"), policy.GetProxy(uri));
    }

    [Theory]
    [InlineData("https://github.com/")]
    [InlineData("https://bbs.mihoyo.com/")]
    [InlineData("https://api-takumi.mihoyo.com/")]
    [InlineData("https://fufu.skin.example.org/")]
    [InlineData("https://example.org/info?name=fu1.fun")]
    public void UnrelatedHostsAreNotClassifiedAsLauncherServices(string address) =>
        Assert.False(LocalNetworkPolicy.IsVendor(new Uri(address)));

    private sealed class UnexpectedProxy : IWebProxy
    {
        public ICredentials? Credentials { get; set; }
        public Uri? GetProxy(Uri destination) => throw new InvalidOperationException("Unexpected proxy lookup");
        public bool IsBypassed(Uri host) => throw new InvalidOperationException("Unexpected bypass lookup");
    }
}
