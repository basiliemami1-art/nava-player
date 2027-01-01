using NavaPlayer.Services;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Which proxy an address goes through.</summary>
public sealed class ProxyTests : IDisposable
{
    private readonly (string Mode, string Url, bool Domestic) _before = (SettingsService.Current.ProxyMode, SettingsService.Current.ProxyUrl, SettingsService.Current.BypassDomesticProxy);

    private static void Use(string mode, string url = "", bool domestic = true, Net.SystemSettings? system = null)
    {
        (SettingsService.Current.ProxyMode, SettingsService.Current.ProxyUrl, SettingsService.Current.BypassDomesticProxy) = (mode, url, domestic);
        Net.TestSystem = system ?? new(null, null, null);
    }

    public void Dispose()
    {
        (SettingsService.Current.ProxyMode, SettingsService.Current.ProxyUrl, SettingsService.Current.BypassDomesticProxy) = _before;
        Net.TestSystem = null;
    }

    [Theory]
    [InlineData("http://192.168.1.5/x", true)]
    [InlineData("http://172.31.0.1/", true)]
    [InlineData("http://172.32.0.1/", false)]
    [InlineData("http://[fd00::1]/", true)]
    [InlineData("http://[2001:db8::1]/", false)]
    [InlineData("http://nas/x", true)]
    [InlineData("http://nas.local/x", true)]
    [InlineData("https://www.aparat.com/v/x", true)]
    [InlineData("https://notaparat.com/", false)]
    [InlineData("https://x.ir/", true)]
    [InlineData("https://x.ir.example.com/", false)]
    [InlineData("https://youtube.com/", false)]
    [InlineData("edl://!new_stream;https://cdn.x.ir/a.mp4", true)]
    public void HomeNetworkAndDomesticSitesAreOpenedDirectly(string url, bool direct)
    {
        Use("custom", "127.0.0.1:10809");
        Assert.Equal(direct ? null : "http://127.0.0.1:10809", Net.ProxyFor(url));
        Assert.Equal(direct, url.StartsWith("http", StringComparison.Ordinal) ? Net.DynamicProxy.GetProxy(new Uri(url)) == null : direct);
    }

    [Fact]
    public void TheDomesticRuleCanBeTurnedOff()
    {
        Use("custom", "socks5://127.0.0.1:10808", domestic: false);
        Assert.Equal("socks5://127.0.0.1:10808", Net.ProxyFor("https://www.aparat.com/v/x"));
        Assert.Null(Net.ProxyFor("http://192.168.1.5/x"));
        Assert.Null(Net.MpvHttpProxyFor("https://www.aparat.com/v/x")); // the engine knows HTTP proxies only
    }

    [Fact]
    public void WithoutAProxyEverythingIsDirect()
    {
        Use("none", "127.0.0.1:10809", system: new("10.0.0.1:80", null, null));
        Assert.Null(Net.ProxyFor("https://youtube.com/"));
        Assert.Null(Net.DynamicProxy.GetProxy(new Uri("https://youtube.com/")));
    }

    [Theory]
    [InlineData("https://youtube.com/", "http://10.0.0.1:81")]
    [InlineData("http://example.com/", "http://10.0.0.1:80")]
    [InlineData("https://video.partner.example/", null)]
    [InlineData("https://example.org:8443/", null)]
    [InlineData("https://example.org/", "http://10.0.0.1:81")]
    [InlineData("http://plain.example/", null)]
    [InlineData("https://plain.example/", "http://10.0.0.1:81")]
    public void TheExceptionsSetInWindowsCount(string url, string? proxy)
    {
        Use("system", system: new("http=10.0.0.1:80;https=10.0.0.1:81", "*.partner.example;example.org:8443;http://plain.example;<local>", null));
        Assert.Equal(proxy, Net.ProxyFor(url));
        Assert.Equal(proxy, Net.DynamicProxy.GetProxy(new Uri(url))?.OriginalString);
    }

    [Theory]
    [InlineData("10.0.0.1:80", "http://10.0.0.1:80")]
    [InlineData("socks=10.0.0.1:1080", "socks5://10.0.0.1:1080")]
    [InlineData("ftp=10.0.0.1:21", null)]
    public void EveryFormOfTheWindowsSettingIsRead(string server, string? proxy)
    {
        Use("system", system: new(server, null, null));
        Assert.Equal(proxy, Net.ProxyFor("https://youtube.com/"));
    }
}
