using System.Text;
using LotroPluginChecker.Services;

namespace LotroPluginChecker.Tests;

public sealed class WebAssetTests
{
    [Fact]
    public void EmbeddedWebAssetsContainInterfaceFiles()
    {
        Assert.True(WebAssetStore.TryGet("index.html", out var html));
        Assert.Contains("LOTRO Plugin Checker", Encoding.UTF8.GetString(html.Content));
        Assert.Equal("text/html; charset=utf-8", html.ContentType);
        foreach (var name in new[] { "app.js", "styles.css", "i18n-fr.js", "i18n-en.js", "i18n-de.js", "i18n-es.js", "i18n-it.js", "assets/app.png" })
            Assert.True(WebAssetStore.TryGet(name, out _), name);
        Assert.False(WebAssetStore.TryGet("missing.txt", out _));
        Assert.False(WebAssetStore.TryGet("../appsettings.json", out _));
    }

    [Fact]
    public void StartupBackdropStaysDarkUntilTheInterfaceIsReady()
    {
        Assert.True(WebAssetStore.TryGet("styles.css", out var css));
        var stylesheet = Encoding.UTF8.GetString(css.Content);

        Assert.Contains(
            "html:not(.app-ready), html:not(.app-ready) body { background: #0b1511; }",
            stylesheet);
    }
}
