using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

/// <summary>
/// Creates an application manifest for a plugin that was installed by another tool.
/// Nothing is copied, moved or deleted: the manifest only records existing files so
/// the plugin can then be updated or uninstalled by the application with a backup.
/// In folders shared by several plugins, only the compendium, its declared descriptors
/// and subfolders named after those descriptors are claimed.
/// </summary>
public sealed class PluginAdoptionService
{
    private readonly ManifestStore _manifests;

    public PluginAdoptionService(ManifestStore manifests)
    {
        _manifests = manifests;
    }

    public async Task<InstallManifest> AdoptAsync(
        string pluginRoot,
        InstalledPluginInfo plugin,
        IReadOnlyList<InstalledPluginInfo> installed,
        CancellationToken cancellationToken = default)
    {
        if (plugin.Id is null or < 0) throw new AppException("adopt.no_id");
        if (plugin.Source is not ("compendium" or "plugin") || string.IsNullOrWhiteSpace(plugin.CompendiumRelativePath))
            throw new AppException("adopt.no_compendium");
        var id = plugin.Id.Value;
        var existing = await _manifests.LoadAllAsync(cancellationToken);
        if (existing.TryGetValue(id, out var already))
        {
            if (string.Equals(Normalize(already.CompendiumPath), Normalize(plugin.CompendiumRelativePath), StringComparison.OrdinalIgnoreCase))
                return already;
            throw new AppException("adopt.conflict");
        }

        var root = Path.GetFullPath(pluginRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var descriptorFile = ResolveUnderRoot(root, plugin.CompendiumRelativePath!);
        if (!File.Exists(descriptorFile)) throw new AppException("adopt.not_found");
        var directory = Path.GetDirectoryName(descriptorFile)!;
        var compendium = descriptorFile;
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Relative(root, descriptorFile) };
        var otherDescriptors = installed
            .Where(p => !string.Equals(IdKey(p), IdKey(plugin), StringComparison.OrdinalIgnoreCase))
            .SelectMany(p => p.Descriptors)
            .Select(d => Normalize(d.Replace('\\', '/')))
            .Where(d => d.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sharedDescriptorDirectory = Directory.EnumerateFiles(directory, "*.plugin", SearchOption.TopDirectoryOnly)
            .Any(file => otherDescriptors.Contains(Normalize(Relative(root, file))));

        if (plugin.Source == "plugin")
        {
            // A plain .plugin package has no .plugincompendium. Claim its own
            // stem-named folder and sibling helper descriptors starting with that stem.
            var stem = Path.GetFileNameWithoutExtension(descriptorFile);
            var ownFolder = Path.Combine(directory, stem);
            if (Directory.Exists(ownFolder))
                foreach (var file in EnumerateFiles(ownFolder)) files.Add(Relative(root, file));
            foreach (var sibling in Directory.EnumerateFiles(directory, "*.plugin", SearchOption.TopDirectoryOnly))
            {
                var siblingStem = Path.GetFileNameWithoutExtension(sibling);
                if (siblingStem.StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                    files.Add(Relative(root, sibling));
            }
        }
        else if (!sharedDescriptorDirectory &&
                 Directory.EnumerateFiles(directory, "*.plugincompendium", SearchOption.TopDirectoryOnly).Count() <= 1)
        {
            foreach (var file in EnumerateFiles(directory))
                files.Add(Relative(root, file));
        }
        else
        {
            var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                Path.GetFileNameWithoutExtension(compendium),
            };
            foreach (var descriptor in plugin.Descriptors)
            {
                if (string.IsNullOrWhiteSpace(descriptor)) continue;
                string descriptorPath;
                try { descriptorPath = ResolveUnderRoot(root, descriptor.Replace('\\', '/')); }
                catch (AppException) { throw new AppException("adopt.conflict"); }
                if (File.Exists(descriptorPath)) files.Add(Relative(root, descriptorPath));
                var stem = Path.GetFileNameWithoutExtension(descriptorPath);
                if (!string.IsNullOrWhiteSpace(stem)) stems.Add(stem);
            }
            foreach (var child in Directory.EnumerateDirectories(directory, "*", SearchOption.TopDirectoryOnly))
            {
                if (!stems.Contains(Path.GetFileName(child))) continue;
                foreach (var file in EnumerateFiles(child)) files.Add(Relative(root, file));
            }
        }

        var conflictingPaths = files.Where(otherDescriptors.Contains).Take(5).ToList();
        if (conflictingPaths.Count > 0)
            throw new AppException("adopt.conflict", new { descriptorConflicts = conflictingPaths });

        var manifest = new InstallManifest
        {
            PluginId = id,
            Name = plugin.Name,
            Version = plugin.Version,
            Author = plugin.Author,
            InstalledAtUtc = DateTimeOffset.UtcNow,
            ArchiveFileName = "imported-existing-installation",
            CompendiumPath = Normalize(plugin.CompendiumRelativePath),
            FolderPath = Normalize(plugin.FolderRelativePath),
            Files = files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(),
        };
        await _manifests.SaveAsync(manifest, cancellationToken);
        return manifest;
    }

    /// <summary>
    /// Detects plain .plugin packages of official plugins that have no compendium and
    /// no app manifest (for example RaidCue). Matching is name-based against the feed.
    /// </summary>
    public static InstalledScanResult EnrichWithStandalonePlugins(
        string pluginRoot,
        InstalledScanResult scan,
        IReadOnlyList<FeedItem> officialItems)
    {
        if (!Directory.Exists(pluginRoot)) return scan;
        var knownIds = scan.Plugins.Where(p => p.Id is >= 0).Select(p => p.Id!.Value).ToHashSet();
        var added = new List<InstalledPluginInfo>();
        IEnumerable<string> descriptorFiles;
        try
        {
            descriptorFiles = Directory.EnumerateFiles(pluginRoot, "*.plugin", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive,
            }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return scan; }
        foreach (var file in descriptorFiles)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = XmlReader.Create(stream, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    IgnoreWhitespace = true,
                    IgnoreComments = true,
                    MaxCharactersInDocument = 256 * 1024,
                });
                var document = XDocument.Load(reader);
                var info = document.Root?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Information", StringComparison.OrdinalIgnoreCase));
                var name = info?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Name", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "";
                if (name.Length == 0) continue;
                var official = officialItems.FirstOrDefault(i => string.Equals(i.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
                if (official is null || knownIds.Contains(official.Id)) continue;
                var version = info?.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Version", StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "";
                var relative = Relative(pluginRoot, file);
                added.Add(new InstalledPluginInfo(
                    official.Id, official.Name, string.IsNullOrWhiteSpace(version) ? official.Version : version,
                    official.Author, relative, FolderOf(relative), new[] { relative },
                    Array.Empty<int>(), "plugin", false));
                knownIds.Add(official.Id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
            {
                // A malformed descriptor is not an adoptable plugin.
            }
        }
        if (added.Count == 0) return scan;
        return scan with { Plugins = scan.Plugins.Concat(added).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList() };
    }

    private static string FolderOf(string relative)
    {
        var index = relative.LastIndexOf('/');
        return index < 0 ? "" : relative[..index];
    }

    private static string IdKey(InstalledPluginInfo plugin) =>
        (plugin.Id?.ToString() ?? "name:" + plugin.Name) + "|" + Normalize(plugin.CompendiumRelativePath);

    private static IEnumerable<string> EnumerateFiles(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint,
                MatchCasing = MatchCasing.CaseInsensitive,
            }).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppException("adopt.unreadable");
        }
    }

    private static string ResolveUnderRoot(string root, string relative)
    {
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, comparison) &&
            !string.Equals(full, root, comparison))
            throw new AppException("adopt.conflict");
        return full;
    }

    private static string Relative(string root, string full) =>
        Normalize(Path.GetRelativePath(root, full));

    private static string Normalize(string? value) => (value ?? "").Replace('\\', '/').Trim().Trim('/');
}
