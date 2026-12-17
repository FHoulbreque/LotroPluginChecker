using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

public sealed class InstalledPluginScanner
{
    public InstalledScanResult Scan(string pluginRoot, IReadOnlyDictionary<int, InstallManifest>? manifests = null)
    {
        if (!Directory.Exists(pluginRoot))
            throw new AppException("directory.missing", new { path = pluginRoot });
        if (File.Exists(pluginRoot))
            throw new AppException("directory.not_a_directory", new { path = pluginRoot });

        var plugins = new List<InstalledPluginInfo>();
        var issues = new List<ScanIssue>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
        };

        IEnumerable<string> compendiumFiles;
        try
        {
            compendiumFiles = Directory.EnumerateFiles(pluginRoot, "*.plugincompendium", options).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new AppException("directory.unreadable", new { path = pluginRoot }, innerException: ex);
        }

        var idsWithCompendium = new HashSet<(int? Id, string? Folder)>();
        foreach (var file in compendiumFiles)
        {
            var relative = Relative(pluginRoot, file);
            try
            {
                string xml;
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(stream))
                    xml = reader.ReadToEnd();
                var info = CompendiumParser.Parse(xml);
                var managed = manifests is not null && manifests.TryGetValue(info.Id, out var manifest) &&
                              string.Equals(Normalize(manifest.CompendiumPath), relative, StringComparison.OrdinalIgnoreCase);
                plugins.Add(new InstalledPluginInfo(
                    info.Id,
                    info.Name,
                    info.Version,
                    info.Author,
                    relative,
                    FolderOf(relative),
                    info.Descriptors,
                    info.Dependencies,
                    "compendium",
                    managed));
                idsWithCompendium.Add((info.Id, FolderOf(relative)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppException)
            {
                issues.Add(new ScanIssue(relative, ex is AppException app ? app.Code : "scan.unreadable", ex.Message));
            }
        }

        // Archives without a .plugincompendium are still recognised after this app installs them.
        if (manifests is not null)
        {
            foreach (var manifest in manifests.Values)
            {
                if (manifest.PluginId < 0) continue;
                if (plugins.Any(p => p.Id == manifest.PluginId &&
                                     string.Equals(p.FolderRelativePath, Normalize(manifest.FolderPath), StringComparison.OrdinalIgnoreCase)))
                    continue;

                var existingFiles = manifest.Files.Count(relative =>
                {
                    try
                    {
                        var full = Path.GetFullPath(Path.Combine(pluginRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                        return IsUnderRoot(pluginRoot, full) && File.Exists(full);
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
                });
                if (existingFiles == 0) continue;

                plugins.Add(new InstalledPluginInfo(
                    manifest.PluginId,
                    manifest.Name,
                    manifest.Version,
                    manifest.Author,
                    manifest.CompendiumPath,
                    Normalize(manifest.FolderPath),
                    Array.Empty<string>(),
                    Array.Empty<int>(),
                    "manifest",
                    true));
            }
        }

        return new InstalledScanResult(
            plugins.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(),
            issues);
    }

    private static string Relative(string root, string file) =>
        Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string FolderOf(string relative)
    {
        var index = relative.LastIndexOf('/');
        return index < 0 ? "" : relative[..index];
    }

    private static string Normalize(string? relative) =>
        (relative ?? "").Replace('\\', '/').Trim().Trim('/');

    private static bool IsUnderRoot(string root, string fullPath)
    {
        var rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return fullPath.StartsWith(rootFull + Path.DirectorySeparatorChar, comparison);
    }
}

public static class CatalogAnalyzer
{
    public static IReadOnlyList<CatalogEntryState> Analyze(
        IReadOnlyList<FeedItem> feed,
        InstalledScanResult scan,
        IReadOnlyDictionary<int, InstallManifest> manifests)
    {
        var byId = scan.Plugins.Where(p => p.Id is >= 0)
            .GroupBy(p => p.Id!.Value)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.Source == "compendium").ToList());
        var entries = new List<CatalogEntryState>(feed.Count);

        foreach (var item in feed)
        {
            byId.TryGetValue(item.Id, out var installations);
            installations ??= new List<InstalledPluginInfo>();
            var primary = installations.FirstOrDefault();
            var status = CatalogStatus.NotInstalled;
            if (primary is not null)
            {
                var relations = installations.Select(p => VersionComparer.CompareRemoteToInstalled(item.Version, p.Version)).ToList();
                status = relations.Any(r => r == VersionRelation.RemoteNewer)
                    ? CatalogStatus.UpdateAvailable
                    : relations.All(r => r == VersionRelation.Equal)
                        ? CatalogStatus.UpToDate
                        : relations.Any(r => r == VersionRelation.Unknown)
                            ? CatalogStatus.Different
                            : CatalogStatus.LocalNewer;
            }
            entries.Add(new CatalogEntryState(
                item,
                status,
                primary,
                installations,
                manifests.ContainsKey(item.Id)));
        }
        return entries;
    }
}
