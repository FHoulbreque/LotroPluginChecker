using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

/// <summary>
/// Parses the legacy LOTRO Interface "Plugin Compendium" XML feed:
/// &lt;Favorites&gt;&lt;Ui&gt;&lt;UID&gt;…&lt;/UID&gt;…&lt;/Ui&gt;&lt;/Favorites&gt;.
/// The same format is returned for public and per-account favorite feeds.
/// </summary>
public static class FeedXmlParser
{
    private static readonly Regex TagRegex = new(@"<[^>]+>", RegexOptions.Compiled, TimeSpan.FromSeconds(1));
    private static readonly Regex ScriptStyleRegex = new(
        @"<(script|style)\b[^>]*>.*?</\1\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline,
        TimeSpan.FromSeconds(1));
    private static readonly Regex BreakRegex = new(@"<br\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex BlockEndRegex = new(
        @"</(p|div|li|ul|ol|h[1-6]|tr|table)\s*>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(1));
    private static readonly Regex ManyNewLinesRegex = new(@"\n{3,}", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    public static FeedParseResult Parse(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml))
            throw new AppException("feed.empty");

        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true,
                IgnoreComments = true,
                MaxCharactersInDocument = 32 * 1024 * 1024,
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new AppException("feed.invalid_xml", new { line = ex.LineNumber, position = ex.LinePosition }, innerException: ex);
        }

        var root = document.Root ?? throw new AppException("feed.invalid_xml");
        var nodes = root.Name.LocalName == "Ui"
            ? new List<XElement> { root }
            : root.Elements().Where(e => e.Name.LocalName.Equals("Ui", StringComparison.OrdinalIgnoreCase)).ToList();
        if (nodes.Count == 0)
        {
            throw new AppException("feed.unsupported_format", new { root = root.Name.LocalName });
        }

        var items = new List<FeedItem>();
        var warnings = new List<string>();
        var seenIds = new HashSet<int>();
        var index = 0;
        foreach (var node in nodes)
        {
            index++;
            var rawId = Field(node, "UID");
            if (!int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                warnings.Add($"Entry {index}: invalid or missing UID.");
                continue;
            }
            if (!seenIds.Add(id))
            {
                warnings.Add($"Entry {index}: duplicate UID {id} ignored.");
                continue;
            }

            var name = CleanInline(Field(node, "UIName"));
            if (string.IsNullOrWhiteSpace(name))
            {
                warnings.Add($"Entry {id}: missing UIName.");
                seenIds.Remove(id);
                continue;
            }
            var version = CleanInline(Field(node, "UIVersion"));
            if (string.IsNullOrWhiteSpace(version))
            {
                warnings.Add($"Entry {id}: missing UIVersion.");
                seenIds.Remove(id);
                continue;
            }
            var rawUrl = Field(node, "UIFileURL").Trim();
            if (!TryNormalizeDownloadUrl(rawUrl, out var downloadUrl))
            {
                warnings.Add($"Entry {id}: invalid UIFileURL.");
                seenIds.Remove(id);
                continue;
            }
            var fileName = CleanInline(Field(node, "UIFile"));
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
                if (string.IsNullOrWhiteSpace(fileName) || !Path.HasExtension(fileName))
                    fileName = $"plugin-{id}.zip";
            }

            var description = HtmlToPlainText(Field(node, "UIDescription"));
            items.Add(new FeedItem
            {
                Id = id,
                Name = name,
                Version = version,
                Author = CleanInline(Field(node, "UIAuthorName")),
                Category = CleanInline(Field(node, "UICategory")),
                Description = description,
                FileName = fileName,
                DownloadUrl = downloadUrl,
                InfoUrl = CleanInline(Field(node, "UIInfoURL")),
                SizeBytes = ParseNonNegativeLong(Field(node, "UISize")),
                Downloads = ParseNonNegativeInt(Field(node, "UIDownloads")),
                UpdatedAt = ParseUnixTime(Field(node, "UIUpdated")),
                Md5 = NormalizeMd5(Field(node, "UIMD5")),
            });
        }

        if (items.Count == 0)
            throw new AppException("feed.no_valid_items", new { warnings = warnings.Take(5).ToArray() });
        return new FeedParseResult(items, warnings);
    }

    public static bool TryNormalizeDownloadUrl(string raw, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 4096) return false;
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;

        var host = uri.Host.ToLowerInvariant();
        if (uri.Scheme == Uri.UriSchemeHttp &&
            (host == "lotrointerface.com" || host == "www.lotrointerface.com" || host == "api.lotrointerface.com"))
        {
            var builder = new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 };
            uri = builder.Uri;
        }
        normalized = uri.AbsoluteUri;
        return true;
    }

    public static string HtmlToPlainText(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        var value = input.Length > 60_000 ? input[..60_000] : input;
        // Some feeds escape entities more than once. Decode until stable, with a hard limit.
        for (var i = 0; i < 5; i++)
        {
            var decoded = WebUtility.HtmlDecode(value);
            if (decoded == value) break;
            value = decoded;
        }

        value = value.Replace("\r\n", "\n").Replace('\r', '\n');
        try
        {
            value = ScriptStyleRegex.Replace(value, " ");
            value = BreakRegex.Replace(value, "\n");
            value = BlockEndRegex.Replace(value, "\n");
            value = TagRegex.Replace(value, " ");
        }
        catch (RegexMatchTimeoutException)
        {
            // Keep the original text if an unusually adversarial description hits the guard.
        }

        value = value.Replace('\u00A0', ' ');
        var lines = value.Split('\n')
            .Select(line => Regex.Replace(line, @"[ \t\f\v]+", " ").Trim())
            .ToList();
        value = string.Join("\n", lines);
        value = ManyNewLinesRegex.Replace(value, "\n\n").Trim();
        return value.Length > 5000 ? value[..5000].TrimEnd() + "…" : value;
    }

    private static string Field(XElement parent, string localName)
    {
        var element = parent.Elements().FirstOrDefault(e =>
            e.Name.LocalName.Equals(localName, StringComparison.OrdinalIgnoreCase));
        return element?.Value ?? "";
    }

    private static string CleanInline(string value) =>
        Regex.Replace(value ?? "", @"\s+", " ").Trim();

    private static int ParseNonNegativeInt(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result >= 0 ? result : 0;

    private static long ParseNonNegativeLong(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && result >= 0 ? result : 0;

    private static DateTimeOffset? ParseUnixTime(string value)
    {
        if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ||
            seconds <= 0 || seconds > 253402300799) return null;
        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    private static string NormalizeMd5(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 32 && trimmed.All(Uri.IsHexDigit) ? trimmed.ToLowerInvariant() : "";
    }
}
