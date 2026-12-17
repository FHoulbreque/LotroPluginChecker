using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class StaticCatalogTests
{
    [Fact]
    public void EmbeddedStaticCatalogContainsTurbineTools()
    {
        Assert.Equal(2, StaticPluginCatalog.Embedded.Count);
        var item = StaticPluginCatalog.Embedded.Single(i => i.Id == 0);
        Assert.Equal(0, item.Id);
        Assert.Equal("Turbine Examples", item.Name);
        Assert.Equal("1.0", item.Version);
        Assert.Equal("Beta_LuaPlugins.zip", item.FileName);
        Assert.StartsWith("https://www.lotrointerface.com/downloads/download679", item.DownloadUrl);
        Assert.StartsWith("https://www.lotrointerface.com/downloads/info679", item.InfoUrl);
        Assert.Equal(157777, item.SizeBytes);
        var utilities = StaticPluginCatalog.Embedded.Single(i => i.Id == 1064);
        Assert.Equal("Turbine Utilities", utilities.Name);
        Assert.StartsWith("https://www.lotrointerface.com/downloads/download1064", utilities.DownloadUrl);
        Assert.True(StaticPluginCatalog.IsProtectedFromUninstall(1064));
        Assert.False(StaticPluginCatalog.IsProtectedFromUninstall(0));
    }

    [Fact]
    public void Analyze_MatchesStaticPluginIdZeroAndMarksItUpToDate()
    {
        var item = StaticPluginCatalog.Embedded.Single(i => i.Id == 0);
        var scan = new InstalledScanResult(new[]
        {
            new InstalledPluginInfo(0, "Turbine Examples", "1.0", "Turbine",
                "TurbinePlugins/TurbineExamples.plugincompendium", "TurbinePlugins",
                Array.Empty<string>(), Array.Empty<int>(), "compendium", false),
        }, Array.Empty<ScanIssue>());
        var entry = Assert.Single(CatalogAnalyzer.Analyze(new[] { item }, scan, new Dictionary<int, InstallManifest>()));
        Assert.Equal(CatalogStatus.UpToDate, entry.Status);
        Assert.NotNull(entry.PrimaryInstallation);
    }

    [Fact]
    public void Parse_RejectsInvalidXml()
    {
        Assert.Throws<AppException>(() => StaticPluginCatalog.Parse("<StaticPlugins><Plugins><plugin>"));
    }
}
