using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

public sealed record CompendiumInfo(
    int Id,
    string Name,
    string Version,
    string Author,
    IReadOnlyList<string> Descriptors,
    IReadOnlyList<int> Dependencies);

public static class CompendiumParser
{
    public static CompendiumInfo Parse(string xml)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                IgnoreWhitespace = true,
                IgnoreComments = true,
                MaxCharactersInDocument = 4 * 1024 * 1024,
            };
            using var reader = XmlReader.Create(new StringReader(xml), settings);
            document = XDocument.Load(reader);
        }
        catch (XmlException ex)
        {
            throw new AppException("compendium.invalid_xml", innerException: ex);
        }

        var root = document.Root;
        if (root is null || !root.Name.LocalName.Equals("PluginConfig", StringComparison.OrdinalIgnoreCase))
            throw new AppException("compendium.invalid_root");

        var rawId = Child(root, "Id");
        if (!int.TryParse(rawId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id < 0)
            throw new AppException("compendium.invalid_id");
        var name = Clean(Child(root, "Name"));
        if (name.Length == 0) throw new AppException("compendium.missing_name");
        var version = Clean(Child(root, "Version"));
        var author = Clean(Child(root, "Author"));
        var descriptors = root.Elements()
            .FirstOrDefault(e => e.Name.LocalName.Equals("Descriptors", StringComparison.OrdinalIgnoreCase))?
            .Elements()
            .Where(e => e.Name.LocalName.Equals("descriptor", StringComparison.OrdinalIgnoreCase))
            .Select(e => NormalizeDescriptor(e.Value))
            .Where(v => v.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? new List<string>();
        var dependencies = new List<int>();
        var dependenciesElement = root.Elements()
            .FirstOrDefault(e => e.Name.LocalName.Equals("Dependencies", StringComparison.OrdinalIgnoreCase));
        if (dependenciesElement is not null)
        {
            foreach (var dependency in dependenciesElement.Elements()
                         .Where(e => e.Name.LocalName.Equals("dependency", StringComparison.OrdinalIgnoreCase)))
            {
                if (int.TryParse(dependency.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var dep) &&
                    dep > 0 && !dependencies.Contains(dep))
                    dependencies.Add(dep);
            }
        }
        return new CompendiumInfo(id, name, version, author, descriptors, dependencies);
    }

    private static string Child(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";

    private static string Clean(string value) =>
        string.Join(" ", value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string NormalizeDescriptor(string value)
    {
        var normalized = value.Trim().Replace('\\', '/');
        while (normalized.StartsWith("./", StringComparison.Ordinal)) normalized = normalized[2..];
        return normalized.TrimStart('/');
    }
}
