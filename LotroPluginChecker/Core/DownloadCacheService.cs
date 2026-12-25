using System.Text.Json;
using System.Security.Cryptography;

namespace LotroPluginChecker.Core;

public sealed record DownloadCacheEntry(
    int PluginId,
    string Name,
    string Version,
    string ArchiveFileName,
    long SizeBytes,
    DateTimeOffset CachedAtUtc);

public sealed record DownloadCachePurgeResult(int RemovedFiles, long FreedBytes);

/// <summary>
/// Keeps the archive of the last successfully installed version of each plugin under
/// Cache\Downloads. Failed installations never touch the existing cache. The cache is
/// deliberately not part of the profile backups and can be purged from the Backups page.
/// </summary>
public sealed class DownloadCacheService
{
    public static readonly TimeSpan Retention = TimeSpan.FromDays(31);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _directory;

    public DownloadCacheService(string directory)
    {
        _directory = Path.GetFullPath(directory);
    }

    public IReadOnlyList<DownloadCacheEntry> ListEntries()
    {
        if (!Directory.Exists(_directory)) return Array.Empty<DownloadCacheEntry>();
        var results = new List<DownloadCacheEntry>();
        IEnumerable<string> archives;
        try { archives = Directory.EnumerateFiles(_directory, "*.zip"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return results; }
        foreach (var archive in archives)
        {
            try
            {
                var metadataPath = archive + ".json";
                if (!File.Exists(metadataPath)) continue;
                var entry = JsonSerializer.Deserialize<DownloadCacheEntry>(File.ReadAllText(metadataPath), JsonOptions);
                if (entry is null || entry.PluginId < 0 ||
                    !string.Equals(entry.ArchiveFileName, Path.GetFileName(archive), StringComparison.OrdinalIgnoreCase))
                    continue;
                var length = new FileInfo(archive).Length;
                results.Add(entry with { SizeBytes = length });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // A damaged cache entry must not hide the other cached plugins.
            }
        }
        return results
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Version, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task StoreSuccessfulDownloadAsync(
        FeedItem item,
        string downloadedPath,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_directory);
        var archivePath = GetArchivePath(item);
        var metadataPath = archivePath + ".json";
        var moved = false;
        try
        {
            File.Move(downloadedPath, archivePath, overwrite: true);
            moved = true;
            var entry = new DownloadCacheEntry(
                item.Id, item.Name, item.Version, Path.GetFileName(archivePath),
                new FileInfo(archivePath).Length, DateTimeOffset.UtcNow);
            await AtomicFile.WriteAllTextAsync(
                metadataPath, JsonSerializer.Serialize(entry, JsonOptions), cancellationToken);
            PruneOtherVersions(item.Id, archivePath);
            PruneExpired();
        }
        catch
        {
            if (moved) TryDeleteFile(archivePath);
            TryDeleteFile(metadataPath);
            throw;
        }
    }

    /// <summary>
    /// Returns the cached archive only when it represents the exact version proposed by
    /// the feed and its MD5 still matches. A corrupt or expired entry is discarded so
    /// the caller downloads a fresh copy.
    /// </summary>
    public string? TryGetUsableArchive(FeedItem item)
    {
        var archivePath = GetArchivePath(item);
        var metadataPath = archivePath + ".json";
        if (!File.Exists(archivePath) || !File.Exists(metadataPath)) return null;
        try
        {
            var entry = JsonSerializer.Deserialize<DownloadCacheEntry>(
                File.ReadAllText(metadataPath), JsonOptions);
            if (entry is null ||
                entry.PluginId != item.Id ||
                !string.Equals(entry.Version, item.Version, StringComparison.OrdinalIgnoreCase))
                return null;
            if (entry.CachedAtUtc < DateTimeOffset.UtcNow - Retention)
            {
                TryDeleteFile(archivePath);
                TryDeleteFile(metadataPath);
                return null;
            }
            if (!string.IsNullOrWhiteSpace(item.Md5))
            {
                using var stream = File.OpenRead(archivePath);
                var hash = Convert.ToHexString(MD5.HashData(stream)).ToLowerInvariant();
                if (!hash.Equals(item.Md5.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteFile(archivePath);
                    TryDeleteFile(metadataPath);
                    return null;
                }
            }
            return archivePath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public DownloadCachePurgeResult PurgeAll()
    {
        if (!Directory.Exists(_directory)) return new DownloadCachePurgeResult(0, 0);
        var removed = 0;
        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(_directory).ToList())
        {
            try
            {
                var length = new FileInfo(file).Length;
                File.Delete(file);
                removed++;
                bytes += length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Keep removing the other cached files; the remaining one stays listed.
            }
        }
        return new DownloadCachePurgeResult(removed, bytes);
    }

    public bool DeleteEntry(string archiveFileName)
    {
        if (string.IsNullOrWhiteSpace(archiveFileName) ||
            !string.Equals(archiveFileName, Path.GetFileName(archiveFileName), StringComparison.Ordinal) ||
            !archiveFileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return false;
        var archivePath = Path.Combine(_directory, archiveFileName);
        var metadataPath = archivePath + ".json";
        if (!File.Exists(archivePath) || !File.Exists(metadataPath)) return false;
        try
        {
            File.Delete(archivePath);
            File.Delete(metadataPath);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppException("backup.delete_failed", innerException: ex);
        }
    }

    public int PruneExpired(DateTimeOffset? now = null)
    {
        if (!Directory.Exists(_directory)) return 0;
        var cutoff = (now ?? DateTimeOffset.UtcNow) - Retention;
        var removed = 0;
        foreach (var archive in Directory.EnumerateFiles(_directory, "*.zip").ToList())
        {
            try
            {
                var metadataPath = archive + ".json";
                if (!File.Exists(metadataPath)) continue;
                var entry = JsonSerializer.Deserialize<DownloadCacheEntry>(
                    File.ReadAllText(metadataPath), JsonOptions);
                if (entry is null || entry.CachedAtUtc > cutoff) continue;
                File.Delete(archive);
                File.Delete(metadataPath);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Leave an unreadable or locked entry for a later cleanup.
            }
        }
        return removed;
    }

    private void PruneOtherVersions(int pluginId, string currentArchive)
    {
        var prefix = $"{pluginId}-";
        var others = Directory.EnumerateFiles(_directory, "*.zip", SearchOption.TopDirectoryOnly)
            .Where(file => !string.Equals(file, currentArchive, StringComparison.OrdinalIgnoreCase) &&
                           Path.GetFileName(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // Official LOTRO Interface plugins can be downloaded again from the site's
        // archive list. GitHub and manually added plugins need their previous ZIPs
        // retained locally: keep the two most recent earlier versions.
        var keep = pluginId >= 1_000_000_000
            ? others.OrderByDescending(ReadCachedAt).Take(2).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var archive in others)
        {
            if (keep.Contains(archive)) continue;
            TryDeleteFile(archive);
            TryDeleteFile(archive + ".json");
        }
    }

    private static DateTimeOffset ReadCachedAt(string archivePath)
    {
        try
        {
            var metadata = Path.Combine(Path.GetDirectoryName(archivePath)!, Path.GetFileNameWithoutExtension(archivePath) + ".zip.json");
            if (!File.Exists(metadata)) return DateTimeOffset.MinValue;
            var entry = JsonSerializer.Deserialize<DownloadCacheEntry>(File.ReadAllText(metadata), JsonOptions);
            return entry?.CachedAtUtc ?? DateTimeOffset.MinValue;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return DateTimeOffset.MinValue;
        }
    }

    private string GetArchivePath(FeedItem item) =>
        Path.Combine(_directory, $"{item.Id}-{SanitizeVersion(item.Version)}.zip");

    private static string SanitizeVersion(string? version)
    {
        var raw = (version ?? "").Trim();
        var chars = raw.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray();
        var result = new string(chars).Trim('_');
        if (result.Length == 0) result = "unknown";
        return result.Length > 80 ? result[..80] : result;
    }

    private static void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
