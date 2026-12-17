using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LotroPluginChecker.Core;

public sealed record BrowserCookie(
    string Name,
    string Value,
    string Domain,
    string Path,
    bool Secure,
    bool HttpOnly,
    bool Session,
    DateTimeOffset? ExpiresUtc,
    bool Partitioned,
    string PartitionKey = "");

/// <summary>
/// A small RFC 6265-style cookie jar used only to replay the WebView2 session to the
/// downloader. Cookies are never written to disk by this class. Partitioned (CHIPS)
/// cookies retrieved through CDP are kept and matched just like ordinary cookies.
/// </summary>
public sealed class CookieJar
{
    private static readonly Regex TokenRegex = new(@"^[!#$%&'*+\-.^_`|~0-9A-Za-z]+$", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private readonly IReadOnlyList<BrowserCookie> _cookies;

    public CookieJar(IEnumerable<BrowserCookie> cookies)
    {
        _cookies = cookies.ToList();
    }

    public static CookieJar Empty { get; } = new(Array.Empty<BrowserCookie>());

    public IReadOnlyList<BrowserCookie> Cookies => _cookies;

    public static CookieJar FromCdpJson(string json)
    {
        var result = new List<BrowserCookie>();
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("cookies", out var cookies) ||
                cookies.ValueKind != JsonValueKind.Array)
                return Empty;

            foreach (var element in cookies.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) continue;
                var name = GetString(element, "name");
                var value = GetString(element, "value");
                var domain = GetString(element, "domain");
                if (!IsSafeCookiePart(name, isName: true) || !IsSafeCookiePart(value, isName: false) ||
                    string.IsNullOrWhiteSpace(domain))
                    continue;

                var path = GetString(element, "path");
                if (string.IsNullOrEmpty(path)) path = "/";
                var session = element.TryGetProperty("session", out var sessionElement) &&
                              sessionElement.ValueKind == JsonValueKind.True;
                var expires = -1d;
                if (element.TryGetProperty("expires", out var expiresElement) &&
                    expiresElement.ValueKind == JsonValueKind.Number)
                    expiresElement.TryGetDouble(out expires);
                DateTimeOffset? expiresUtc = null;
                if (!session && expires > 0 && expires < 253402300799)
                {
                    try { expiresUtc = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(expires * 1000)); }
                    catch (ArgumentOutOfRangeException) { expiresUtc = null; }
                }

                var partitioned = false;
                var partitionKey = "";
                if (element.TryGetProperty("partitionKey", out var partition) &&
                    partition.ValueKind == JsonValueKind.Object)
                {
                    partitioned = true;
                    partitionKey = GetString(partition, "topLevelSite");
                }

                result.Add(new BrowserCookie(
                    name,
                    value,
                    domain,
                    path,
                    GetBool(element, "secure"),
                    GetBool(element, "httpOnly"),
                    session,
                    expiresUtc,
                    partitioned,
                    partitionKey));
            }
        }
        catch (JsonException)
        {
            return Empty;
        }
        return new CookieJar(result);
    }

    /// <summary>
    /// Merges cookies obtained with CookieManager.GetCookiesAsync. Those cookies do not
    /// carry CHIPS partition information, so the CDP list is kept as the primary source
    /// and the managed cookies only fill gaps.
    /// </summary>
    public CookieJar WithManagedCookies(IEnumerable<BrowserCookie> managedCookies)
    {
        var merged = _cookies.ToList();
        var keys = new HashSet<string>(merged.Select(Key), StringComparer.OrdinalIgnoreCase);
        var baseKeys = new HashSet<string>(merged.Select(BaseKey), StringComparer.OrdinalIgnoreCase);
        foreach (var cookie in managedCookies)
        {
            if (!IsSafeCookiePart(cookie.Name, isName: true) ||
                !IsSafeCookiePart(cookie.Value, isName: false) ||
                string.IsNullOrWhiteSpace(cookie.Domain)) continue;
            // CookieManager has no CHIPS partition information. If CDP already returned a
            // cookie with the same identity, its (more precise) partitioned version wins.
            if (baseKeys.Contains(BaseKey(cookie))) continue;
            if (keys.Add(Key(cookie)))
            {
                baseKeys.Add(BaseKey(cookie));
                merged.Add(cookie);
            }
        }
        return new CookieJar(merged);
    }

    public string GetCookieHeader(Uri uri, DateTimeOffset now)
    {
        if (!uri.IsAbsoluteUri || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return "";
        var host = uri.IdnHost;
        var path = string.IsNullOrEmpty(uri.AbsolutePath) ? "/" : uri.AbsolutePath;
        var secureTransport = uri.Scheme == Uri.UriSchemeHttps;

        var selected = new List<BrowserCookie>();
        foreach (var cookie in _cookies)
        {
            if (!DomainMatches(host, cookie.Domain)) continue;
            if (!PathMatches(path, cookie.Path)) continue;
            if (cookie.Secure && !secureTransport) continue;
            if (cookie.ExpiresUtc is { } expires && expires <= now) continue;
            if (!IsSafeCookiePart(cookie.Name, isName: true) || !IsSafeCookiePart(cookie.Value, isName: false)) continue;
            selected.Add(cookie);
        }

        selected.Sort((a, b) =>
        {
            var byPath = b.Path.Length.CompareTo(a.Path.Length);
            if (byPath != 0) return byPath;
            var byDomain = b.Domain.Length.CompareTo(a.Domain.Length);
            if (byDomain != 0) return byDomain;
            // Prefer a normal cookie over a partitioned variant when both have the same name.
            return a.Partitioned.CompareTo(b.Partitioned);
        });

        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var parts = new List<string>();
        foreach (var cookie in selected)
        {
            if (!seenNames.Add(cookie.Name)) continue;
            parts.Add($"{cookie.Name}={cookie.Value}");
        }
        return string.Join("; ", parts);
    }

    private static string Key(BrowserCookie cookie) =>
        $"{cookie.Name}\u001f{cookie.Domain}\u001f{cookie.Path}\u001f{(cookie.Partitioned ? cookie.PartitionKey : "")}";

    private static string BaseKey(BrowserCookie cookie) =>
        $"{cookie.Name}\u001f{cookie.Domain}\u001f{cookie.Path}";

    private static bool DomainMatches(string host, string cookieDomain)
    {
        var domain = cookieDomain.Trim().TrimStart('.');
        if (domain.Length == 0) return false;
        if (cookieDomain.StartsWith('.'))
            return host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                   host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
        return host.Equals(domain, StringComparison.OrdinalIgnoreCase);
    }

    private static bool PathMatches(string requestPath, string cookiePath)
    {
        if (string.IsNullOrEmpty(cookiePath)) cookiePath = "/";
        if (requestPath.Equals(cookiePath, StringComparison.Ordinal)) return true;
        if (!requestPath.StartsWith(cookiePath, StringComparison.Ordinal)) return false;
        return cookiePath.EndsWith('/') || (requestPath.Length > cookiePath.Length && requestPath[cookiePath.Length] == '/');
    }

    private static bool IsSafeCookiePart(string? value, bool isName)
    {
        if (value is null) return false;
        if (isName) return value.Length is > 0 and <= 256 && TokenRegex.IsMatch(value);
        if (value.Length > 16_384) return false;
        foreach (var ch in value)
        {
            if (ch < 0x20 || ch == 0x7f || ch == ';' || ch == ',') return false;
        }
        return true;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() ?? ""
            : "";

    private static bool GetBool(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.True;

    public CookieStats GetStats(DateTimeOffset now)
    {
        var active = 0;
        var expired = 0;
        foreach (var cookie in _cookies)
        {
            if (cookie.ExpiresUtc is { } expires && expires <= now) expired++;
            else active++;
        }
        return new CookieStats(active, expired, _cookies.Count(c => c.Partitioned));
    }

    public sealed record CookieStats(int Active, int Expired, int Partitioned);
}
