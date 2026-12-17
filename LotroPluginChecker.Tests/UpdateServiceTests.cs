using System.Net;
using System.Text;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class UpdateServiceTests
{
    private const string Api = GitHubUpdateService.ReleasesApi;

    private static string Release(string tag, bool includeInstaller = true, bool prerelease = false, bool draft = false) => $$"""
        {
          "tag_name": "{{tag}}",
          "name": "LOTRO Plugin Checker {{tag}}",
          "html_url": "https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/{{tag}}",
          "published_at": "2026-12-17T12:00:00Z",
          "draft": {{(draft ? "true" : "false")}},
          "prerelease": {{(prerelease ? "true" : "false")}},
          "assets": [
            {{(includeInstaller ? $$"""
              {"name":"LotroPluginChecker-Setup-{{tag.TrimStart('v')}}.exe","browser_download_url":"https://github.com/FHoulbreque/LotroPluginChecker/releases/download/{{tag}}/LotroPluginChecker-Setup-{{tag.TrimStart('v')}}.exe"},
            """ : "")}}
            {"name":"LotroPluginChecker-{{tag.TrimStart('v')}}-portable-win-x64.zip","browser_download_url":"https://github.com/FHoulbreque/LotroPluginChecker/releases/download/{{tag}}/LotroPluginChecker-{{tag.TrimStart('v')}}-portable-win-x64.zip"},
            {"name":"SHA256SUMS.txt","browser_download_url":"https://github.com/FHoulbreque/LotroPluginChecker/releases/download/{{tag}}/SHA256SUMS.txt"}
          ]
        }
        """;

    private static string Releases(params string[] releases) => "[" + string.Join(",", releases) + "]";

    [Fact]
    public async Task NewerRelease_IsDetected_WithInstallerAsset()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(Release("v1.2.0"), Release("v1.1.0"))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);

        var result = await service.CheckAsync("1.0.0", force: true);

        Assert.Equal("available", result.Status);
        Assert.Equal("1.2.0", result.LatestVersion);
        Assert.Equal("v1.2.0", result.TagName);
        Assert.EndsWith("LotroPluginChecker-Setup-1.2.0.exe", result.DownloadUrl);
        Assert.Equal("https://github.com/FHoulbreque/LotroPluginChecker/releases/tag/v1.2.0", result.ReleaseUrl);
        Assert.Equal(DateTimeOffset.Parse("2026-12-17T12:00:00Z"), result.PublishedAt);
        Assert.True(File.Exists(temp.Combine("update.json")));
        Assert.Contains("LotroPluginChecker", handler.Requests[0].UserAgent);
        Assert.Contains("application/vnd.github+json", handler.Requests[0].Accept ?? "");
    }

    [Fact]
    public async Task NewerReleaseWithoutInstaller_FallsBackToPortableZip_AndSameVersionIsUpToDate()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(Release("v1.2.0", includeInstaller: false))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);
        var newer = await service.CheckAsync("1.0.0", force: true);
        Assert.Equal("available", newer.Status);
        Assert.EndsWith(".zip", newer.DownloadUrl);

        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(Release("v1.0.0"))), contentType: "application/json");
        var same = await service.CheckAsync("1.0.0", force: true);
        Assert.Equal("upToDate", same.Status);
        Assert.Null(same.LatestVersion);
    }

    [Fact]
    public async Task BetaUser_IsOfferedNewerBeta_ThenStableFinal()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(
            Release("v1.0.0-beta.2", prerelease: true),
            Release("v1.0.0-beta.1", prerelease: true))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);

        var beta = await service.CheckAsync("1.0.0-beta.1", force: true);
        Assert.Equal("available", beta.Status);
        Assert.Equal("1.0.0-beta.2", beta.LatestVersion);

        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(
            Release("v1.0.0"),
            Release("v1.0.0-beta.2", prerelease: true),
            Release("v1.0.0-beta.1", prerelease: true))), contentType: "application/json");
        var stable = await service.CheckAsync("1.0.0-beta.1", force: true);
        Assert.Equal("available", stable.Status);
        Assert.Equal("1.0.0", stable.LatestVersion);
        Assert.EndsWith("LotroPluginChecker-Setup-1.0.0.exe", stable.DownloadUrl);
    }

    [Fact]
    public async Task StableUser_IsNeverOfferedAPrerelease()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(
            Release("v1.1.0-beta.1", prerelease: true),
            Release("v1.0.0"))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);

        var result = await service.CheckAsync("1.0.0", force: true);

        Assert.Equal("upToDate", result.Status);
        Assert.Null(result.LatestVersion);
    }

    [Fact]
    public async Task EmptyReleases_AndHttp404_ReturnNoReleases()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes("[]"), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);
        Assert.Equal("noReleases", (await service.CheckAsync("1.0.0-beta.1", force: true)).Status);

        handler.AddBytes(Api, Array.Empty<byte>(), HttpStatusCode.NotFound, "application/json");
        var missing = await service.CheckAsync("1.0.0-beta.1", force: true);
        Assert.Equal("noReleases", missing.Status);
        Assert.Null(missing.LatestVersion);
        Assert.EndsWith("/releases", missing.DownloadUrl);
    }

    [Fact]
    public async Task Cache_IsUsedUntilForced_AndOnlyForTheSameVersion()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(Release("v1.2.0"))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);

        await service.CheckAsync("1.0.0");
        var cached = await service.CheckAsync("1.0.0");
        Assert.Equal("available", cached.Status);
        Assert.Single(handler.Requests);
        Assert.Null(await service.LoadCachedAsync("1.1.0"));

        await service.CheckAsync("1.0.0", force: true);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task DraftReleasesAreIgnored_AndRateLimitOrInvalidJsonReturnErrorsWithoutCache()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        handler.AddBytes(Api, Encoding.UTF8.GetBytes(Releases(Release("v9.0.0", draft: true))), contentType: "application/json");
        using var service = new GitHubUpdateService(temp.Combine("update.json"), handler);
        Assert.Equal("noReleases", (await service.CheckAsync("1.0.0", force: true)).Status);

        File.Delete(temp.Combine("update.json"));
        handler.AddBytes(Api, Encoding.UTF8.GetBytes("{}"), HttpStatusCode.Forbidden, "application/json");
        var limited = await service.CheckAsync("1.0.0", force: true);
        Assert.Equal("error", limited.Status);
        Assert.Equal("update.rate_limited", limited.ErrorCode);
        Assert.False(File.Exists(temp.Combine("update.json")));

        handler.AddBytes(Api, Encoding.UTF8.GetBytes("not json"), contentType: "application/json");
        var invalid = await service.CheckAsync("1.0.0", force: true);
        Assert.Equal("error", invalid.Status);
        Assert.Equal("update.invalid_response", invalid.ErrorCode);

        handler.AddBytes(Api, Encoding.UTF8.GetBytes("{}"), contentType: "application/json");
        var notArray = await service.CheckAsync("1.0.0", force: true);
        Assert.Equal("error", notArray.Status);
        Assert.Equal("update.invalid_response", notArray.ErrorCode);
    }
}
