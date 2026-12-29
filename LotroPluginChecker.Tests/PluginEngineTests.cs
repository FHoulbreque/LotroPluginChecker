using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Security;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

internal static class TestData
{
    public static string Compendium(int id, string name, string version, string[]? descriptors = null, int[]? dependencies = null)
    {
        var descriptorXml = string.Concat((descriptors ?? Array.Empty<string>()).Select(d => $"<descriptor>{SecurityElement.Escape(d)}</descriptor>"));
        var dependencyXml = string.Concat((dependencies ?? Array.Empty<int>()).Select(d => $"<dependency>{d}</dependency>"));
        return $"<PluginConfig><Id>{id}</Id><Name>{SecurityElement.Escape(name)}</Name><Version>{SecurityElement.Escape(version)}</Version><Author>Test</Author><InfoUrl>https://example.test/info</InfoUrl><DownloadUrl>https://example.test/download</DownloadUrl><Descriptors>{descriptorXml}</Descriptors><Dependencies>{dependencyXml}</Dependencies></PluginConfig>";
    }

    public static FeedItem Item(int id, string name = "Foo", string version = "1.0") => new()
    {
        Id = id,
        Name = name,
        Author = "Test",
        Version = version,
        Category = "Tests",
        DownloadUrl = $"https://downloads.test/{id}-{version}.zip",
        FileName = $"{name}-{version}.zip",
        SizeBytes = 100,
    };

    public static byte[] BuildZip(params (string Path, string Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                var entry = archive.CreateEntry(path);
                using var stream = entry.Open();
                var bytes = Encoding.UTF8.GetBytes(content);
                stream.Write(bytes);
            }
        }
        return memory.ToArray();
    }

    public static byte[] SimplePluginZip(int id, string name, string version, int[]? dependencies = null, string[]? extraFiles = null, string? compendiumOverride = null)
    {
        var list = new List<(string, string)>
        {
            ($"{name}/{name}.plugin", $"<Plugin><Information><Name>{name}</Name><Version>{version}</Version></Information></Plugin>"),
            ($"{name}/{name}.plugincompendium", compendiumOverride ?? Compendium(id, name, version, new[] { $"{name}\\{name}.plugin" }, dependencies)),
            ($"{name}/Main.lua", $"return {{ version = '{version}' }}"),
        };
        foreach (var extra in extraFiles ?? Array.Empty<string>()) list.Add(($"{name}/{extra}", extra));
        return BuildZip(list.ToArray());
    }
}

internal sealed class StubHttpHandler : HttpMessageHandler
{
    public Dictionary<string, HttpResponseMessage> Responses { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<(string Uri, string? UserAgent, string? Cookie, string? Accept)> Requests { get; } = new();
    public Func<HttpRequestMessage, HttpResponseMessage?>? Dynamic { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri!.AbsoluteUri;
        var ua = request.Headers.UserAgent.ToString();
        var cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : null;
        var accept = request.Headers.TryGetValues("Accept", out var acceptValues) ? string.Join(", ", acceptValues) : null;
        Requests.Add((uri, ua, cookie, accept));
        var response = Dynamic?.Invoke(request) ??
                       (Responses.TryGetValue(uri, out var found) ? Clone(found) : new HttpResponseMessage(HttpStatusCode.NotFound));
        return Task.FromResult(response);
    }

    private static HttpResponseMessage Clone(HttpResponseMessage source)
    {
        var clone = new HttpResponseMessage(source.StatusCode);
        if (source.Headers.Location is not null) clone.Headers.Location = source.Headers.Location;
        if (source.Content is ByteArrayContent bytes)
        {
            var data = bytes.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            clone.Content = new ByteArrayContent(data);
            foreach (var header in source.Content.Headers)
                clone.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        return clone;
    }

    public void AddBytes(string uri, byte[] bytes, HttpStatusCode status = HttpStatusCode.OK, string contentType = "application/zip")
    {
        var response = new HttpResponseMessage(status) { Content = new ByteArrayContent(bytes) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        Responses[uri] = response;
    }
}

internal sealed class ImmediateProgress<T> : IProgress<T>
{
    public List<T> Values { get; } = new();
    public void Report(T value) => Values.Add(value);
}

public sealed class ScannerAndCatalogTests
{
    [Fact]
    public void Scan_ReadsCompendiumsAndIgnoresMalformedOnes()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(Path.Combine(root, "Foo"));
        File.WriteAllText(Path.Combine(root, "Foo", "Foo.plugincompendium"), TestData.Compendium(42, "Foo", "1.2.0", new[] { "Foo\\Foo.plugin" }, new[] { 7 }));
        File.WriteAllText(Path.Combine(root, "Foo", "Foo.plugin"), "<Plugin />");
        File.WriteAllText(Path.Combine(root, "Broken.plugincompendium"), "<not-valid");

        var scan = new InstalledPluginScanner().Scan(root);

        var plugin = Assert.Single(scan.Plugins);
        Assert.Equal(42, plugin.Id);
        Assert.Equal("Foo", plugin.Name);
        Assert.Equal("1.2.0", plugin.Version);
        Assert.Equal("Foo/Foo.plugincompendium", plugin.CompendiumRelativePath);
        Assert.Equal("Foo", plugin.FolderRelativePath);
        Assert.Equal(new[] { "Foo/Foo.plugin" }, plugin.Descriptors);
        Assert.Equal(new[] { 7 }, plugin.Dependencies);
        Assert.Single(scan.Issues);
        Assert.Equal("compendium.invalid_xml", scan.Issues[0].Code);
    }

    [Fact]
    public void Scan_ManifestFallback_RecognisesArchiveWithoutCompendium()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(Path.Combine(root, "Bare"));
        File.WriteAllText(Path.Combine(root, "Bare", "Bare.plugin"), "<Plugin />");
        var manifest = new InstallManifest
        {
            PluginId = 88,
            Name = "Bare",
            Version = "3.0",
            Author = "Test",
            FolderPath = "Bare",
            Files = new List<string> { "Bare/Bare.plugin" },
        };
        var scan = new InstalledPluginScanner().Scan(root, new Dictionary<int, InstallManifest> { [88] = manifest });
        var plugin = Assert.Single(scan.Plugins);
        Assert.Equal("manifest", plugin.Source);
        Assert.Equal(88, plugin.Id);
        Assert.True(plugin.ManagedByApp);
        Assert.Null(plugin.CompendiumRelativePath);
    }

    [Fact]
    public void Scan_MissingDirectory_IsAnExpectedError()
    {
        using var temp = new TempDirectory();
        var ex = Assert.Throws<AppException>(() => new InstalledPluginScanner().Scan(temp.Combine("missing")));
        Assert.Equal("directory.missing", ex.Code);
    }

    [Fact]
    public void Analyze_AllStatuses_AndInstalledOnlyItems()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(root);
        void Add(int id, string name, string version)
        {
            Directory.CreateDirectory(Path.Combine(root, name));
            File.WriteAllText(Path.Combine(root, name, $"{name}.plugincompendium"), TestData.Compendium(id, name, version));
        }
        Add(1, "Fresh", "1.0");
        Add(2, "Old", "1.0");
        Add(3, "Ahead", "2.0");
        Add(4, "Odd", "nightly");
        Add(9, "LocalOnly", "1.0");
        var feed = new[]
        {
            TestData.Item(1, "Fresh", "v1.0.0"),
            TestData.Item(2, "Old", "1.1"),
            TestData.Item(3, "Ahead", "1.5"),
            TestData.Item(4, "Odd", "0.9.1"),
            TestData.Item(5, "Absent", "1.0"),
        };
        var scan = new InstalledPluginScanner().Scan(root);
        var states = CatalogAnalyzer.Analyze(feed, scan, new Dictionary<int, InstallManifest>());

        Assert.Equal(CatalogStatus.UpToDate, states.Single(s => s.Item.Id == 1).Status);
        Assert.Equal(CatalogStatus.UpdateAvailable, states.Single(s => s.Item.Id == 2).Status);
        Assert.Equal(CatalogStatus.LocalNewer, states.Single(s => s.Item.Id == 3).Status);
        Assert.Equal(CatalogStatus.Different, states.Single(s => s.Item.Id == 4).Status);
        Assert.Equal(CatalogStatus.NotInstalled, states.Single(s => s.Item.Id == 5).Status);
        Assert.Contains(scan.Plugins, p => p.Id == 9);
    }
}

public sealed class ArchivePlannerTests
{
    private static ArchivePlan Plan(params (string Path, string Content)[] entries)
    {
        using var memory = new MemoryStream(TestData.BuildZip(entries));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        return ArchivePlanner.Plan(archive);
    }

    private static byte[] FlatZip(int fileCount)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            var plugin = archive.CreateEntry("Large/Large.plugin");
            using (var writer = new StreamWriter(plugin.Open()))
                writer.Write("<Plugin/>");
            for (var i = 1; i < fileCount; i++)
                archive.CreateEntry($"Large/assets/{i:D6}.tga");
        }
        return memory.ToArray();
    }

    [Fact]
    public void Plan_StripsReleaseWrapper_AndReadsDescriptorsAndDependencies()
    {
        var plan = Plan(
            ("Release/Foo/Foo.plugin", "<Plugin/>"),
            ("Release/Foo/Foo.plugincompendium", TestData.Compendium(42, "Foo", "2.0", new[] { "Foo\\Foo.plugin" }, new[] { 12, 15 })),
            ("Release/Foo/readme.txt", "hi"));

        Assert.Equal("Release", plan.StripPrefix);
        Assert.Equal("Foo", plan.FolderTargetPath);
        Assert.Equal("Foo/Foo.plugincompendium", plan.CompendiumTargetPath);
        Assert.Equal(new[] { 12, 15 }, plan.Dependencies);
        Assert.Contains(plan.Files, f => f.TargetPath == "Foo/Foo.plugin");
        Assert.Equal(3, plan.Files.Count);
    }

    [Fact]
    public void Plan_KeepsNormalFolderStructure()
    {
        var plan = Plan(
            ("Foo/Foo.plugin", "<Plugin/>"),
            ("Foo/Foo.plugincompendium", TestData.Compendium(42, "Foo", "2.0", new[] { "Foo\\Foo.plugin" })));
        Assert.Equal("", plan.StripPrefix);
        Assert.Contains(plan.Files, f => f.TargetPath == "Foo/Foo.plugincompendium");
    }

    [Fact]
    public void Plan_StripsPluginsWrapper_WhenThereIsNoCompendium()
    {
        var plan = Plan(("Plugins/Bar/Bar.plugin", "<Plugin/>"), ("Plugins/Bar/main.lua", "return {}"));
        Assert.Equal("Plugins", plan.StripPrefix);
        Assert.Equal("Bar", plan.FolderTargetPath);
        Assert.Contains(plan.Files, f => f.TargetPath == "Bar/Bar.plugin");
    }

    [Fact]
    public void Plan_IgnoresMacOsMetadata()
    {
        var plan = Plan(
            ("Foo/Foo.plugin", "<Plugin/>"),
            ("__MACOSX/Foo/._Foo.plugin", "junk"),
            ("Foo/.DS_Store", "junk"),
            ("Foo/Thumbs.db", "junk"));
        Assert.Single(plan.Files);
    }

    [Fact]
    public void Plan_AcceptsLargeIconHeavyArchive_AbovePreviousFileLimit()
    {
        using var memory = new MemoryStream(FlatZip(8_400));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);

        var plan = ArchivePlanner.Plan(archive);

        Assert.Equal(8_400, plan.Files.Count);
        Assert.Contains(plan.Files, f => f.TargetPath == "Large/Large.plugin");
    }

    [Fact]
    public void Plan_RejectsArchive_AboveNewFileLimit()
    {
        using var memory = new MemoryStream(FlatZip(ArchivePlanner.MaxFileCount + 1));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);

        var ex = Assert.Throws<AppException>(() => ArchivePlanner.Plan(archive));

        Assert.Equal("archive.too_many_files", ex.Code);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("Foo/../../evil.txt")]
    [InlineData("/absolute.txt")]
    [InlineData("C:\\absolute.txt")]
    [InlineData("Foo/evil.txt:stream")]
    [InlineData("Foo/con.txt")]
    [InlineData("Foo/trailing.")]
    public void Plan_RejectsUnsafeArchivePaths(string badEntry)
    {
        var ex = Assert.Throws<AppException>(() => Plan(("Foo/Foo.plugin", "<Plugin/>"), (badEntry, "evil")));
        Assert.Equal("archive.unsafe_entry", ex.Code);
    }

    [Fact]
    public void Plan_RejectsDuplicatePathsCaseInsensitively()
    {
        var ex = Assert.Throws<AppException>(() => Plan(("Foo/Foo.plugin", "a"), ("foo/foo.PLUGIN", "b")));
        Assert.Equal("archive.duplicate_entry", ex.Code);
    }

    [Fact]
    public void Plan_RejectsInvalidCompendium_AndArchiveWithoutPluginFiles()
    {
        var invalid = Assert.Throws<AppException>(() => Plan(
            ("Foo/Foo.plugin", "<Plugin/>"), ("Foo/Foo.plugincompendium", "<PluginConfig><Id>bad</Id></PluginConfig>")));
        Assert.Equal("archive.invalid_compendium", invalid.Code);
        var noPlugin = Assert.Throws<AppException>(() => Plan(("Foo/readme.txt", "hello")));
        Assert.Equal("archive.no_plugin_files", noPlugin.Code);
    }
}

public sealed class InstallTransactionCleanupTests
{
    [Fact]
    public void CleanupCompletedBackups_RemovesFinishedUpdateBackups_AndKeepsProfilesAndIncompleteRecords()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Backups");
        var completed = Path.Combine(root, "20261225-000000000-101");
        Directory.CreateDirectory(Path.Combine(completed, "files"));
        File.WriteAllText(Path.Combine(completed, "files", "old.txt"), "old version");
        File.WriteAllText(Path.Combine(completed, "backup.json"), "{\"pluginId\":101,\"completed\":true}");

        var incomplete = Path.Combine(root, "20261225-000000001-101");
        Directory.CreateDirectory(incomplete);
        File.WriteAllText(Path.Combine(incomplete, "backup.json"), "{\"pluginId\":101,\"completed\":false}");

        var profile = Path.Combine(root, "Profiles", "profile-1");
        Directory.CreateDirectory(profile);
        File.WriteAllText(Path.Combine(profile, "keep.txt"), "profile backup");

        var removed = InstallTransaction.CleanupCompletedBackups(root);

        Assert.Equal(1, removed);
        Assert.False(Directory.Exists(completed));
        Assert.True(File.Exists(Path.Combine(incomplete, "backup.json")));
        Assert.True(File.Exists(Path.Combine(profile, "keep.txt")));
    }
}

public sealed class InstallServiceTests
{
    private sealed class Context : IDisposable
    {
        public Context()
        {
            Temp = new TempDirectory();
            Root = Temp.Combine("Plugins");
            Directory.CreateDirectory(Root);
            Paths = AppPaths.Create(Temp.Combine("data"));
            Handler = new StubHttpHandler();
            Downloader = new AddonDownloader(Handler);
            Service = new PluginInstallService(Paths, Downloader);
            Session = new BrowserSession("LOTRO-Test-Agent/1.0", CookieJar.Empty);
        }
        public TempDirectory Temp { get; }
        public string Root { get; }
        public AppPaths Paths { get; }
        public StubHttpHandler Handler { get; }
        public AddonDownloader Downloader { get; }
        public PluginInstallService Service { get; }
        public BrowserSession Session { get; }
        public void Dispose() { Downloader.Dispose(); Temp.Dispose(); }
    }

    [Fact]
    public async Task Install_ThenUpdate_BacksUpChangedFile_AndRemovesObsoleteTrackedFile()
    {
        using var c = new Context();
        var v1 = TestData.Item(101, "Foo", "1.0");
        var zip1 = TestData.SimplePluginZip(101, "Foo", "1.0", extraFiles: new[] { "Old.txt" });
        c.Handler.AddBytes(v1.DownloadUrl, zip1);
        var summary1 = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v1 }), new[] { 101 }, false, c.Session);

        Assert.Equal(OperationOutcome.Installed, Assert.Single(summary1.Results).Outcome);
        Assert.True(File.Exists(Path.Combine(c.Root, "Foo", "Foo.plugin")));
        Assert.True(File.Exists(Path.Combine(c.Root, "Foo", "Old.txt")));
        var manifests = await new ManifestStore(c.Paths.ManifestsDirectory).LoadAllAsync();
        Assert.Equal(4, manifests[101].Files.Count);
        Assert.Equal("1.0", manifests[101].Version);
        Assert.Equal("1.0", Assert.Single(new DownloadCacheService(c.Paths.DownloadsDirectory).ListEntries()).Version);

        var summarySkip = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v1 }), new[] { 101 }, false, c.Session);
        Assert.Equal(OperationOutcome.UpToDate, Assert.Single(summarySkip.Results).Outcome);
        Assert.Single(c.Handler.Requests);

        var v2 = v1 with { Version = "2.0", DownloadUrl = "https://downloads.test/101-2.0.zip", FileName = "Foo-2.0.zip" };
        var zip2 = TestData.BuildZip(
            ("Foo/Foo.plugin", "<Plugin><Information><Name>Foo</Name><Version>2.0</Version></Information></Plugin>"),
            ("Foo/Foo.plugincompendium", TestData.Compendium(101, "Foo", "2.0", new[] { "Foo\\Foo.plugin" })),
            ("Foo/Main.lua", "return { version = '2.0' }"),
            ("Foo/New.txt", "new"));
        c.Handler.AddBytes(v2.DownloadUrl, zip2);
        var summary2 = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v2 }), new[] { 101 }, false, c.Session);

        Assert.Equal(OperationOutcome.Updated, Assert.Single(summary2.Results).Outcome);
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "Old.txt")));
        Assert.True(File.Exists(Path.Combine(c.Root, "Foo", "New.txt")));
        Assert.Contains("2.0", await File.ReadAllTextAsync(Path.Combine(c.Root, "Foo", "Main.lua")));
        var backups = Directory.GetFiles(c.Paths.BackupsDirectory, "backup.json", SearchOption.AllDirectories);
        Assert.NotEmpty(backups);
        Assert.Contains(backups, file => File.ReadAllText(file).Replace(" ", "").Contains("\"completed\":true"));
        Assert.Contains(backups, file => File.ReadAllText(file).Contains("Old.txt"));
        var updated = await new ManifestStore(c.Paths.ManifestsDirectory).LoadAllAsync();
        Assert.Equal("2.0", updated[101].Version);
        Assert.DoesNotContain(updated[101].Files, f => f.EndsWith("Old.txt"));
        var cached = Assert.Single(new DownloadCacheService(c.Paths.DownloadsDirectory).ListEntries());
        Assert.Equal("2.0", cached.Version);
        Assert.False(File.Exists(Path.Combine(c.Paths.DownloadsDirectory, "101-1.0.zip")));
    }

    [Fact]
    public async Task Install_ThenUpdate_LargeDedicatedFolder_RemovesOldFilesAndKeepsManifest()
    {
        using var c = new Context();
        var v1 = TestData.Item(102, "BigPlugin", "1.0");
        var first = new List<(string Path, string Content)>
        {
            ("BigPlugin/BigPlugin.plugin", "<Plugin/>"),
            ("BigPlugin/BigPlugin.plugincompendium", TestData.Compendium(102, "BigPlugin", "1.0", new[] { "BigPlugin\\BigPlugin.plugin" })),
        };
        for (var i = 0; i < 40; i++) first.Add(($"BigPlugin/assets/{i:D2}.txt", $"v1-{i}"));
        c.Handler.AddBytes(v1.DownloadUrl, TestData.BuildZip(first.ToArray()));
        await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v1 }), new[] { 102 }, false, c.Session);

        var v2 = v1 with { Version = "2.0", DownloadUrl = "https://downloads.test/102-2.0.zip", FileName = "BigPlugin-2.0.zip" };
        var second = first.Where(e => !e.Path.EndsWith("39.txt", StringComparison.Ordinal)).ToList();
        second.Add(("BigPlugin/assets/new.txt", "new"));
        c.Handler.AddBytes(v2.DownloadUrl, TestData.BuildZip(second.ToArray()));
        var summary = await c.Service.InstallAsync(
            c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v2 }), new[] { 102 }, false, c.Session);

        Assert.Equal(OperationOutcome.Updated, Assert.Single(summary.Results).Outcome);
        Assert.False(File.Exists(Path.Combine(c.Root, "BigPlugin", "assets", "39.txt")));
        Assert.True(File.Exists(Path.Combine(c.Root, "BigPlugin", "assets", "new.txt")));
        var manifests = await new ManifestStore(c.Paths.ManifestsDirectory).LoadAllAsync();
        Assert.Equal("2.0", manifests[102].Version);
        Assert.DoesNotContain(manifests[102].Files, f => f.EndsWith("39.txt", StringComparison.Ordinal));
        Assert.Contains(manifests[102].Files, f => f.EndsWith("new.txt", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Install_ReusesCachedArchiveWhenVersionAndMd5Match()
    {
        using var c = new Context();
        var bytes = TestData.SimplePluginZip(101, "Foo", "1.0");
        var md5 = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(bytes)).ToLowerInvariant();
        var item = TestData.Item(101, "Foo", "1.0") with { Md5 = md5 };
        c.Handler.AddBytes(item.DownloadUrl, bytes);
        var feed = new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { item });

        var first = await c.Service.InstallAsync(c.Root, feed, new[] { 101 }, false, c.Session);
        Assert.Equal(OperationOutcome.Installed, Assert.Single(first.Results).Outcome);
        Assert.Single(c.Handler.Requests);
        await c.Service.UninstallAsync(c.Root, 101);

        var second = await c.Service.InstallAsync(c.Root, feed, new[] { 101 }, false, c.Session);

        Assert.Equal(OperationOutcome.Installed, Assert.Single(second.Results).Outcome);
        Assert.Single(c.Handler.Requests);
        Assert.True(File.Exists(Path.Combine(c.Root, "Foo", "Foo.plugin")));
        Assert.Equal("1.0", Assert.Single(new DownloadCacheService(c.Paths.DownloadsDirectory).ListEntries()).Version);
    }

    [Fact]
    public async Task Install_QueuesDependenciesFromDownloadedCompendium()
    {
        using var c = new Context();
        var foo = TestData.Item(101, "Foo", "1.0");
        var bar = TestData.Item(202, "Bar", "2.0");
        c.Handler.AddBytes(foo.DownloadUrl, TestData.SimplePluginZip(101, "Foo", "1.0", dependencies: new[] { 202 }));
        c.Handler.AddBytes(bar.DownloadUrl, TestData.SimplePluginZip(202, "Bar", "2.0"));
        var progress = new ImmediateProgress<InstallProgress>();

        var summary = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { foo, bar }), new[] { 101 }, false, c.Session, progress);

        Assert.Equal(2, summary.Results.Count);
        Assert.All(summary.Results, r => Assert.Equal(OperationOutcome.Installed, r.Outcome));
        var dep = summary.Results.Single(r => r.PluginId == 202);
        Assert.True(dep.IsDependency);
        Assert.True(File.Exists(Path.Combine(c.Root, "Bar", "Bar.plugin")));
        Assert.Contains(progress.Values, p => p.Stage == "dependency" && p.PluginId == 202);
        Assert.Equal(2, c.Handler.Requests.Count);
    }

    [Fact]
    public async Task Install_MissingDependency_IsReportedButPluginIsInstalled()
    {
        using var c = new Context();
        var foo = TestData.Item(101, "Foo", "1.0");
        c.Handler.AddBytes(foo.DownloadUrl, TestData.SimplePluginZip(101, "Foo", "1.0", dependencies: new[] { 999 }));
        var summary = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { foo }), new[] { 101 }, false, c.Session);

        Assert.Equal(1, summary.InstalledCount);
        var missing = summary.Results.Single(r => r.PluginId == 999);
        Assert.Equal("dependency.missing_from_feed", missing.MessageCode);
        Assert.True(missing.IsDependency);
    }

    [Fact]
    public async Task Install_CorruptArchiveOrMd5Mismatch_DoesNotTouchPluginFiles()
    {
        using var c = new Context();
        var badZip = TestData.Item(101, "Bad", "1.0");
        c.Handler.AddBytes(badZip.DownloadUrl, Encoding.UTF8.GetBytes("not a zip"));
        var summary = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { badZip }), new[] { 101 }, false, c.Session);
        Assert.Equal("archive.invalid_zip", Assert.Single(summary.Results).MessageCode);
        Assert.Empty(Directory.GetFileSystemEntries(c.Root));

        var badMd5 = TestData.Item(102, "Hash", "1.0") with { Md5 = new string('0', 32) };
        c.Handler.AddBytes(badMd5.DownloadUrl, TestData.SimplePluginZip(102, "Hash", "1.0"));
        var summary2 = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { badMd5 }), new[] { 102 }, false, c.Session);
        Assert.Equal("download.md5_mismatch", Assert.Single(summary2.Results).MessageCode);
        Assert.Empty(Directory.GetFileSystemEntries(c.Root));
    }

    [Fact]
    public async Task Install_HttpForbidden_ReportsCloudflareAndLeavesDirectoryEmpty()
    {
        using var c = new Context();
        var foo = TestData.Item(101, "Foo", "1.0");
        c.Handler.AddBytes(foo.DownloadUrl, Array.Empty<byte>(), HttpStatusCode.Forbidden, "text/html");
        var summary = await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { foo }), new[] { 101 }, false, c.Session);
        Assert.Equal("download.cloudflare", Assert.Single(summary.Results).MessageCode);
        Assert.Empty(Directory.GetFileSystemEntries(c.Root));
    }

    [Fact]
    public async Task Install_ForceReinstalls_UpToDatePlugin_FromCache()
    {
        using var c = new Context();
        var foo = TestData.Item(101, "Foo", "1.0");
        c.Handler.AddBytes(foo.DownloadUrl, TestData.SimplePluginZip(101, "Foo", "1.0"));
        var feed = new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { foo });
        await c.Service.InstallAsync(c.Root, feed, new[] { 101 }, false, c.Session);
        var summary = await c.Service.InstallAsync(c.Root, feed, new[] { 101 }, true, c.Session);
        Assert.Equal(OperationOutcome.Updated, Assert.Single(summary.Results).Outcome);
        Assert.Single(c.Handler.Requests);
        Assert.Equal("1.0", Assert.Single(new DownloadCacheService(c.Paths.DownloadsDirectory).ListEntries()).Version);
    }

    [Fact]
    public async Task CommitFailure_RollsBackNewAndObsoleteFiles_AndKeepsManifest()
    {
        using var c = new Context();
        var v1 = TestData.Item(101, "Foo", "1.0");
        var zip1 = TestData.BuildZip(
            ("Foo/Foo.plugin", "<Plugin/>"),
            ("Foo/Foo.plugincompendium", TestData.Compendium(101, "Foo", "1.0", new[] { "Foo\\Foo.plugin" })),
            ("Foo/Obsolete.txt", "old-data"));
        c.Handler.AddBytes(v1.DownloadUrl, zip1);
        await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { v1 }), new[] { 101 }, false, c.Session);
        var manifestStore = new ManifestStore(c.Paths.ManifestsDirectory);
        var previous = (await manifestStore.LoadAllAsync())[101];

        var v2 = v1 with { Version = "2.0", DownloadUrl = "https://downloads.test/101-fail.zip" };
        var zip2 = TestData.BuildZip(
            ("Foo/Foo.plugin", "<Plugin>new</Plugin>"),
            ("Foo/Foo.plugincompendium", TestData.Compendium(101, "Foo", "2.0", new[] { "Foo\\Foo.plugin" })),
            ("Foo/New.txt", "new-data"),
            ("Foo/WillFail.txt", "never"));
        using var memory = new MemoryStream(zip2);
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var plan = ArchivePlanner.Plan(archive);
        var staging = c.Temp.Combine("staging");
        await ZipInstaller.ExtractToStagingAsync(plan, staging);

        var ex = await Assert.ThrowsAsync<AppException>(() => InstallTransaction.CommitAsync(
            c.Root, staging, plan, v2, v2.FileName, previous, manifestStore, c.Paths.BackupsDirectory,
            CancellationToken.None,
            beforeWriteForTests: relative =>
            {
                if (relative == "Foo/WillFail.txt") throw new InvalidOperationException("simulated disk failure");
                return Task.CompletedTask;
            }));

        Assert.Equal("install.commit_failed", ex.Code);
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "New.txt")));
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "WillFail.txt")));
        Assert.Equal("old-data", await File.ReadAllTextAsync(Path.Combine(c.Root, "Foo", "Obsolete.txt")));
        Assert.Equal("<Plugin/>", await File.ReadAllTextAsync(Path.Combine(c.Root, "Foo", "Foo.plugin")));
        var still = (await manifestStore.LoadAllAsync())[101];
        Assert.Equal("1.0", still.Version);
        Assert.Equal(previous.Files, still.Files);
    }

    [Fact]
    public async Task Uninstall_RemovesOnlyTrackedFiles_AndKeepsSiblingNotesAndPluginData()
    {
        using var c = new Context();
        var foo = TestData.Item(101, "Foo", "1.0");
        c.Handler.AddBytes(foo.DownloadUrl, TestData.SimplePluginZip(101, "Foo", "1.0", extraFiles: new[] { "Old.txt" }));
        await c.Service.InstallAsync(c.Root, new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { foo }), new[] { 101 }, false, c.Session);
        // These files are deliberately outside the manifest and must survive.
        var userNote = Path.Combine(c.Root, "Foo", "MyNotes.txt");
        await File.WriteAllTextAsync(userNote, "keep me");
        var sibling = Path.Combine(c.Root, "Arebel", "Other.plugin");
        Directory.CreateDirectory(Path.GetDirectoryName(sibling)!);
        await File.WriteAllTextAsync(sibling, "<Plugin/>");
        var pluginData = c.Temp.Combine("PluginData", "account", "Foo.plugindata");
        Directory.CreateDirectory(Path.GetDirectoryName(pluginData)!);
        await File.WriteAllTextAsync(pluginData, "character settings");

        var result = await c.Service.UninstallAsync(c.Root, 101);

        Assert.Equal(101, result.PluginId);
        Assert.Equal(4, result.FilesRemoved);
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "Foo.plugin")));
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "Main.lua")));
        Assert.False(File.Exists(Path.Combine(c.Root, "Foo", "Old.txt")));
        Assert.True(File.Exists(userNote));
        Assert.True(File.Exists(sibling));
        Assert.Equal("character settings", await File.ReadAllTextAsync(pluginData));
        Assert.DoesNotContain(
            Directory.EnumerateDirectories(c.Paths.BackupsDirectory),
            directory => directory.EndsWith("-uninstall", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(
            Directory.EnumerateDirectories(c.Paths.StagingDirectory),
            directory => directory.EndsWith("-uninstall-rollback", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(await new ManifestStore(c.Paths.ManifestsDirectory).LoadAllAsync());
    }

    [Fact]
    public async Task Uninstall_WithoutManifest_IsRefusedAndLeavesFilesUntouched()
    {
        using var c = new Context();
        Directory.CreateDirectory(Path.Combine(c.Root, "Manual"));
        var file = Path.Combine(c.Root, "Manual", "Manual.plugin");
        await File.WriteAllTextAsync(file, "<Plugin/>");

        var ex = await Assert.ThrowsAsync<AppException>(() => c.Service.UninstallAsync(c.Root, 999));

        Assert.Equal("uninstall.not_managed", ex.Code);
        Assert.True(File.Exists(file));
    }
}

public sealed class DownloaderTests
{
    [Fact]
    public async Task Download_NotFound_IsReportedAsPendingValidation()
    {
        using var temp = new TempDirectory();
        var item = TestData.Item(42) with { DownloadUrl = "https://downloads.test/pending.zip" };
        using var downloader = new AddonDownloader(new StubHttpHandler());
        var file = temp.Combine("pending.zip");
        var ex = await Assert.ThrowsAsync<AppException>(() => downloader.DownloadAsync(item, new BrowserSession("UA", CookieJar.Empty), file));
        Assert.Equal("download.pending_validation", ex.Code);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Download_ForbiddenOnLotroInterface_IsReportedAsPendingValidation()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        var item = TestData.Item(1334) with { DownloadUrl = "https://www.lotrointerface.com/downloads/download1334" };
        handler.AddBytes(item.DownloadUrl, Array.Empty<byte>(), HttpStatusCode.Forbidden, "text/html");
        using var downloader = new AddonDownloader(handler);
        var file = temp.Combine("pending.zip");
        var ex = await Assert.ThrowsAsync<AppException>(() => downloader.DownloadAsync(item, new BrowserSession("UA", CookieJar.Empty), file));
        Assert.Equal("download.pending_validation", ex.Code);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Download_ReplaysWebViewCookies_OnEveryRedirectHop()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        var redirect = new HttpResponseMessage(HttpStatusCode.Found);
        redirect.Headers.Location = new Uri("https://files.lotrointerface.com/releases/sample.zip");
        handler.Responses["https://www.lotrointerface.com/downloads/download42"] = redirect;
        var zip = TestData.BuildZip(("Foo.txt", "payload"));
        handler.AddBytes("https://files.lotrointerface.com/releases/sample.zip", zip);
        using var downloader = new AddonDownloader(handler);
        var jar = CookieJar.FromCdpJson("""{"cookies":[{"name":"cf_clearance","value":"abc","domain":".lotrointerface.com","path":"/","expires":1999999999,"secure":true,"httpOnly":true,"session":false,"partitionKey":{"topLevelSite":"https://lotrointerface.com"}}]}""");
        var item = TestData.Item(42) with { DownloadUrl = "https://www.lotrointerface.com/downloads/download42" };
        var file = temp.Combine("sample.zip");

        var receipt = await downloader.DownloadAsync(item, new BrowserSession("Test-UA/1.0", jar), file);

        Assert.Equal(zip.Length, receipt.Bytes);
        Assert.Equal(zip, await File.ReadAllBytesAsync(file));
        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal("Test-UA/1.0", r.UserAgent);
            Assert.Contains("cf_clearance=abc", r.Cookie);
        });
    }

    [Fact]
    public async Task Download_HtmlChallengeWith200_IsDetectedAsCloudflare()
    {
        using var temp = new TempDirectory();
        var handler = new StubHttpHandler();
        var item = TestData.Item(42) with { DownloadUrl = "https://downloads.test/challenge" };
        handler.AddBytes(item.DownloadUrl, Encoding.UTF8.GetBytes("<!DOCTYPE html><html><title>Just a moment...</title></html>"), contentType: "application/octet-stream");
        using var downloader = new AddonDownloader(handler);
        var ex = await Assert.ThrowsAsync<AppException>(() => downloader.DownloadAsync(item, new BrowserSession("UA", CookieJar.Empty), temp.Combine("file.zip")));
        Assert.Equal("download.cloudflare", ex.Code);
        Assert.False(File.Exists(temp.Combine("file.zip")));
    }
}
