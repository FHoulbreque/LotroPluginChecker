namespace LotroPluginChecker.Core;

/// <summary>
/// All files written by the application live under one data directory. The environment
/// override makes portable/development runs possible; the fallback is useful when the
/// current process cannot write to LocalAppData.
/// </summary>
public sealed class AppPaths
{
    private AppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        SettingsFile = Path.Combine(dataDirectory, "settings.json");
        CacheDirectory = Path.Combine(dataDirectory, "Cache");
        FeedCacheFile = Path.Combine(CacheDirectory, "feed.xml");
        FeedCacheMetadataFile = Path.Combine(CacheDirectory, "feed.meta.json");
        DownloadsDirectory = Path.Combine(CacheDirectory, "Downloads");
        StagingDirectory = Path.Combine(CacheDirectory, "Staging");
        BackupsDirectory = Path.Combine(dataDirectory, "Backups");
        ProfileBackupsDirectory = Path.Combine(BackupsDirectory, "Profiles");
        RestoreStagingDirectory = Path.Combine(CacheDirectory, "RestoreStaging");
        ManifestsDirectory = Path.Combine(dataDirectory, "Manifests");
        WebView2ProfileDirectory = Path.Combine(dataDirectory, "WebView2");
        ActivityFile = Path.Combine(dataDirectory, "activity.json");
        UpdateCacheFile = Path.Combine(CacheDirectory, "update.json");
        CustomCatalogFile = Path.Combine(dataDirectory, "custom-catalog.json");
        CustomCatalogCacheFile = Path.Combine(CacheDirectory, "custom-catalog-cache.json");
        UpdateJournalFile = Path.Combine(dataDirectory, "update-journal.jsonl");
    }

    public string DataDirectory { get; }
    public string SettingsFile { get; }
    public string CacheDirectory { get; }
    public string FeedCacheFile { get; }
    public string FeedCacheMetadataFile { get; }
    public string DownloadsDirectory { get; }
    public string StagingDirectory { get; }
    public string BackupsDirectory { get; }
    public string ProfileBackupsDirectory { get; }
    public string RestoreStagingDirectory { get; }
    public string ManifestsDirectory { get; }
    public string WebView2ProfileDirectory { get; }
    public string ActivityFile { get; }
    public string UpdateCacheFile { get; }
    public string CustomCatalogFile { get; }
    public string CustomCatalogCacheFile { get; }
    public string UpdateJournalFile { get; }

    public static AppPaths Create(string? requestedDataDirectory = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(requestedDataDirectory))
            candidates.Add(requestedDataDirectory);
        var env = Environment.GetEnvironmentVariable("LOTROCHECKER_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(env))
            candidates.Add(env);

        // The portable archive contains this marker. It is truly portable: everything
        // stays in a data folder next to the executable. If that folder is not
        // writable, fail clearly instead of silently writing to AppData.
        var portable = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable.flag"));
        if (portable)
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "data"));

        if (!portable)
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
                candidates.Add(Path.Combine(local, "LotroPluginChecker"));
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "data"));
        }

        foreach (var raw in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var full = Path.GetFullPath(raw);
                Directory.CreateDirectory(full);
                var probe = Path.Combine(full, $".write-test-{Guid.NewGuid():N}");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                var paths = new AppPaths(full);
                paths.EnsureDirectories();
                return paths;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or ArgumentException or NotSupportedException)
            {
                // Try the next candidate. If every candidate fails, report a single clear error.
            }
        }

        throw new AppException(
            "paths.no_writable_data_directory",
            new { candidates },
            "No writable data directory is available.");
    }

    public void EnsureDirectories()
    {
        Directory.CreateDirectory(CacheDirectory);
        Directory.CreateDirectory(DownloadsDirectory);
        Directory.CreateDirectory(StagingDirectory);
        Directory.CreateDirectory(BackupsDirectory);
        Directory.CreateDirectory(ProfileBackupsDirectory);
        Directory.CreateDirectory(RestoreStagingDirectory);
        Directory.CreateDirectory(ManifestsDirectory);
        Directory.CreateDirectory(WebView2ProfileDirectory);
    }
}
