using System.IO.Enumeration;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed class CustomPluginSource
{
    public int Id { get; set; }
    public string Repository { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string AssetPattern { get; set; } = "";
    public bool IncludePrereleases { get; set; }
    public string SelectedTag { get; set; } = "";
    public DateTimeOffset AddedAtUtc { get; set; }
}

public sealed class CustomCatalogFile
{
    public int SchemaVersion { get; set; } = 1;
    public List<CustomPluginSource> Plugins { get; set; } = new();
}

public sealed record CustomReleaseInfo(
    int PluginId,
    string Repository,
    string Tag,
    string Version,
    string ReleaseName,
    string ReleaseUrl,
    string AssetName,
    string AssetUrl,
    long AssetSizeBytes,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CheckedAtUtc,
    string? ErrorCode = null,
    string? ErrorMessage = null);

public sealed record CustomPluginView(
    int Id,
    string Repository,
    string CustomName,
    string DisplayName,
    string AssetPattern,
    bool IncludePrereleases,
    string Status,
    string? InstalledVersion,
    string? LatestVersion,
    string? ReleaseTag,
    string? ReleaseUrl,
    string? ReleaseName,
    string? AssetName,
    long? AssetSizeBytes,
    DateTimeOffset? CheckedAtUtc,
    string? ErrorCode,
    string? ErrorMessage,
    bool ManagedByApp,
    int? ConflictPluginId = null,
    string? ConflictName = null,
    string? ConflictInfoUrl = null,
    bool ConflictInstalled = false,
    bool ConflictBothInstalled = false,
    string SelectedTag = "");

public sealed record CustomImportResult(int Added, int Skipped, int Invalid, IReadOnlyList<int> AddedIds);
public sealed record CustomReleaseChoice(string Tag, string Version, string Name, bool IsPrerelease, DateTimeOffset? PublishedAt, string AssetName, long AssetSizeBytes);

public sealed class CustomCatalogService : IDisposable
{
    private const int IdBase = 1_000_000_000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _catalogFile;
    private readonly string _cacheFile;
    private readonly HttpClient _http;
    private readonly HttpMessageHandler? _handler;

    public CustomCatalogService(string catalogFile, string cacheFile, HttpMessageHandler? handler = null)
    {
        _catalogFile = catalogFile;
        _cacheFile = cacheFile;
        _handler = handler;
        _http = new HttpClient(handler ?? new HttpClientHandler(), disposeHandler: false) { Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LotroPluginChecker");
        _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
    }

    public CustomCatalogFile LoadCatalog()
    {
        if (!File.Exists(_catalogFile)) return new CustomCatalogFile();
        try
        {
            var file = JsonSerializer.Deserialize<CustomCatalogFile>(File.ReadAllText(_catalogFile), JsonOptions);
            if (file is null || file.SchemaVersion != 1) return new CustomCatalogFile();
            file.Plugins ??= new();
            foreach (var source in file.Plugins)
            {
                source.Repository = NormalizeRepository(source.Repository);
                source.DisplayName = (source.DisplayName ?? "").Trim();
                source.AssetPattern = (source.AssetPattern ?? "").Trim();
                if (source.Id < IdBase) source.Id = MakeId(source.Repository);
            }
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or AppException)
        {
            return new CustomCatalogFile();
        }
    }

    public Dictionary<int, CustomReleaseInfo> LoadCache()
    {
        if (!File.Exists(_cacheFile)) return new();
        try
        {
            return JsonSerializer.Deserialize<Dictionary<int, CustomReleaseInfo>>(File.ReadAllText(_cacheFile), JsonOptions) ?? new();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    public IReadOnlyList<CustomPluginView> GetViews(IReadOnlyDictionary<int, InstallManifest> manifests)
    {
        var catalog = LoadCatalog();
        var cache = LoadCache();
        var result = new List<CustomPluginView>();
        foreach (var source in catalog.Plugins.OrderBy(p => EffectiveName(p), StringComparer.CurrentCultureIgnoreCase))
        {
            cache.TryGetValue(source.Id, out var release);
            manifests.TryGetValue(source.Id, out var manifest);
            var installed = manifest?.Version;
            var latest = release?.Version;
            var status = "unavailable";
            if (!string.IsNullOrWhiteSpace(latest))
            {
                if (string.IsNullOrWhiteSpace(installed)) status = "notInstalled";
                else status = VersionComparer.CompareRemoteToInstalled(latest, installed) switch
                {
                    VersionRelation.RemoteNewer => "updateAvailable",
                    VersionRelation.Equal => "upToDate",
                    VersionRelation.RemoteOlder => "localNewer",
                    _ => "different",
                };
            }
            result.Add(new CustomPluginView(
                source.Id, source.Repository, source.DisplayName, EffectiveName(source), source.AssetPattern, source.IncludePrereleases,
                status, installed, latest, release?.Tag, release?.ReleaseUrl, release?.ReleaseName,
                release?.AssetName, release?.AssetSizeBytes, release?.CheckedAtUtc,
                release?.ErrorCode, release?.ErrorMessage, manifest is not null, SelectedTag: source.SelectedTag));
        }
        return result;
    }

    public async Task<CustomPluginSource> AddSourceAsync(
        string repositoryOrUrl, string? displayName, string? assetPattern, bool includePrereleases, string? selectedTag = null,
        CancellationToken cancellationToken = default)
    {
        var repository = NormalizeRepository(repositoryOrUrl);
        var catalog = LoadCatalog();
        if (catalog.Plugins.Any(p => p.Repository.Equals(repository, StringComparison.OrdinalIgnoreCase)))
            throw new AppException("custom.already_exists", new { repository });
        var id = MakeUniqueId(repository, catalog.Plugins);
        var source = new CustomPluginSource
        {
            Id = id,
            Repository = repository,
            DisplayName = CleanText(displayName, 100),
            AssetPattern = CleanText(assetPattern, 200),
            IncludePrereleases = includePrereleases,
            SelectedTag = CleanText(selectedTag, 100),
            AddedAtUtc = DateTimeOffset.UtcNow,
        };
        catalog.Plugins.Add(source);
        await SaveCatalogAsync(catalog, cancellationToken);
        return source;
    }

    public async Task<CustomPluginSource> UpdateSourceAsync(
        int id, string? displayName, string? assetPattern, bool includePrereleases, string? selectedTag = null,
        CancellationToken cancellationToken = default)
    {
        var catalog = LoadCatalog();
        var source = catalog.Plugins.FirstOrDefault(p => p.Id == id)
            ?? throw new AppException("custom.not_found");
        source.DisplayName = CleanText(displayName, 100);
        source.AssetPattern = CleanText(assetPattern, 200);
        source.IncludePrereleases = includePrereleases;
        source.SelectedTag = CleanText(selectedTag, 100);
        await SaveCatalogAsync(catalog, cancellationToken);
        return source;
    }

    public async Task<bool> RemoveSourceAsync(int id, CancellationToken cancellationToken = default)
    {
        var catalog = LoadCatalog();
        var removed = catalog.Plugins.RemoveAll(p => p.Id == id) > 0;
        if (!removed) return false;
        await SaveCatalogAsync(catalog, cancellationToken);
        var cache = LoadCache();
        if (cache.Remove(id)) await SaveCacheAsync(cache, cancellationToken);
        return true;
    }

    public async Task<CustomReleaseInfo> RefreshPluginAsync(CustomPluginSource source, CancellationToken cancellationToken = default)
    {
        var cache = LoadCache();
        cache.TryGetValue(source.Id, out var previous);
        try
        {
            var uri = new Uri($"https://api.github.com/repos/{source.Repository}/releases?per_page=30");
            using var response = await _http.GetAsync(uri, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new AppException(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    ? "custom.github_rate_limit" : response.StatusCode == HttpStatusCode.NotFound
                        ? "custom.repository_not_found" : "custom.github_http", new { status = (int)response.StatusCode });
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new AppException("custom.github_invalid");
            foreach (var release in document.RootElement.EnumerateArray())
            {
                if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
                if (!source.IncludePrereleases && release.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) continue;
                var tag = GetString(release, "tag_name");
                if (!string.IsNullOrWhiteSpace(source.SelectedTag) &&
                    !string.Equals(tag, source.SelectedTag, StringComparison.OrdinalIgnoreCase)) continue;
                var version = tag.TrimStart('v', 'V');
                if (string.IsNullOrWhiteSpace(version)) continue;
                var assets = new List<(string Name, string Url, long Size)>();
                if (release.TryGetProperty("assets", out var assetArray) && assetArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assetArray.EnumerateArray())
                    {
                        var name = GetString(asset, "name");
                        var url = GetString(asset, "browser_download_url");
                        if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!Uri.TryCreate(url, UriKind.Absolute, out var assetUri) || assetUri.Scheme != Uri.UriSchemeHttps) continue;
                        if (!string.IsNullOrWhiteSpace(source.AssetPattern) &&
                            !FileSystemName.MatchesSimpleExpression(source.AssetPattern, name, ignoreCase: true)) continue;
                        asset.TryGetProperty("size", out var sizeElement);
                        var size = sizeElement.ValueKind == JsonValueKind.Number && sizeElement.TryGetInt64(out var bytes) ? bytes : 0;
                        assets.Add((name, url, size));
                    }
                }
                if (assets.Count == 0) continue;
                var chosen = assets[0];
                DateTimeOffset? published = DateTimeOffset.TryParse(GetString(release, "published_at"), out var parsed) ? parsed : null;
                var info = new CustomReleaseInfo(
                    source.Id, source.Repository, tag, version, GetString(release, "name"),
                    GetString(release, "html_url"), chosen.Name, chosen.Url, chosen.Size, published, DateTimeOffset.UtcNow);
                cache[source.Id] = info;
                await SaveCacheAsync(cache, cancellationToken);
                return info;
            }
            throw new AppException("custom.no_matching_release");
        }
        catch (Exception ex) when (ex is AppException or HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            var error = new CustomReleaseInfo(
                source.Id, source.Repository, previous?.Tag ?? "", previous?.Version ?? "", previous?.ReleaseName ?? "",
                previous?.ReleaseUrl ?? "", previous?.AssetName ?? "", previous?.AssetUrl ?? "", previous?.AssetSizeBytes ?? 0,
                previous?.PublishedAt, DateTimeOffset.UtcNow,
                ex is AppException app ? app.Code : ex is TaskCanceledException ? "custom.github_timeout" : "custom.github_unreachable",
                ex.Message);
            cache[source.Id] = error;
            try { await SaveCacheAsync(cache, CancellationToken.None); } catch (IOException) { }
            return error;
        }
    }

    public async Task<IReadOnlyList<CustomReleaseInfo>> RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<CustomReleaseInfo>();
        foreach (var source in LoadCatalog().Plugins)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await RefreshPluginAsync(source, cancellationToken));
        }
        return results;
    }

    public async Task<int> RefreshStaleAsync(TimeSpan minimumInterval, int maxAutomaticRequests, CancellationToken cancellationToken = default)
    {
        var sources = LoadCatalog().Plugins;
        if (sources.Count == 0) return 0;
        var cache = LoadCache();
        var cutoff = DateTimeOffset.UtcNow - minimumInterval;
        var due = sources.Where(s => !cache.TryGetValue(s.Id, out var release) || release.CheckedAtUtc <= cutoff).ToList();
        if (due.Count == 0 || due.Count > maxAutomaticRequests) return 0;
        foreach (var source in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await RefreshPluginAsync(source, cancellationToken);
        }
        return due.Count;
    }

    public async Task<IReadOnlyList<CustomReleaseChoice>> ListReleaseChoicesAsync(
        string repositoryOrUrl, string? assetPattern, CancellationToken cancellationToken = default)
    {
        var repository = NormalizeRepository(repositoryOrUrl);
        using var response = await _http.GetAsync(
            new Uri($"https://api.github.com/repos/{repository}/releases?per_page=30"), cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new AppException(response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                ? "custom.github_rate_limit" : response.StatusCode == HttpStatusCode.NotFound
                    ? "custom.repository_not_found" : "custom.github_http", new { status = (int)response.StatusCode });
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (document.RootElement.ValueKind != JsonValueKind.Array) throw new AppException("custom.github_invalid");
        var pattern = (assetPattern ?? "").Trim();
        var result = new List<CustomReleaseChoice>();
        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            var tag = GetString(release, "tag_name");
            var version = tag.TrimStart('v', 'V');
            if (string.IsNullOrWhiteSpace(version)) continue;
            var assetName = "";
            long assetSize = 0;
            if (release.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = GetString(asset, "name");
                    var url = GetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(name) || !name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                        !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) continue;
                    if (pattern.Length > 0 && !FileSystemName.MatchesSimpleExpression(pattern, name, ignoreCase: true)) continue;
                    assetName = name;
                    if (asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes)) assetSize = bytes;
                    break;
                }
            }
            if (assetName.Length == 0) continue;
            var isPre = release.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True;
            DateTimeOffset? published = DateTimeOffset.TryParse(GetString(release, "published_at"), out var parsed) ? parsed : null;
            result.Add(new CustomReleaseChoice(tag, version, GetString(release, "name"), isPre, published, assetName, assetSize));
        }
        return result;
    }

    public string ExportJson()
    {
        var export = new
        {
            schemaVersion = 1,
            plugins = LoadCatalog().Plugins.Select(p => new
            {
                repository = p.Repository,
                displayName = p.DisplayName,
                assetPattern = p.AssetPattern,
                includePrereleases = p.IncludePrereleases,
                selectedTag = p.SelectedTag,
            }).ToList(),
        };
        return JsonSerializer.Serialize(export, JsonOptions) + "\n";
    }

    public async Task<CustomImportResult> ImportJsonAsync(string json, CancellationToken cancellationToken = default)
    {
        CustomCatalogFile? imported;
        try { imported = JsonSerializer.Deserialize<CustomCatalogFile>(json, JsonOptions); }
        catch (JsonException) { throw new AppException("custom.import_invalid"); }
        if (imported is null || imported.SchemaVersion != 1) throw new AppException("custom.import_invalid");
        var catalog = LoadCatalog();
        int added = 0, skipped = 0, invalid = 0;
        var ids = new List<int>();
        foreach (var entry in imported.Plugins ?? new())
        {
            string repo;
            try { repo = NormalizeRepository(entry.Repository ?? ""); }
            catch (AppException) { invalid++; continue; }
            if (catalog.Plugins.Any(p => p.Repository.Equals(repo, StringComparison.OrdinalIgnoreCase)))
            {
                skipped++;
                continue;
            }
            var source = new CustomPluginSource
            {
                Id = MakeUniqueId(repo, catalog.Plugins), Repository = repo,
                DisplayName = CleanText(entry.DisplayName, 100), AssetPattern = CleanText(entry.AssetPattern, 200),
                IncludePrereleases = entry.IncludePrereleases, AddedAtUtc = DateTimeOffset.UtcNow,
                SelectedTag = CleanText(entry.SelectedTag, 100),
            };
            catalog.Plugins.Add(source);
            ids.Add(source.Id);
            added++;
        }
        if (added > 0) await SaveCatalogAsync(catalog, cancellationToken);
        return new CustomImportResult(added, skipped, invalid, ids);
    }

    public static string NormalizeRepository(string input)
    {
        var value = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(value)) throw new AppException("custom.invalid_repository");
        string path;
        if (value.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps ||
                !(uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
                  uri.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase)))
                throw new AppException("custom.invalid_repository");
            path = uri.AbsolutePath.Trim('/');
        }
        else path = value.Trim('/');
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !ValidPart(parts[0]))
            throw new AppException("custom.invalid_repository");
        var repository = parts[1];
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repository = repository[..^4];
        if (!ValidPart(repository)) throw new AppException("custom.invalid_repository");
        if (parts.Length > 2 &&
            !parts[2].Equals("releases", StringComparison.OrdinalIgnoreCase) &&
            !parts[2].Equals("release", StringComparison.OrdinalIgnoreCase))
            throw new AppException("custom.invalid_repository");
        return parts[0] + "/" + repository;
    }

    public static string EffectiveName(CustomPluginSource source)
    {
        if (!string.IsNullOrWhiteSpace(source.DisplayName)) return source.DisplayName.Trim();
        var slash = source.Repository.LastIndexOf('/');
        return slash >= 0 && slash < source.Repository.Length - 1 ? source.Repository[(slash + 1)..] : source.Repository;
    }

    public static string NameKey(string? value)
    {
        var normalized = (value ?? "").Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var c in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }

    private static bool ValidPart(string part) =>
        part.Length is > 0 and <= 100 && part is not "." and not ".." &&
        part.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');

    private static string CleanText(string? value, int max)
    {
        var result = (value ?? "").Trim();
        if (result.Length > max) throw new AppException("custom.text_too_long", new { max });
        return result;
    }

    private static int MakeId(string repository)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(repository.ToLowerInvariant()));
        uint value = BitConverter.ToUInt32(hash, 0);
        return IdBase + (int)(value % 1_000_000_000);
    }

    private static int MakeUniqueId(string repository, IEnumerable<CustomPluginSource> existing)
    {
        var used = existing.ToDictionary(p => p.Id, p => p.Repository);
        var id = MakeId(repository);
        while (used.TryGetValue(id, out var owner) && !owner.Equals(repository, StringComparison.OrdinalIgnoreCase))
            id = id >= 1_999_999_999 ? IdBase : id + 1;
        return id;
    }

    private async Task SaveCatalogAsync(CustomCatalogFile catalog, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_catalogFile)!);
        await AtomicFile.WriteAllTextAsync(_catalogFile, JsonSerializer.Serialize(catalog, JsonOptions), ct);
    }

    private async Task SaveCacheAsync(Dictionary<int, CustomReleaseInfo> cache, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_cacheFile)!);
        await AtomicFile.WriteAllTextAsync(_cacheFile, JsonSerializer.Serialize(cache, JsonOptions), ct);
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    public void Dispose()
    {
        _http.Dispose();
        _handler?.Dispose();
    }
}
