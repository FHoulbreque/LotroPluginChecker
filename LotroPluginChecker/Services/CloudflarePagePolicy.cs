namespace LotroPluginChecker.Services;

/// <summary>Snapshot of the page currently displayed in the helper WebView2.</summary>
internal sealed record PageProbe(
    string Href,
    string Title,
    string ReadyState,
    bool HasChallengeElement,
    bool HasXmlSource = false)
{
    /// <summary>The document has been parsed enough for its title and links to be available.</summary>
    public bool IsDomParsed => ReadyState is "interactive" or "complete";
}

/// <summary>
/// Distinguishes an actual Cloudflare challenge from an ordinary page that is simply slow.
/// Only a detected challenge may show the interactive verification overlay.
/// </summary>
internal static class CloudflarePagePolicy
{
    public static readonly TimeSpan InteractionDelay = TimeSpan.FromSeconds(7);
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    public static bool IsChallenge(PageProbe probe) =>
        probe.HasChallengeElement || IsChallengeTitle(probe.Title);

    public static bool ShouldRequestInteraction(
        PageProbe probe,
        TimeSpan elapsed,
        bool interactionAlreadyRequested) =>
        !interactionAlreadyRequested && elapsed >= InteractionDelay && IsChallenge(probe);

    /// <summary>
    /// A LOTRO Interface plugin page is usable as soon as its DOM is parsed ("interactive"),
    /// without waiting for every image, script or tracker to finish loading. The expected
    /// host/path check also ignores the previous page while a new navigation is committing.
    /// </summary>
    public static bool IsExpectedPluginPageReady(PageProbe probe, Uri expectedUri)
    {
        if (IsChallenge(probe) || !probe.IsDomParsed || string.IsNullOrWhiteSpace(probe.Title))
            return false;
        if (expectedUri.Scheme != Uri.UriSchemeHttp && expectedUri.Scheme != Uri.UriSchemeHttps)
            return false;
        if (!Uri.TryCreate(probe.Href, UriKind.Absolute, out var actualUri) ||
            (actualUri.Scheme != Uri.UriSchemeHttp && actualUri.Scheme != Uri.UriSchemeHttps))
            return false;
        return NormalizeHost(actualUri).Equals(NormalizeHost(expectedUri), StringComparison.OrdinalIgnoreCase) &&
               NormalizePath(actualUri).Equals(NormalizePath(expectedUri), StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsChallengeTitle(string? title)
    {
        var value = (title ?? "").ToLowerInvariant();
        return value.Contains("just a moment") || value.Contains("un instant") ||
               value.Contains("einen augenblick") || value.Contains("un momento") ||
               value.Contains("un attimo") || value.Contains("one moment") ||
               value.Contains("attention required") || value.Contains("checking your browser") ||
               value.Contains("verify you are human") || value.Contains("verifying you are human");
    }

    private static string NormalizeHost(Uri uri) =>
        uri.IdnHost.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.IdnHost[4..] : uri.IdnHost;

    private static string NormalizePath(Uri uri) => uri.AbsolutePath.TrimEnd('/');
}
