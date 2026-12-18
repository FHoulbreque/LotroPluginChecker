using System.Text.Json;
using System.Security.Cryptography;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class DownloadCacheTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    [Fact]
    public async Task StoreSuccessfulDownload_KeepsLatestVersionAndPrunesOlderOne()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(directory);
            var cache = new DownloadCacheService(directory);
            var v1 = TestData.Item(101, "Foo", "1.0");
            await File.WriteAllBytesAsync(Path.Combine(directory, "incoming-1.zip"), new byte[] { 1, 2, 3 });
            await cache.StoreSuccessfulDownloadAsync(v1, Path.Combine(directory, "incoming-1.zip"));
            Assert.Equal("1.0", Assert.Single(cache.ListEntries()).Version);

            var v2 = v1 with { Version = "2.0" };
            await File.WriteAllBytesAsync(Path.Combine(directory, "incoming-2.zip"), new byte[] { 4, 5 });
            await cache.StoreSuccessfulDownloadAsync(v2, Path.Combine(directory, "incoming-2.zip"));

            var entry = Assert.Single(cache.ListEntries());
            Assert.Equal("Foo", entry.Name);
            Assert.Equal("2.0", entry.Version);
            Assert.Equal(2, entry.SizeBytes);
            Assert.True(File.Exists(Path.Combine(directory, entry.ArchiveFileName)));
            Assert.False(File.Exists(Path.Combine(directory, "101-1.0.zip")));
            Assert.False(File.Exists(Path.Combine(directory, "101-1.0.zip.json")));
            Assert.False(File.Exists(Path.Combine(directory, "incoming-1.zip")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PruneExpired_RemovesOnlyEntriesOlderThanRetention()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(directory);
            var cache = new DownloadCacheService(directory);
            var now = DateTimeOffset.UtcNow;
            var oldItem = TestData.Item(101, "Old", "1.0");
            var recentItem = TestData.Item(202, "Recent", "2.0");
            var oldPath = Path.Combine(directory, "old.zip");
            var recentPath = Path.Combine(directory, "recent.zip");
            await File.WriteAllBytesAsync(oldPath, new byte[] { 1 });
            await File.WriteAllBytesAsync(recentPath, new byte[] { 2 });
            await cache.StoreSuccessfulDownloadAsync(oldItem, oldPath);
            await cache.StoreSuccessfulDownloadAsync(recentItem, recentPath);

            var oldMetadataPath = Path.Combine(directory, "101-1.0.zip.json");
            var oldMetadata = JsonSerializer.Deserialize<DownloadCacheEntry>(await File.ReadAllTextAsync(oldMetadataPath), JsonOptions)!;
            await File.WriteAllTextAsync(oldMetadataPath, JsonSerializer.Serialize(
                oldMetadata with { CachedAtUtc = now - DownloadCacheService.Retention - TimeSpan.FromMinutes(1) }, JsonOptions));

            var removed = cache.PruneExpired(now);

            Assert.Equal(1, removed);
            Assert.Equal("Recent", Assert.Single(cache.ListEntries()).Name);
            Assert.False(File.Exists(Path.Combine(directory, "101-1.0.zip")));
            Assert.True(File.Exists(Path.Combine(directory, "202-2.0.zip")));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PurgeAll_DeletesArchivesMetadataAndReturnsFreedSize()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(directory);
            var cache = new DownloadCacheService(directory);
            var incoming = Path.Combine(directory, "incoming.zip");
            await File.WriteAllBytesAsync(incoming, new byte[] { 1, 2, 3, 4 });
            await cache.StoreSuccessfulDownloadAsync(TestData.Item(101, "Foo", "1.0"), incoming);
            await File.WriteAllTextAsync(Path.Combine(directory, "orphan.tmp"), "x");

            var result = cache.PurgeAll();

            Assert.Equal(3, result.RemovedFiles);
            Assert.True(result.FreedBytes >= 5);
            Assert.Empty(cache.ListEntries());
            Assert.Empty(Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task TryGetUsableArchive_RequiresMatchingVersionAndMd5()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(directory);
            var cache = new DownloadCacheService(directory);
            var bytes = new byte[] { 5, 6, 7, 8 };
            var md5 = Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant();
            var item = TestData.Item(101, "Foo", "1.0") with { Md5 = md5 };
            var incoming = Path.Combine(directory, "incoming.zip");
            await File.WriteAllBytesAsync(incoming, bytes);
            await cache.StoreSuccessfulDownloadAsync(item, incoming);

            Assert.NotNull(cache.TryGetUsableArchive(item));
            Assert.Null(cache.TryGetUsableArchive(item with { Version = "2.0" }));
            Assert.NotNull(cache.TryGetUsableArchive(item));
            Assert.Null(cache.TryGetUsableArchive(item with { Md5 = new string('0', 32) }));
            Assert.Empty(cache.ListEntries());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task DeleteEntry_RemovesOnlyTheSelectedArchive()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "lpc-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var directory = Path.Combine(root, "Downloads");
            Directory.CreateDirectory(directory);
            var cache = new DownloadCacheService(directory);
            var foo = TestData.Item(101, "Foo", "1.0");
            var bar = TestData.Item(202, "Bar", "2.0");
            await File.WriteAllBytesAsync(Path.Combine(directory, "foo.zip"), new byte[] { 1 });
            await File.WriteAllBytesAsync(Path.Combine(directory, "bar.zip"), new byte[] { 2 });
            await cache.StoreSuccessfulDownloadAsync(foo, Path.Combine(directory, "foo.zip"));
            await cache.StoreSuccessfulDownloadAsync(bar, Path.Combine(directory, "bar.zip"));

            Assert.True(cache.DeleteEntry("101-1.0.zip"));
            Assert.Equal("Bar", Assert.Single(cache.ListEntries()).Name);
            Assert.False(File.Exists(Path.Combine(directory, "101-1.0.zip")));
            Assert.False(cache.DeleteEntry("..\\settings.json"));
            Assert.False(cache.DeleteEntry("missing.zip"));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
