using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;

namespace LotroPluginChecker.Core;

public static partial class SettingsValidator
{
    public static readonly string[] SupportedLanguages = { "fr", "en", "de", "es", "it" };

    public static AppSettings NormalizeAndValidate(AppSettings input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var pluginDirectory = input.PluginDirectory?.Trim() ?? "";
        pluginDirectory = Environment.ExpandEnvironmentVariables(pluginDirectory);
        if (string.IsNullOrWhiteSpace(pluginDirectory))
            throw new AppException("settings.directory_required");
        if (!Path.IsPathFullyQualified(pluginDirectory))
            throw new AppException("settings.directory_not_absolute", new { value = pluginDirectory });
        pluginDirectory = Path.GetFullPath(pluginDirectory);
        if (File.Exists(pluginDirectory))
            throw new AppException("settings.directory_is_file", new { path = pluginDirectory });
        var root = Path.GetPathRoot(pluginDirectory);
        if (!string.IsNullOrEmpty(root) && string.Equals(
                Path.TrimEndingDirectorySeparator(pluginDirectory),
                Path.TrimEndingDirectorySeparator(root),
                StringComparison.OrdinalIgnoreCase))
            throw new AppException("settings.directory_must_not_be_root");

        var feedUrl = input.FeedUrl?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(feedUrl))
            throw new AppException("settings.feed_url_required");
        if (feedUrl.Length > 4096 || !Uri.TryCreate(feedUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new AppException("settings.feed_url_invalid");
        if (!string.IsNullOrEmpty(uri.UserInfo))
            throw new AppException("settings.feed_url_has_credentials");
        feedUrl = uri.AbsoluteUri;

        var language = (input.Language ?? "").Trim().ToLowerInvariant();
        if (!IsSupportedLanguage(language))
            language = DetectDefaultLanguage();
        var theme = (input.Theme ?? "").Trim().ToLowerInvariant();
        if (theme is not ("system" or "light" or "dark"))
            theme = "system";
        var autoRefreshMinutes = input.AutoRefreshMinutes is 15 or 30 or 60 or 120 or 240
            ? input.AutoRefreshMinutes
            : AppSettings.DefaultAutoRefreshMinutes;
        var launcherMode = (input.LauncherMode ?? "").Trim().ToLowerInvariant();
        if (launcherMode is not ("official" or "onelauncher" or "steam" or "custom"))
            launcherMode = "";
        var launcherPath = (input.LauncherPath ?? "").Trim().Trim('"');
        var launcherArguments = (input.LauncherArguments ?? "").Trim();
        var launcherSteamAppId = (input.LauncherSteamAppId ?? "").Trim();

        return new AppSettings
        {
            PluginDirectory = pluginDirectory,
            FeedUrl = feedUrl,
            Language = language,
            Theme = theme,
            AutoRefreshFeed = input.AutoRefreshFeed,
            AutoRefreshMinutes = autoRefreshMinutes,
            LauncherMode = launcherMode,
            LauncherPath = launcherPath,
            LauncherArguments = launcherArguments,
            LauncherSteamAppId = launcherSteamAppId,
            CloseAfterLaunch = input.CloseAfterLaunch,
        };
    }

    public static bool IsSupportedLanguage(string? language) =>
        !string.IsNullOrWhiteSpace(language) &&
        SupportedLanguages.Contains(language.Trim().ToLowerInvariant(), StringComparer.Ordinal);

    public static string DetectDefaultLanguage() => DetectDefaultLanguage(CultureInfo.CurrentUICulture);

    /// <summary>
    /// Picks the system UI language when it is supported; every other language falls back
    /// to English. An explicit saved choice is handled separately in NormalizeAndValidate.
    /// </summary>
    public static string DetectDefaultLanguage(CultureInfo uiCulture)
    {
        var name = uiCulture.TwoLetterISOLanguageName.ToLowerInvariant();
        return IsSupportedLanguage(name) ? name : "en";
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _file;

    public SettingsStore(string file)
    {
        _file = file;
    }

    public async Task<SettingsLoadResult> LoadAsync(string defaultPluginDirectory, CancellationToken cancellationToken = default)
    {
        var defaults = new AppSettings
        {
            PluginDirectory = defaultPluginDirectory,
            FeedUrl = AppSettings.DefaultFeedUrl,
            Language = SettingsValidator.DetectDefaultLanguage(),
            Theme = "system",
        };

        if (!File.Exists(_file))
            return new SettingsLoadResult(defaults, false, null);

        try
        {
            await using var stream = File.OpenRead(_file);
            var loaded = await JsonSerializer.DeserializeAsync<AppSettings>(stream, JsonOptions, cancellationToken);
            if (loaded is null)
                throw new JsonException("Empty settings file.");
            if (string.IsNullOrWhiteSpace(loaded.PluginDirectory))
                loaded.PluginDirectory = defaultPluginDirectory;
            if (string.IsNullOrWhiteSpace(loaded.FeedUrl))
                loaded.FeedUrl = AppSettings.DefaultFeedUrl;
            if (string.IsNullOrWhiteSpace(loaded.Language))
                loaded.Language = SettingsValidator.DetectDefaultLanguage();
            return new SettingsLoadResult(loaded, false, null);
        }
        catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
        {
            var backup = Path.Combine(
                Path.GetDirectoryName(_file)!,
                $"settings.corrupt-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
            try { File.Copy(_file, backup, overwrite: true); }
            catch (IOException) { backup = null!; }
            return new SettingsLoadResult(defaults, true, backup);
        }
    }

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAllTextAsync(_file, JsonSerializer.Serialize(settings, JsonOptions), cancellationToken);
}
