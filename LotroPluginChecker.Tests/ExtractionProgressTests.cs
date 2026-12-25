using System.IO.Compression;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class ExtractionProgressTests
{
    [Fact]
    public async Task Extract_ReportsEveryFileCount_AndFinalByteTotals()
    {
        using var temp = new TempDirectory();
        using var memory = new MemoryStream(TestData.BuildZip(
            ("Foo/Foo.plugin", "<Plugin/>"),
            ("Foo/Main.lua", "return { version = '1.0' }"),
            ("Foo/Readme.txt", "readme")));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var plan = ArchivePlanner.Plan(archive);
        var staging = temp.Combine("staging");
        var reports = new List<ZipInstaller.ExtractionProgress>();

        await ZipInstaller.ExtractToStagingAsync(plan, staging, default, reports.Add);

        Assert.Equal(Enumerable.Range(0, plan.Files.Count + 1), reports.Select(r => r.FilesCompleted));
        Assert.All(reports, r => Assert.Equal(plan.Files.Count, r.FilesTotal));
        for (var i = 0; i < plan.Files.Count; i++)
            Assert.Equal(plan.Files[i].TargetPath, reports[i].CurrentFile);
        Assert.Equal(plan.Files[^1].TargetPath, reports[^1].CurrentFile);
        Assert.Equal(0, reports[0].BytesExtracted);
        Assert.Equal(plan.TotalBytes, reports[^1].BytesExtracted);
        Assert.Equal(plan.TotalBytes, reports[^1].BytesTotal);
        foreach (var file in plan.Files)
        {
            var destination = Path.Combine(staging, file.TargetPath.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(destination), destination);
        }
    }

    [Fact]
    public async Task Install_ReportsExtractionProgress_FileByFile()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(root);
        var paths = AppPaths.Create(temp.Combine("data"));
        using var handler = new StubHttpHandler();
        using var downloader = new AddonDownloader(handler);
        var service = new PluginInstallService(paths, downloader);
        var item = TestData.Item(101, "Foo", "1.0");
        handler.AddBytes(item.DownloadUrl, TestData.SimplePluginZip(101, "Foo", "1.0"));
        var progress = new ImmediateProgress<InstallProgress>();

        await service.InstallAsync(
            root,
            new FeedSnapshot("https://feed.test", DateTimeOffset.UtcNow, new[] { item }),
            new[] { 101 },
            false,
            new BrowserSession("LOTRO-Test-Agent/1.0", CookieJar.Empty),
            progress);

        var extracting = progress.Values.Where(p => p.Stage == "extracting").ToList();
        Assert.Equal(new[] { 0, 1, 2, 3 }, extracting.Select(p => p.FilesCompleted));
        Assert.All(extracting, p => Assert.Equal(3, p.FilesTotal));
        Assert.All(extracting, p => Assert.False(string.IsNullOrWhiteSpace(p.CurrentFile)));
        Assert.Equal("Foo/Foo.plugin", extracting[0].CurrentFile);
        Assert.Equal("Foo/Main.lua", extracting[^1].CurrentFile);
        Assert.Equal(0.75, extracting[0].Fraction, 3);
        Assert.Equal(0.9, extracting[^1].Fraction, 3);
        Assert.True(extracting[^1].BytesTotal > 0);
        Assert.Equal(extracting[^1].BytesTotal, extracting[^1].BytesReceived);

        var installing = progress.Values.Where(p => p.Stage == "installing").ToList();
        // The whole dedicated folder is moved in one operation, including for small plugins.
        Assert.Equal(new[] { 0, 3 }, installing.Select(p => p.FilesCompleted));
        Assert.All(installing, p => Assert.Equal(3, p.FilesTotal));
        Assert.Equal("Foo/Foo.plugin", installing[0].CurrentFile);
        Assert.Equal("Foo/", installing[^1].CurrentFile);
        Assert.Equal(0.9, installing[0].Fraction, 3);
        Assert.Equal(0.98, installing[^1].Fraction, 3);
        Assert.True(File.Exists(Path.Combine(root, "Foo", "Foo.plugin")));
    }

    [Fact]
    public async Task Extract_CopiesFileLargerThanBuffer_WithoutCorruption()
    {
        using var temp = new TempDirectory();
        var largeContent = string.Concat(Enumerable.Repeat("0123456789abcdef", 7000));
        using var memory = new MemoryStream(TestData.BuildZip(
            ("Foo/Foo.plugin", "<Plugin/>"),
            ("Foo/Large.lua", largeContent)));
        using var archive = new ZipArchive(memory, ZipArchiveMode.Read);
        var plan = ArchivePlanner.Plan(archive);
        var staging = temp.Combine("staging");

        await ZipInstaller.ExtractToStagingAsync(plan, staging);

        var extracted = await File.ReadAllTextAsync(Path.Combine(staging, "Foo", "Large.lua"));
        Assert.Equal(largeContent, extracted);
    }
}
