using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class VersionComparerTests
{
    [Theory]
    [InlineData("v4.13.0", "4.13.0", VersionRelation.Equal)]
    [InlineData("2.0", "1.9.9", VersionRelation.RemoteNewer)]
    [InlineData("1.0", "1.0.0", VersionRelation.Equal)]
    [InlineData("1.0-beta", "1.0", VersionRelation.RemoteOlder)]
    [InlineData("1.0", "1.0-beta", VersionRelation.RemoteNewer)]
    [InlineData("1.0.1", "1.0", VersionRelation.RemoteNewer)]
    [InlineData("1.0", "1.0.1", VersionRelation.RemoteOlder)]
    [InlineData("1.0.0-beta2", "1.0.0-beta10", VersionRelation.RemoteOlder)]
    [InlineData("2.0rc1", "1.9.9", VersionRelation.RemoteNewer)]
    [InlineData("abc", "1.0", VersionRelation.Unknown)]
    [InlineData("1.0", "", VersionRelation.Unknown)]
    [InlineData("1.2.beta", "1.2.3", VersionRelation.Unknown)]
    public void Compare_IsConservative(string remote, string installed, VersionRelation expected)
        => Assert.Equal(expected, VersionComparer.CompareRemoteToInstalled(remote, installed));
}

public sealed class CookieJarTests
{
    private const string Cdp = """
        {"cookies":[
          {"name":"cf_clearance","value":"clear-value","domain":".lotrointerface.com","path":"/","expires":1999999999,"httpOnly":true,"secure":true,"session":false,"partitionKey":{"topLevelSite":"https://lotrointerface.com","hasCrossSiteAncestor":false}},
          {"name":"theme","value":"dark","domain":"www.lotrointerface.com","path":"/","expires":-1,"secure":false,"httpOnly":false,"session":true},
          {"name":"old","value":"gone","domain":".lotrointerface.com","path":"/","expires":1000,"secure":true,"httpOnly":false,"session":false},
          {"name":"other","value":"nope","domain":"example.test","path":"/","expires":-1,"secure":true,"httpOnly":false,"session":true}
        ]}
        """;

    [Fact]
    public void CdpCookies_IncludePartitionedClearance_AndSkipExpired()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var jar = CookieJar.FromCdpJson(Cdp);
        var header = jar.GetCookieHeader(new Uri("https://www.lotrointerface.com/downloads/download42"), now);

        Assert.Contains("cf_clearance=clear-value", header);
        Assert.Contains("theme=dark", header);
        Assert.DoesNotContain("old=", header);
        Assert.DoesNotContain("other=", header);
        Assert.Single(jar.Cookies, c => c.Partitioned && c.Name == "cf_clearance");
        var stats = jar.GetStats(now);
        Assert.Equal(1, stats.Expired);
        Assert.Equal(3, stats.Active);
    }

    [Fact]
    public void SecureCookie_IsNotSentOverPlainHttp_AndOtherHostIsIsolated()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var jar = CookieJar.FromCdpJson(Cdp);
        var http = jar.GetCookieHeader(new Uri("http://www.lotrointerface.com/downloads/download42"), now);
        Assert.DoesNotContain("cf_clearance=", http);
        Assert.Contains("theme=dark", http);
        Assert.Equal("", jar.GetCookieHeader(new Uri("https://lotrointerface.com.evil.test/"), now));
    }

    [Fact]
    public void ManagedCookies_FillGapsWithoutDuplicatingCdpCookies()
    {
        var jar = CookieJar.FromCdpJson(Cdp);
        var merged = jar.WithManagedCookies(new[]
        {
            new BrowserCookie("cf_clearance", "stale", ".lotrointerface.com", "/", true, true, false, null, false),
            new BrowserCookie("extra", "from-manager", "api.lotrointerface.com", "/", true, true, true, null, false),
        });

        Assert.Equal("clear-value", merged.Cookies.Single(c => c.Name == "cf_clearance").Value);
        Assert.Contains(merged.Cookies, c => c.Name == "extra");
    }

    [Fact]
    public void InvalidValues_CannotInjectHeaderLines()
    {
        const string hostile = """{"cookies":[{"name":"ok","value":"x\r\nX-Evil: 1","domain":".lotrointerface.com","path":"/","session":true,"secure":true}]}""";
        var jar = CookieJar.FromCdpJson(hostile);
        Assert.Equal("", jar.GetCookieHeader(new Uri("https://www.lotrointerface.com/"), DateTimeOffset.UtcNow));
    }
}
