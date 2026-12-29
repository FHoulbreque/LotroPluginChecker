using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;

namespace LotroPluginChecker.Core;

public sealed record DownloadReceipt(string FinalUri, long Bytes, string? ContentType, string ContentDispositionFileName);

/// <summary>
/// Downloads add-on ZIP files with the browser's WebView2 cookies replayed through
/// HttpClient. Redirects are followed manually so the matching cookies are recomputed
/// for every hop.
/// </summary>
public sealed class AddonDownloader : IDisposable
{
    public const long MaxDownloadBytes = ArchivePlanner.MaxUncompressedBytes;
    private readonly HttpClient _http;
    private readonly HttpMessageHandler _handler;
    private readonly bool _ownsHandler;

    public AddonDownloader(HttpMessageHandler? handler = null)
    {
        if (handler is null)
        {
            handler = new HttpClientHandler
            {
                UseCookies = false,
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            };
            _ownsHandler = true;
        }
        _handler = handler;
        _http = new HttpClient(_handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<DownloadReceipt> DownloadAsync(
        FeedItem item,
        BrowserSession session,
        string destinationPath,
        Action<long, long>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return await DownloadOnceAsync(item, session, destinationPath, onProgress, cancellationToken);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or AuthenticationException)
            {
                TryDelete(destinationPath);
                if (attempt == 0)
                {
                    await Task.Delay(400, cancellationToken);
                    continue;
                }
                throw new AppException("download.network_error", new { message = ex.Message }, innerException: ex);
            }
        }
        throw new AppException("download.network_error");
    }

    private async Task<DownloadReceipt> DownloadOnceAsync(
        FeedItem item,
        BrowserSession session,
        string destinationPath,
        Action<long, long>? onProgress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(item.DownloadUrl, UriKind.Absolute, out var current) ||
            (current.Scheme != Uri.UriSchemeHttp && current.Scheme != Uri.UriSchemeHttps))
            throw new AppException("download.invalid_url");

        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        for (var hop = 0; hop <= 8; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.TryAddWithoutValidation("User-Agent", session.UserAgent);
            var cookieHeader = session.Cookies.GetCookieHeader(current, DateTimeOffset.UtcNow);
            if (!string.IsNullOrEmpty(cookieHeader))
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            request.Headers.TryAddWithoutValidation("Accept", "application/zip, application/octet-stream;q=0.9, */*;q=0.5");

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var status = (int)response.StatusCode;
            if (status is 301 or 302 or 303 or 307 or 308)
            {
                var location = response.Headers.Location
                    ?? throw new AppException("download.invalid_redirect", new { status });
                var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                if ((next.Scheme != Uri.UriSchemeHttp && next.Scheme != Uri.UriSchemeHttps) ||
                    !string.IsNullOrEmpty(next.UserInfo))
                    throw new AppException("download.invalid_redirect", new { status });
                current = next;
                continue;
            }

            // LOTRO Interface can publish the new feed version before the file itself
            // passes validation. Treat missing/gone downloads as a temporary wait.
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone || (int)response.StatusCode == 451)
                throw new AppException("download.pending_validation", new { status });
            if (response.StatusCode == HttpStatusCode.Forbidden && IsLotroInterfaceHost(current.Host))
            {
                // LOTRO Interface publishes feed metadata before a new file leaves
                // moderation; its download can stay private (403) for a while.
                throw new AppException("download.pending_validation", new { status, host = current.Host });
            }
            if (response.StatusCode == HttpStatusCode.Forbidden ||
                response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new AppException("download.cloudflare", new { status, host = current.Host });
            }
            if (!response.IsSuccessStatusCode)
                throw new AppException("download.http_error", new { status, host = current.Host });

            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (contentType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
                contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ||
                contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) &&
                !contentType.Contains("zip", StringComparison.OrdinalIgnoreCase))
            {
                throw new AppException("download.cloudflare", new { status, host = current.Host });
            }

            var total = response.Content.Headers.ContentLength is > 0
                ? response.Content.Headers.ContentLength.Value
                : item.SizeBytes;
            long received = 0;
            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var target = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    if (received == 0 && LooksLikeHtml(buffer.AsSpan(0, read)))
                    {
                        target.Close();
                        TryDelete(destinationPath);
                        throw new AppException("download.cloudflare", new { status, host = current.Host });
                    }
                    received += read;
                    if (received > MaxDownloadBytes)
                        throw new AppException("download.too_large", new { maxBytes = MaxDownloadBytes });
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    onProgress?.Invoke(received, Math.Max(total, received));
                }
            }
            if (received == 0)
                throw new AppException("download.empty_file");
            onProgress?.Invoke(received, Math.Max(total, received));
            var dispositionName = "";
            if (response.Content.Headers.ContentDisposition is { } disposition)
                dispositionName = disposition.FileNameStar ?? disposition.FileName ?? "";
            dispositionName = dispositionName.Trim('"');
            return new DownloadReceipt(current.AbsoluteUri, received, contentType, dispositionName);
        }

        throw new AppException("download.too_many_redirects");
    }

    private static bool LooksLikeHtml(ReadOnlySpan<byte> bytes)
    {
        var length = Math.Min(bytes.Length, 200);
        var text = System.Text.Encoding.UTF8.GetString(bytes[..length]).TrimStart('\uFEFF', ' ', '\r', '\n', '\t').ToLowerInvariant();
        return text.StartsWith("<!doctype html") || text.StartsWith("<html") || text.Contains("just a moment") ||
               (text.StartsWith("<?xml") && text.Contains("<html"));
    }

    private static bool IsLotroInterfaceHost(string host) =>
        host.Equals("lotrointerface.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".lotrointerface.com", StringComparison.OrdinalIgnoreCase);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
    }

    public void Dispose()
    {
        _http.Dispose();
        if (_ownsHandler) _handler.Dispose();
    }
}
