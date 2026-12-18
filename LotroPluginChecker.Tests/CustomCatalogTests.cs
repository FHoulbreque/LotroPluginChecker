using System.Net;
using System.Net.Http;
using System.Text;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class CustomCatalogTests
{
    [Fact]
    public async Task AddSource_UsesCustomNameOrRepositoryName_AndRejectsDuplicate()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-custom-" + Guid.NewGuid().ToString("N"));
        try
        {
            var service = new CustomCatalogService(Path.Combine(root, "custom-catalog.json"), Path.Combine(root, "cache.json"));
            var named = await service.AddSourceAsync("https://github.com/Owner/NamedRepo", "Mon plugin", "*win64*.zip", false);
            var fallback = await service.AddSourceAsync("Owner/FallbackRepo", "", "", false);
            var views = service.GetViews(new Dictionary<int, InstallManifest>());
            Assert.Equal("Mon plugin", views.Single(v => v.Id == named.Id).DisplayName);
            Assert.Equal("FallbackRepo", views.Single(v => v.Id == fallback.Id).DisplayName);
            Assert.Equal("Owner/FallbackRepo", fallback.Repository);
            await Assert.ThrowsAsync<AppException>(() => service.AddSourceAsync("owner/namedrepo", "", "", false));
            Assert.Equal("owner/fallbackrepo", CustomCatalogService.NormalizeRepository("owner/fallbackrepo/"));
            Assert.Equal("owner/fallbackrepo", CustomCatalogService.NormalizeRepository("owner/fallbackrepo/releases"));
            Assert.Equal("Owner/Repo", CustomCatalogService.NormalizeRepository("https://github.com/Owner/Repo/releases/tag/v1.2.3"));
            Assert.Equal("Owner/Repo", CustomCatalogService.NormalizeRepository("https://github.com/Owner/Repo.git/release"));
            Assert.Throws<AppException>(() => CustomCatalogService.NormalizeRepository("https://example.com/a/b"));
            Assert.True(await service.RemoveSourceAsync(fallback.Id));
            Assert.Single(service.GetViews(new Dictionary<int, InstallManifest>()));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Refresh_ParsesReleaseAndComparesWithInstalledManifest()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-custom-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var handler = new StubGitHubHandler();
            handler.Body = "[{\"tag_name\":\"v2.0.0-beta.1\",\"prerelease\":true,\"draft\":false,\"assets\":[]}," +
                "{\"tag_name\":\"v1.2.0\",\"name\":\"Release 1.2\",\"html_url\":\"https://github.com/o/r/releases/tag/v1.2.0\",\"prerelease\":false,\"draft\":false,\"published_at\":\"2026-01-02T03:04:05Z\",\"assets\":[{\"name\":\"plugin-source.zip\",\"browser_download_url\":\"https://github.com/o/r/releases/download/v1.2.0/source.zip\",\"size\":10},{\"name\":\"MyPlugin-win64.zip\",\"browser_download_url\":\"https://github.com/o/r/releases/download/v1.2.0/MyPlugin-win64.zip\",\"size\":1234}]}]";
            var service = new CustomCatalogService(Path.Combine(root, "custom-catalog.json"), Path.Combine(root, "cache.json"), handler);
            var source = await service.AddSourceAsync("https://github.com/o/r", "Nom custom", "*win64*.zip", false);
            var release = await service.RefreshPluginAsync(source);
            Assert.Null(release.ErrorCode);
            Assert.Equal("1.2.0", release.Version);
            Assert.Equal("MyPlugin-win64.zip", release.AssetName);
            Assert.Equal(1234, release.AssetSizeBytes);
            var manifests = new Dictionary<int, InstallManifest>
            {
                [source.Id] = new InstallManifest { PluginId = source.Id, Name = "Nom custom", Version = "1.0.0", Files = new() { "X.plugin" } },
            };
            var view = Assert.Single(service.GetViews(manifests));
            Assert.Equal("updateAvailable", view.Status);
            Assert.Equal("Nom custom", view.DisplayName);
            Assert.Equal("1.0.0", view.InstalledVersion);
            Assert.Equal("1.2.0", view.LatestVersion);
            Assert.Equal("Release 1.2", view.ReleaseName);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task ExportImport_RoundTripsDefinitionsWithoutInstalledState()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-custom-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new CustomCatalogService(Path.Combine(root, "a.json"), Path.Combine(root, "ac.json"));
            await first.AddSourceAsync("o/r", "Mon nom", "*.zip", true);
            var exported = first.ExportJson();
            Assert.Contains("\"displayName\": \"Mon nom\"", exported);
            var second = new CustomCatalogService(Path.Combine(root, "b.json"), Path.Combine(root, "bc.json"));
            var result = await second.ImportJsonAsync(exported);
            Assert.Equal(1, result.Added);
            var imported = Assert.Single(second.LoadCatalog().Plugins);
            Assert.Equal("Mon nom", imported.DisplayName);
            Assert.True(imported.IncludePrereleases);
            var duplicate = await second.ImportJsonAsync(exported);
            Assert.Equal(0, duplicate.Added);
            Assert.Equal(1, duplicate.Skipped);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    private sealed class StubGitHubHandler : HttpMessageHandler
    {
        public string Body { get; set; } = "[]";
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(Body, Encoding.UTF8, "application/json"),
                RequestMessage = request,
            };
            return Task.FromResult(response);
        }
    }
}
