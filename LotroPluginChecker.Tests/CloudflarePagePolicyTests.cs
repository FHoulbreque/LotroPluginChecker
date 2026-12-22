using LotroPluginChecker.Services;

namespace LotroPluginChecker.Tests;

public sealed class CloudflarePagePolicyTests
{
    private static readonly Uri PluginUri = new("https://www.lotrointerface.com/downloads/info1320");

    private static PageProbe OrdinaryPluginPage(
        string readyState = "interactive",
        string title = "Festival Buddy II - LOTRO Interface") =>
        new(PluginUri.AbsoluteUri, title, readyState, HasChallengeElement: false);

    [Fact]
    public void OrdinaryPluginPage_BecomesReadyAtInteractive_WithoutRequestingInteraction()
    {
        var probe = OrdinaryPluginPage();

        Assert.True(CloudflarePagePolicy.IsExpectedPluginPageReady(probe, PluginUri));
        Assert.False(CloudflarePagePolicy.IsChallenge(probe));
        Assert.False(CloudflarePagePolicy.ShouldRequestInteraction(probe, TimeSpan.FromMinutes(1), false));
    }

    [Fact]
    public void OrdinarySlowPage_StillLoading_NeverRequestsInteraction()
    {
        var probe = OrdinaryPluginPage(readyState: "loading");

        Assert.False(CloudflarePagePolicy.IsExpectedPluginPageReady(probe, PluginUri));
        Assert.False(CloudflarePagePolicy.ShouldRequestInteraction(probe, TimeSpan.FromMinutes(1), false));
    }

    [Theory]
    [InlineData("Just a moment...")]
    [InlineData("Un instant…")]
    [InlineData("Attention Required! | Cloudflare")]
    [InlineData("Checking your browser before accessing lotrointerface.com")]
    public void CloudflareTitle_RequestsInteractionAfterGracePeriod(string title)
    {
        var probe = OrdinaryPluginPage(readyState: "complete", title: title);

        Assert.True(CloudflarePagePolicy.IsChallenge(probe));
        Assert.False(CloudflarePagePolicy.IsExpectedPluginPageReady(probe, PluginUri));
        Assert.False(CloudflarePagePolicy.ShouldRequestInteraction(probe, TimeSpan.FromSeconds(3), false));
        Assert.True(CloudflarePagePolicy.ShouldRequestInteraction(probe, TimeSpan.FromSeconds(8), false));
        Assert.False(CloudflarePagePolicy.ShouldRequestInteraction(probe, TimeSpan.FromSeconds(30), true));
    }

    [Fact]
    public void ChallengeElement_IsDetected_EvenWithOrdinaryTitle()
    {
        var probe = OrdinaryPluginPage() with { HasChallengeElement = true };

        Assert.True(CloudflarePagePolicy.IsChallenge(probe));
        Assert.False(CloudflarePagePolicy.IsExpectedPluginPageReady(probe, PluginUri));
    }

    [Fact]
    public void PreviousOrDifferentPage_IsNotMistakenForExpectedPluginPage()
    {
        var feedPage = new PageProbe(
            "https://api.lotrointerface.com/fav/plugincompendium.xml", "Plugin feed", "complete", false);
        var previousPlugin = OrdinaryPluginPage() with
        {
            Href = "https://www.lotrointerface.com/downloads/info1321",
        };

        Assert.False(CloudflarePagePolicy.IsExpectedPluginPageReady(feedPage, PluginUri));
        Assert.False(CloudflarePagePolicy.IsExpectedPluginPageReady(previousPlugin, PluginUri));
    }

    [Fact]
    public void ExpectedPluginPage_IgnoresWwwAliasAndTrailingSlash()
    {
        var expected = new Uri("https://lotrointerface.com/downloads/info1320/");
        var probe = OrdinaryPluginPage() with
        {
            Href = "https://www.lotrointerface.com/downloads/info1320",
        };

        Assert.True(CloudflarePagePolicy.IsExpectedPluginPageReady(probe, expected));
    }
}
