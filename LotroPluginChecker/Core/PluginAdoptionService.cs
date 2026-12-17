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
        if (plugin.Source != "compendium" || string.IsNullOrWhiteSpace(plugin.CompendiumRelativePath))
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
        var compendium = ResolveUnderRoot(root, plugin.CompendiumRelativePath!);
        if (!File.Exists(compendium)) throw new AppException("adopt.not_found");
        var directory = Path.GetDirectoryName(compendium)!;
        var siblingCompendiums = Directory.EnumerateFiles(directory, "*.plugincompendium", SearchOption.TopDirectoryOnly).ToList();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Relative(root, compendium) };

        if (siblingCompendiums.Count <= 1)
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

        var otherDescriptors = installed
            .Where(p => !string.Equals(IdKey(p), IdKey(plugin), StringComparison.OrdinalIgnoreCase))
            .SelectMany(p => p.Descriptors)
            .Select(d => Normalize(d.Replace('\\', '/')))
            .Where(d => d.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (files.Any(otherDescriptors.Contains)) throw new AppException("adopt.conflict");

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
