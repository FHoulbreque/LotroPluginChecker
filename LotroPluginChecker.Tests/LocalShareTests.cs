using System.IO.Compression;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class LocalShareTests
{
    private static string LocalPluginZip(string name = "My Local Mod", string version = "2.3.4", string author = "Jane")
    {
        var bytes = TestData.BuildZip(
            ($"{name}/{name}.plugin",
                $"<Plugin><Information><Name>{name}</Name><Version>{version}</Version><Author>{author}</Author><Description>A local test plugin.</Description></Information></Plugin>"),
            ($"{name}/Main.lua", "return {}"));
        var path = Path.Combine(Path.GetTempPath(), "lpc-local-" + Guid.NewGuid().ToString("N") + ".zip");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void AnalyzeArchive_ReadsDescriptorMetadata_AndRejectsNonPluginZip()
    {
        using var temp = new TempDirectory();
        var service = new LocalPluginService(AppPaths.Create(temp.Combine("data")));
        var archive = LocalPluginZip();
        try
        {
            var preview = service.AnalyzeArchive(archive, new string('a', 32), "local.zip");
            Assert.Equal("My Local Mod", preview.SuggestedName);
            Assert.Equal("2.3.4", preview.SuggestedVersion);
            Assert.Equal("Jane", preview.SuggestedAuthor);
            Assert.False(preview.HasCompendium);
            Assert.InRange(preview.LocalPluginId, LocalPluginService.LocalIdBase,
                LocalPluginService.LocalIdBase + LocalPluginService.LocalIdRange - 1);

            var broken = Path.Combine(temp.Path, "not-a-plugin.zip");
            File.WriteAllBytes(broken, TestData.BuildZip(("readme.txt", "hello")));
            Assert.Throws<AppException>(() => service.AnalyzeArchive(broken, new string('b', 32), "not-a-plugin.zip"));
        }
        finally { File.Delete(archive); }
    }

    [Fact]
    public async Task LocalArchive_InstallsThroughPipeline_UsesChosenMetadata_AndStripsCompendium()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(root);
        var paths = AppPaths.Create(temp.Combine("data"));
        using var downloader = new AddonDownloader(new StubHttpHandler());
        var install = new PluginInstallService(paths, downloader);
        var local = new LocalPluginService(paths);
        var archive = Path.Combine(temp.Path, "local.zip");
        await File.WriteAllBytesAsync(archive, TestData.SimplePluginZip(77, "LocalMod", "1.0"));
        var preview = local.AnalyzeArchive(archive, new string('c', 32), "local.zip");
        var item = new FeedItem
        {
            Id = preview.LocalPluginId, Name = "My displayed mod", Version = "9.8.7", Author = "Me",
            FileName = "local.zip", Category = "Local ZIP",
        };
        var session = new BrowserSession("LOTRO-Test-Agent/1.0", CookieJar.Empty);
        var summary = await install.InstallAsync(
            root, new FeedSnapshot("local-upload:test", DateTimeOffset.UtcNow, new[] { item }), new[] { item.Id },
            false, session, null, default,
            localArchives: new Dictionary<int, string> { [item.Id] = archive },
            stripCompendiumIds: new HashSet<int> { item.Id });
        Assert.Equal(1, summary.InstalledCount);
        var manifest = (await new ManifestStore(paths.ManifestsDirectory).LoadAllAsync())[item.Id];
        Assert.Equal("My displayed mod", manifest.Name);
        Assert.Equal("9.8.7", manifest.Version);
        Assert.Equal("Me", manifest.Author);
        Assert.Null(manifest.CompendiumPath);
        Assert.DoesNotContain(manifest.Files, f => f.EndsWith(".plugincompendium", StringComparison.OrdinalIgnoreCase));
        var scan = new InstalledPluginScanner().Scan(root, new Dictionary<int, InstallManifest> { [item.Id] = manifest });
        var installed = Assert.Single(scan.Plugins);
        Assert.Equal(item.Id, installed.Id);
        Assert.Equal("My displayed mod", installed.Name);
        Assert.Equal("9.8.7", installed.Version);
    }

    [Fact]
    public void OfficialRecognition_RequiresSameIdAndName_AndComparesVersions()
    {
        using var temp = new TempDirectory();
        var local = new LocalPluginService(AppPaths.Create(temp.Combine("data")));
        var archive = temp.Combine("official.zip");
        File.WriteAllBytes(archive, TestData.SimplePluginZip(77, "LocalMod", "1.0"));
        var preview = local.AnalyzeArchive(archive, new string('e', 32), "official.zip");
        Assert.Equal(77, preview.CompendiumId);
        Assert.Equal("LocalMod", preview.CompendiumName);
        Assert.Equal("1.0", preview.CompendiumVersion);
        Assert.Null(preview.OfficialPluginId);

        var olderZip = LocalPluginService.EnrichWithOfficialRecognition(preview, new[] { TestData.Item(77, "Local Mod", "2.0") });
        Assert.Equal(77, olderZip.OfficialPluginId);
        Assert.Equal("Local Mod", olderZip.OfficialName);
        Assert.Equal("2.0", olderZip.FeedVersion);
        Assert.Equal(VersionRelation.RemoteNewer, olderZip.OfficialVersionRelation);

        var same = LocalPluginService.EnrichWithOfficialRecognition(preview, new[] { TestData.Item(77, "local-mod", "1.0") });
        Assert.Equal(VersionRelation.Equal, same.OfficialVersionRelation);

        var newerZip = LocalPluginService.EnrichWithOfficialRecognition(preview, new[] { TestData.Item(77, "Local Mod", "0.9") });
        Assert.Equal(VersionRelation.RemoteOlder, newerZip.OfficialVersionRelation);
        Assert.Null(LocalPluginService.EnrichWithOfficialRecognition(preview, new[] { TestData.Item(88, "Local Mod", "1.0") }).OfficialPluginId);
        Assert.Null(LocalPluginService.EnrichWithOfficialRecognition(preview, new[] { TestData.Item(77, "Different name", "1.0") }).OfficialPluginId);
        var noCompendium = LocalPluginZip();
        try
        {
            Assert.Null(LocalPluginService.EnrichWithOfficialRecognition(
                local.AnalyzeArchive(noCompendium, new string('f', 32), "local.zip"),
                new[] { TestData.Item(77, "My Local Mod", "1.0") }).OfficialPluginId);
        }
        finally { File.Delete(noCompendium); }
    }

    [Fact]
    public async Task Collection_RoundTripsOfficialGithubAndEmbeddedLocalPlugin()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(Path.Combine(root, "LocalMod"));
        await File.WriteAllTextAsync(Path.Combine(root, "LocalMod", "LocalMod.plugin"),
            "<Plugin><Information><Name>LocalMod</Name><Version>1.0</Version></Information></Plugin>");
        await File.WriteAllTextAsync(Path.Combine(root, "LocalMod", "Main.lua"), "return {}");
        const int localId = LocalPluginService.LocalIdBase + 4242;
        var manifest = new InstallManifest
        {
            PluginId = localId, Name = "My local mod", Version = "1.0", Author = "Me",
            FolderPath = "LocalMod", ArchiveFileName = "LocalMod.zip",
            Files = new() { "LocalMod/LocalMod.plugin", "LocalMod/Main.lua" },
        };
        var manifests = new Dictionary<int, InstallManifest> { [localId] = manifest };
        var pack = new PluginCollectionPack
        {
            Name = "Shared interface", Author = "Me", Description = "Test pack",
            Plugins =
            {
                new PluginCollectionEntry { Source = "lotrointerface", Id = 1362, Name = "Recipe Tracker v3", Version = "3.0.1c", Author = "MentalMicky" },
                new PluginCollectionEntry { Source = "github", Id = 1361133335, Repository = "EsyArda/ChatNotif", DisplayName = "ChatNotif", Name = "ChatNotif", Version = "1.7.0", Tag = "1.7.0", IncludePrereleases = false },
                new PluginCollectionEntry { Source = "local", Id = localId, Name = "My local mod", Version = "1.0", Author = "Me" },
            },
        };
        var service = new PluginCollectionService();
        var destination = temp.Combine("Shared.lpcpack");
        var written = await service.WriteAsync(destination, root, manifests, pack);
        Assert.Equal(3, written.PluginCount);
        Assert.Equal(1, written.LocalArchiveCount);
        var read = await service.ReadAsync(destination);
        Assert.Equal("Shared interface", read.Name);
        Assert.Equal("Me", read.Author);
        Assert.Equal(3, read.Plugins.Count);
        var readLocal = read.Plugins.Single(p => p.Source == "local");
        Assert.Equal($"archives/{localId}.zip", readLocal.ArchiveFile);
        var extracted = temp.Combine("extracted.zip");
        await service.ExtractLocalArchiveAsync(destination, readLocal.ArchiveFile!, extracted);
        using (var zip = ZipFile.OpenRead(extracted))
        {
            Assert.Contains(zip.Entries, e => e.FullName == "LocalMod/LocalMod.plugin");
            Assert.Contains(zip.Entries, e => e.FullName == "LocalMod/Main.lua");
        }
        var localService = new LocalPluginService(AppPaths.Create(temp.Combine("data")));
        var preview = localService.AnalyzeArchive(extracted, new string('d', 32), "LocalMod.zip");
        Assert.Equal("LocalMod", preview.SuggestedName);
        Assert.Equal(new[] { "lotrointerface", "github", "local" }, read.Plugins.Select(p => p.Source).ToArray());
    }
}
