using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using LotroPluginChecker.Core;
using Microsoft.Web.WebView2.Core;

namespace LotroPluginChecker.Services;

/// <summary>
/// Fetches the compendium through a real WebView2 session. Cloudflare sees a normal
/// interactive browser, and the downloaded XML body is captured from the network response
/// (not from an HTTP client with a spoofed user agent). Cookies, including CHIPS-partitioned
/// ones returned by CDP Storage.getCookies, are then replayed to the ZIP downloader.
/// </summary>
public sealed class WebView2FeedClient
{
    private readonly CoreWebView2 _core;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Action<string>? _diagnostic;

    public WebView2FeedClient(CoreWebView2 core, Action<string>? diagnostic = null)
    {
        _core = core;
        _diagnostic = diagnostic;
    }

    /// <summary>Raised when Cloudflare has not completed automatically and the user should see the browser.</summary>
    public event Action? InteractionRequested;

    public async Task<FeedFetchResult> FetchAsync(Uri feedUri, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await FetchCoreAsync(feedUri, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<BrowserSession> GetSessionAsync(Uri feedUri, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (cookies, _, _) = await CollectCookiesAsync(feedUri, cancellationToken);
            var userAgent = await GetUserAgentAsync(cancellationToken);
            return new BrowserSession(userAgent, cookies);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Opens the plugin page on www.lotrointerface.com inside the WebView2 session before
    /// the HTTP download. The feed request alone only obtains cookies for
    /// api.lotrointerface.com; Cloudflare issues the cf_clearance cookie for
    /// www.lotrointerface.com when this page is loaded (possibly after a manual check).
    /// </summary>
    public async Task PrepareDownloadSessionAsync(FeedItem item, CancellationToken cancellationToken = default)
    {
        var infoUri = Uri.TryCreate(item.InfoUrl, UriKind.Absolute, out var provided) &&
                      (provided.Scheme == Uri.UriSchemeHttp || provided.Scheme == Uri.UriSchemeHttps)
            ? provided
            : new Uri($"https://www.lotrointerface.com/downloads/info{item.Id}");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _diagnostic?.Invoke($"preparing download session: {infoUri.Host}{infoUri.AbsolutePath}");
            _core.Navigate(infoUri.AbsoluteUri);
            var stopwatch = Stopwatch.StartNew();
            var interactionRaised = false;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var probe = await DownloadProbeAsync(cancellationToken);
                if (probe.Ready && !probe.Challenge && !string.IsNullOrWhiteSpace(probe.Title) && !IsChallengeTitle(probe.Title))
                    break;
                if (!interactionRaised && stopwatch.Elapsed > TimeSpan.FromSeconds(7))
                {
                    interactionRaised = true;
                    InteractionRequested?.Invoke();
                }
                if (stopwatch.Elapsed > TimeSpan.FromMinutes(2))
                    throw new AppException("download.cloudflare", new { status = 403, host = infoUri.Host });
                await Task.Delay(250, cancellationToken);
            }
            await Task.Delay(250, cancellationToken);
            _diagnostic?.Invoke($"download session page ready: {infoUri.Host}{infoUri.AbsolutePath}");
        }
        finally
        {
            _gate.Release();
        }
    }

    private sealed record DownloadProbe(string Href, string Title, bool Ready, bool Challenge);

    private static bool IsChallengeTitle(string title)
    {
        var value = title.ToLowerInvariant();
        return value.Contains("just a moment") || value.Contains("un instant") ||
               value.Contains("einen augenblick") || value.Contains("un momento") ||
               value.Contains("un attimo") || value.Contains("one moment") ||
               value.Contains("attention required") || value.Contains("checking your browser");
    }

    private async Task<DownloadProbe> DownloadProbeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var raw = await _core.ExecuteScriptAsync(
                "JSON.stringify({href:location.href,title:document.title||'',ready:document.readyState==='complete',challenge:!!document.querySelector('#challenge-form,#challenge-error-text,iframe[src*=\"challenges.cloudflare.com\"]')})");
            var json = JsonSerializer.Deserialize<string>(raw);
            using var document = JsonDocument.Parse(json ?? "{}");
            var root = document.RootElement;
            return new DownloadProbe(
                root.TryGetProperty("href", out var href) ? href.GetString() ?? "" : "",
                root.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
                root.TryGetProperty("ready", out var ready) && ready.ValueKind == JsonValueKind.True,
                root.TryGetProperty("challenge", out var challenge) && challenge.ValueKind == JsonValueKind.True);
        }
        catch (COMException)
        {
            return new DownloadProbe("", "", false, false);
        }
    }

    private async Task<FeedFetchResult> FetchCoreAsync(Uri feedUri, CancellationToken cancellationToken)
    {
        var rawTcs = new TaskCompletionSource<(string Xml, string FinalUri)>(TaskCreationOptions.RunContinuationsAsynchronously);

        async void OnResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
        {
            try
            {
                if (e.Response.StatusCode != 200) return;
                var contentType = e.Response.Headers.GetHeader("Content-Type") ?? "";
                if (!contentType.Contains("xml", StringComparison.OrdinalIgnoreCase) &&
                    !contentType.Contains("text/plain", StringComparison.OrdinalIgnoreCase))
                    return;
                var requestUri = e.Request.Uri;
                using var stream = await e.Response.GetContentAsync();
                if (stream is null) return;
                var bytes = await Task.Run(() =>
                {
                    using var memory = new MemoryStream();
                    stream.CopyTo(memory);
                    return memory.ToArray();
                }, cancellationToken);
                var xml = DecodeXml(bytes);
                if (xml.Contains("<Favorites", StringComparison.OrdinalIgnoreCase))
                    rawTcs.TrySetResult((xml, requestUri));
            }
            catch (Exception ex)
            {
                _diagnostic?.Invoke($"response capture: {ex.GetType().Name}: {ex.Message}");
            }
        }

        _core.WebResourceResponseReceived += OnResponse;
        using var registration = cancellationToken.Register(() =>
        {
            try { _core.Stop(); } catch (COMException) { }
        });
        try
        {
            _core.Navigate(feedUri.AbsoluteUri);
            var stopwatch = Stopwatch.StartNew();
            var interactionRaised = false;
            DateTime? viewerSeen = null;
            string? domXml = null;
            while (!rawTcs.Task.IsCompleted)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!interactionRaised && stopwatch.Elapsed > TimeSpan.FromSeconds(7))
                {
                    interactionRaised = true;
                    InteractionRequested?.Invoke();
                }

                var probe = await ProbeAsync(cancellationToken);
                if (probe.HasSource)
                {
                    viewerSeen ??= DateTime.UtcNow;
                    // Give the network capture a moment to deliver the original bytes first.
                    if (DateTime.UtcNow - viewerSeen.Value > TimeSpan.FromMilliseconds(900) && domXml is null)
                        domXml = await ExtractXmlFromViewerAsync(cancellationToken);
                    if (domXml is not null && rawTcs.Task.Wait(350, cancellationToken) is false)
                    {
                        _diagnostic?.Invoke("Using XML extracted from the Chromium viewer DOM.");
                        rawTcs.TrySetResult((domXml, probe.Href));
                    }
                }

                if (stopwatch.Elapsed > TimeSpan.FromMinutes(2))
                {
                    var details = new { title = probe.Title, href = probe.Href, interactive = interactionRaised };
                    if (interactionRaised)
                        throw new AppException("feed.interactive_timeout", details);
                    throw new AppException("feed.timeout", details);
                }
                await Task.WhenAny(rawTcs.Task, Task.Delay(300, cancellationToken));
            }

            var (xml, finalUri) = await rawTcs.Task;
            var parsed = FeedXmlParser.Parse(xml); // fail here, inside the fetch, on a Cloudflare HTML page
            if (parsed.Items.Count == 0) throw new AppException("feed.no_valid_items");
            var (cookies, cdpCount, managedCount) = await CollectCookiesAsync(feedUri, cancellationToken);
            var userAgent = await GetUserAgentAsync(cancellationToken);
            return new FeedFetchResult(
                xml,
                feedUri.AbsoluteUri,
                finalUri,
                userAgent,
                cookies.Cookies,
                cookies.Cookies.Count,
                cookies.Cookies.Count(c => c.Partitioned),
                cdpCount,
                managedCount);
        }
        finally
        {
            _core.WebResourceResponseReceived -= OnResponse;
        }
    }

    private async Task<(CookieJar Cookies, int CdpCount, int ManagedCount)> CollectCookiesAsync(
        Uri uri,
        CancellationToken cancellationToken)
    {
        var managed = new List<BrowserCookie>();
        try
        {
            var list = await _core.CookieManager.GetCookiesAsync(uri.AbsoluteUri);
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var cookie in list)
            {
                if (string.IsNullOrEmpty(cookie.Name)) continue;
                DateTimeOffset? expires = null;
                if (!cookie.IsSession && cookie.Expires != DateTime.MinValue)
                    expires = new DateTimeOffset(cookie.Expires.ToUniversalTime());
                managed.Add(new BrowserCookie(
                    cookie.Name,
                    cookie.Value ?? "",
                    cookie.Domain,
                    string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path,
                    cookie.IsSecure,
                    cookie.IsHttpOnly,
                    cookie.IsSession,
                    expires,
                    Partitioned: false));
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            _diagnostic?.Invoke($"CookieManager.GetCookiesAsync unavailable: {ex.Message}");
        }

        CookieJar cdpJar = CookieJar.Empty;
        try
        {
            var cdpJson = await _core.CallDevToolsProtocolMethodAsync("Storage.getCookies", "{}");
            cancellationToken.ThrowIfCancellationRequested();
            cdpJar = CookieJar.FromCdpJson(cdpJson);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or JsonException)
        {
            _diagnostic?.Invoke($"Storage.getCookies unavailable: {ex.Message}");
        }

        var merged = cdpJar.WithManagedCookies(managed);
        return (merged, cdpJar.Cookies.Count, managed.Count);
    }

    private async Task<string> GetUserAgentAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var raw = await _core.ExecuteScriptAsync("navigator.userAgent");
        var ua = JsonSerializer.Deserialize<string>(raw);
        if (string.IsNullOrWhiteSpace(ua))
            throw new AppException("session.missing_user_agent");
        return ua;
    }

    private sealed record ViewerProbe(string Href, string Title, bool HasSource);

    private async Task<ViewerProbe> ProbeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var raw = await _core.ExecuteScriptAsync(
                "JSON.stringify({href:location.href,title:document.title||'',hasSource:!!document.getElementById('webkit-xml-viewer-source-xml')})");
            var json = JsonSerializer.Deserialize<string>(raw);
            using var document = JsonDocument.Parse(json ?? "{}");
            var root = document.RootElement;
            return new ViewerProbe(
                root.TryGetProperty("href", out var href) ? href.GetString() ?? "" : "",
                root.TryGetProperty("title", out var title) ? title.GetString() ?? "" : "",
                root.TryGetProperty("hasSource", out var hasSource) && hasSource.ValueKind == JsonValueKind.True);
        }
        catch (COMException)
        {
            return new ViewerProbe("", "", false);
        }
    }

    private async Task<string?> ExtractXmlFromViewerAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var raw = await _core.ExecuteScriptAsync(
                "(() => { const s = document.getElementById('webkit-xml-viewer-source-xml'); return s ? s.innerHTML : null; })()");
            var xml = JsonSerializer.Deserialize<string>(raw);
            if (string.IsNullOrWhiteSpace(xml) || !xml.Contains("<Favorites", StringComparison.OrdinalIgnoreCase))
                return null;
            xml = xml.Replace("<Favorites xmlns=\"\">", "<Favorites>", StringComparison.Ordinal);
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + xml;
        }
        catch (Exception ex) when (ex is COMException or JsonException)
        {
            return null;
        }
    }

    private static string DecodeXml(byte[] bytes)
    {
        using var memory = new MemoryStream(bytes, writable: false);
        using var reader = new StreamReader(memory, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var xml = reader.ReadToEnd();
        return xml.TrimStart('\uFEFF');
    }
}
