namespace LotroPluginChecker.Core;

public sealed record FeedItem
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string Author { get; init; } = "";
    public string Version { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public string FileName { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public string InfoUrl { get; init; } = "";
    public long SizeBytes { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public int Downloads { get; init; }
    public string Md5 { get; init; } = "";
}

public sealed record PluginVersionChoice(
    string Version,
    string DownloadUrl,
    string SizeText,
    string DateText);

public sealed record FeedSnapshot(
    string SourceUrl,
    DateTimeOffset FetchedAt,
    IReadOnlyList<FeedItem> Items);

public sealed record FeedParseResult(
    IReadOnlyList<FeedItem> Items,
    IReadOnlyList<string> Warnings);

public sealed record FeedFetchResult(
    string Xml,
    string SourceUrl,
    string FinalUri,
    string UserAgent,
    IReadOnlyList<BrowserCookie> Cookies,
    int CookieCount,
    int PartitionedCookieCount,
    int CdpCookieCount,
    int CookieManagerCookieCount);

public sealed record BrowserSession(string UserAgent, CookieJar Cookies);

public sealed class AppSettings
{
    public string PluginDirectory { get; set; } = "";
    public string FeedUrl { get; set; } = AppSettings.DefaultFeedUrl;
    public string Language { get; set; } = "";
    public string Theme { get; set; } = "system";
    public bool AutoRefreshFeed { get; set; } = true;
    public int AutoRefreshMinutes { get; set; } = DefaultAutoRefreshMinutes;
    public string LauncherMode { get; set; } = "";
    public string LauncherPath { get; set; } = "";
    public string LauncherArguments { get; set; } = "";
    public string LauncherSteamAppId { get; set; } = "";
    public bool CloseAfterLaunch { get; set; }

    public const string DefaultFeedUrl = "https://api.lotrointerface.com/fav/plugincompendium.xml";
    public const int DefaultAutoRefreshMinutes = 30;

    public AppSettings Copy() => new()
    {
        PluginDirectory = PluginDirectory,
        FeedUrl = FeedUrl,
        Language = Language,
        Theme = Theme,
        AutoRefreshFeed = AutoRefreshFeed,
        AutoRefreshMinutes = AutoRefreshMinutes,
        LauncherMode = LauncherMode,
        LauncherPath = LauncherPath,
        LauncherArguments = LauncherArguments,
        LauncherSteamAppId = LauncherSteamAppId,
        CloseAfterLaunch = CloseAfterLaunch,
    };
}

public sealed record SettingsLoadResult(AppSettings Settings, bool ResetFromCorruptFile, string? BackupPath);

public sealed record PluginDirectoryCandidate(string Path, string Reason, bool Exists);

public enum CatalogStatus
{
    NotInstalled,
    UpToDate,
    UpdateAvailable,
    LocalNewer,
    Different,
}

public sealed record CatalogEntryState(
    FeedItem Item,
    CatalogStatus Status,
    InstalledPluginInfo? PrimaryInstallation,
    IReadOnlyList<InstalledPluginInfo> Installations,
    bool ManagedByApp);

public enum OperationOutcome
{
    Installed,
    Updated,
    UpToDate,
    Skipped,
    Failed,
}

public sealed record InstallResult(
    int PluginId,
    string Name,
    OperationOutcome Outcome,
    string MessageCode,
    string? Detail,
    bool IsDependency,
    int FilesWritten);

public sealed record InstallSummary(IReadOnlyList<InstallResult> Results)
{
    public int InstalledCount => Results.Count(r => r.Outcome == OperationOutcome.Installed);
    public int UpdatedCount => Results.Count(r => r.Outcome == OperationOutcome.Updated);
    public int FailedCount => Results.Count(r => r.Outcome == OperationOutcome.Failed && r.MessageCode != "download.pending_validation");
    public int PendingCount => Results.Count(r => r.MessageCode == "download.pending_validation");
    public int SkippedCount => Results.Count(r => r.Outcome is OperationOutcome.UpToDate or OperationOutcome.Skipped);
}

public sealed record InstallProgress(
    string Stage,
    int PluginId,
    string Name,
    int ItemIndex,
    int ItemCount,
    double Fraction,
    long BytesReceived,
    long BytesTotal,
    bool IsDependency,
    string? Code,
    int FilesCompleted = 0,
    int FilesTotal = 0,
    string CurrentFile = "");

public sealed record UninstallResult(
    int PluginId,
    string Name,
    int FilesRemoved);
