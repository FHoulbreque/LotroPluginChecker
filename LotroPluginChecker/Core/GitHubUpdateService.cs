using System.Net;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed record UpdateCheckResult(
    string Status,
    string CurrentVersion,
    string? LatestVersion,
    string? TagName,
    string? ReleaseName,
    string? ReleaseUrl,
    string? DownloadUrl,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CheckedAt,
    string? ErrorCode = null,
    string? ErrorMessage = null);

/// <summary>
/// Checks the public GitHub releases of the project. It never downloads or runs an update:
/// it only reports whether a newer release exists and where the user can get it.
/// The unauthenticated GitHub API allows 60 requests per hour and IP; successful answers
/// are cached for a day to stay far below that limit.
/// </summary>
public sealed class GitHubUpdateService : IDisposable
{
    public const string RepositoryUrl = "https://github.com/FHoulbreque/LotroPluginChecker";
    public const string ReleasesApi = "https://api.github.com/repos/FHoulbreque/LotroPluginChecker/releases?per_page=30";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly HttpClient _http;
    private readonly bool _ownsHandler;
    private readonly HttpMessageHandler _handler;
    private readonly string _apiUrl;
    private readonly string _cacheFile;
    private readonly TimeSpan _cacheDuration;

    public GitHubUpdateService(
        string cacheFile,
        HttpMessageHandler? handler = null,
        string? apiUrl = null,
        TimeSpan? cacheDuration = null)
    {
        _ownsHandler = handler is null;
        _handler = handler ?? new HttpClientHandler();
        _http = new HttpClient(_handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LotroPluginChecker (+https://github.com/FHoulbreque/LotroPluginChecker)");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _apiUrl = apiUrl ?? ReleasesApi;
        _cacheFile = cacheFile;
        _cacheDuration = cacheDuration ?? TimeSpan.FromHours(24);
    }

    public async Task<UpdateCheckResult?> LoadCachedAsync(string currentVersion, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_cacheFile)) return null;
            var cached = JsonSerializer.Deserialize<UpdateCheckResult>(
                await File.ReadAllTextAsync(_cacheFile, cancellationToken), JsonOptions);
            return cached is not null &&
                   cached.Status != "error" &&
                   string.Equals(cached.CurrentVersion, currentVersion, StringComparison.OrdinalIgnoreCase)
                ? cached
                : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<UpdateCheckResult> CheckAsync(
        string currentVersion,
        bool force = false,
        CancellationToken cancellationToken = default)
    {
        if (!force)
        {
            var cached = await LoadCachedAsync(currentVersion, cancellationToken);
            if (cached is not null && DateTimeOffset.UtcNow - cached.CheckedAt < _cacheDuration)
                return cached;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _apiUrl);
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var checkedAt = DateTimeOffset.UtcNow;
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return await SaveAsync(new UpdateCheckResult(
                    "noReleases", currentVersion, null, null, null, null, $"{RepositoryUrl}/releases", null, checkedAt));
            }
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                return Error(currentVersion, "update.rate_limited", checkedAt, "GitHub API rate limit or access restriction.");
            }
            if (!response.IsSuccessStatusCode)
            {
                return Error(currentVersion, "update.http_error", checkedAt, $"GitHub returned HTTP {(int)response.StatusCode}.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
                return Error(currentVersion, "update.invalid_response", checkedAt, "GitHub releases response is not an array.");

            var currentIsPrerelease = IsPrereleaseVersion(currentVersion);
            (string Version, string Tag, JsonElement Release)? best = null;
            var publishedCount = 0;
            foreach (var release in root.EnumerateArray())
            {
                if (release.ValueKind != JsonValueKind.Object || GetBool(release, "draft")) continue;
                publishedCount++;
                var tag = GetString(release, "tag_name").Trim();
                var candidateVersion = tag.Length > 0 && (tag[0] == 'v' || tag[0] == 'V') ? tag[1..] : tag;
                if (string.IsNullOrWhiteSpace(candidateVersion)) continue;
                // Stable users only get stable releases. Beta users may receive a newer beta
                // or the final stable release that supersedes their beta.
                if (!currentIsPrerelease && IsPrereleaseVersion(candidateVersion)) continue;
                var relation = VersionComparer.CompareRemoteToInstalled(candidateVersion, currentVersion);
                if (relation == VersionRelation.Unknown) continue;
                if (relation != VersionRelation.RemoteNewer) continue;
                if (best is null ||
                    VersionComparer.CompareRemoteToInstalled(candidateVersion, best.Value.Version) == VersionRelation.RemoteNewer)
                    best = (candidateVersion, tag, release.Clone());
            }

            if (publishedCount == 0)
            {
                return await SaveAsync(new UpdateCheckResult(
                    "noReleases", currentVersion, null, null, null, null, $"{RepositoryUrl}/releases", null, checkedAt));
            }
            if (best is null)
            {
                return await SaveAsync(new UpdateCheckResult(
                    "upToDate", currentVersion, null, null, null, $"{RepositoryUrl}/releases", $"{RepositoryUrl}/releases", null, checkedAt));
            }

            var selected = best.Value.Release;
            var htmlUrl = GetString(selected, "html_url");
            if (!Uri.TryCreate(htmlUrl, UriKind.Absolute, out var releaseUri) ||
                releaseUri.Scheme != Uri.UriSchemeHttps)
                htmlUrl = $"{RepositoryUrl}/releases";
            var assetUrl = FindDownloadAsset(selected);
            DateTimeOffset? publishedAt = null;
            var rawPublished = GetString(selected, "published_at");
            if (DateTimeOffset.TryParse(rawPublished, out var parsed)) publishedAt = parsed;
            var result = new UpdateCheckResult(
                "available",
                currentVersion,
                best.Value.Version,
                best.Value.Tag,
                GetString(selected, "name"),
                htmlUrl,
                string.IsNullOrWhiteSpace(assetUrl) ? htmlUrl : assetUrl,
                publishedAt,
                checkedAt);
            return await SaveAsync(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException ex)
        {
            return Error(currentVersion, "update.invalid_response", DateTimeOffset.UtcNow, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            var code = ex is TaskCanceledException ? "update.timeout" : "update.network";
            return Error(currentVersion, code, DateTimeOffset.UtcNow, ex.Message);
        }
    }

    private async Task<UpdateCheckResult> SaveAsync(UpdateCheckResult result)
    {
        try
        {
            await AtomicFile.WriteAllTextAsync(_cacheFile, JsonSerializer.Serialize(result, JsonOptions));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only cache must not hide a successful update check.
        }
        return result;
    }

    private static UpdateCheckResult Error(string currentVersion, string code, DateTimeOffset checkedAt, string message) =>
        new("error", currentVersion, null, null, null, $"{RepositoryUrl}/releases", null, null, checkedAt, code, message);

    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static bool GetBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static bool IsPrereleaseVersion(string version)
    {
        var withoutBuildMetadata = version.Split('+')[0];
        return withoutBuildMetadata.Contains('-');
    }

    private static string FindDownloadAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return "";
        var candidates = new List<(string Name, string Url, int Priority)>();
        foreach (var asset in assets.EnumerateArray())
        {
            var name = GetString(asset, "name");
            var url = GetString(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name) || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps) continue;
            int priority;
            if (name.StartsWith("LotroPluginChecker-Setup-", StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) priority = 0;
            else if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                     name.Contains("Setup", StringComparison.OrdinalIgnoreCase)) priority = 1;
            else if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) priority = 2;
            else continue;
            candidates.Add((name, url, priority));
        }
        return candidates.OrderBy(c => c.Priority).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => c.Url).FirstOrDefault() ?? "";
    }

    public void Dispose()
    {
        _http.Dispose();
        if (_ownsHandler) _handler.Dispose();
    }
}
