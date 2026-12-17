using System.Globalization;
using System.Reflection;
using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

/// <summary>
/// Bundled copy of the extra plugin records shipped with LOTRO Plugin Compendium
/// (StaticPlugins.xml). These records are not part of the LOTRO Interface feed but
/// are dependencies of some plugins (notably Turbine Examples, id 0).
/// </summary>
public static class StaticPluginCatalog
{
    public const int TurbineExamplesId = 0;
    public const int TurbineUtilitiesId = 1064;
    public const string ResourceName = "LotroPluginChecker.Assets.StaticPlugins.xml";
    private static readonly Lazy<IReadOnlyList<FeedItem>> Cached = new(LoadEmbedded);
    public static IReadOnlyList<FeedItem> Embedded => Cached.Value;

    public static bool IsProtectedFromUninstall(int pluginId) => pluginId == TurbineUtilitiesId;

    public static FeedParseResult Parse(string xml)
    {
        var document = new XDocument();
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreComments = true,
                IgnoreWhitespace = true,
                MaxCharactersInDocument = 4 * 1024 * 1024,
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new AppException("static.invalid_xml", innerException: ex);
        }

        var root = document.Root;
        if (root is null || !root.Name.LocalName.Equals("StaticPlugins", StringComparison.OrdinalIgnoreCase))
            throw new AppException("static.invalid_xml");
        var nodes = root.Descendants().Where(e => e.Name.LocalName.Equals("plugin", StringComparison.OrdinalIgnoreCase)).ToList();
        var items = new List<FeedItem>();
        var warnings = new List<string>();
        var seen = new HashSet<int>();
        foreach (var node in nodes)
        {
            string Field(string name) => node.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";
            var idText = Field("Id").Trim();
            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
            {
                warnings.Add("Static plugin: invalid Id.");
                continue;
            }
            var name = Field("Name").Trim();
            var version = Field("Version").Trim();
            if (name.Length == 0 || version.Length == 0 || !seen.Add(id))
            {
                warnings.Add($"Static plugin {idText}: missing name/version or duplicate id.");
                continue;
            }
            if (!FeedXmlParser.TryNormalizeDownloadUrl(Field("DownloadUrl").Trim(), out var downloadUrl))
            {
                warnings.Add($"Static plugin {name}: invalid DownloadUrl.");
                continue;
            }
            var infoRaw = Field("InfoUrl").Trim();
            var info = FeedXmlParser.TryNormalizeDownloadUrl(infoRaw, out var normalizedInfo) ? normalizedInfo : "";
            var fileName = Field("CompressedFile").Trim();
            if (fileName.Length == 0) fileName = Path.GetFileName(new Uri(downloadUrl).LocalPath);
            DateTimeOffset? updated = DateTimeOffset.TryParse(Field("Updated"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsedDate) ? parsedDate : null;
            long.TryParse(Field("Size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);
            items.Add(new FeedItem
            {
                Id = id,
                Name = name,
                Author = Field("Author").Trim(),
                Version = version,
                Category = Field("Category").Trim(),
                Description = Field("Description").Trim(),
                FileName = fileName,
                DownloadUrl = downloadUrl,
                InfoUrl = info,
                SizeBytes = Math.Max(0, size),
                UpdatedAt = updated,
            });
        }
        return new FeedParseResult(items, warnings);
    }

    /// <summary>Merges static records into the live feed without overriding a live record.</summary>
    public static IReadOnlyList<FeedItem> Merge(IReadOnlyList<FeedItem> live, IReadOnlyList<FeedItem>? statics = null)
    {
        var merged = new List<FeedItem>(live);
        var ids = live.Select(i => i.Id).ToHashSet();
        foreach (var item in statics ?? Embedded)
            if (ids.Add(item.Id)) merged.Add(item);
        return merged;
    }

    private static IReadOnlyList<FeedItem> LoadEmbedded()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is null) return Array.Empty<FeedItem>();
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd()).Items;
        }
        catch (Exception ex) when (ex is AppException or IOException)
        {
            return Array.Empty<FeedItem>();
        }
    }
}
