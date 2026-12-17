namespace LotroPluginChecker.Core;

/// <summary>
/// Finds common LOTRO user-data folders. The client UI language does not reliably change
/// the Windows folder name: English is the most common, while localized game folders are
/// also seen. We therefore check known names and then look for the LOTRO marker files.
/// </summary>
public static class PluginDirectoryLocator
{
    private static readonly string[] KnownGameFolders =
    {
        "The Lord of the Rings Online",
        "Le Seigneur des Anneaux Online",
        "Der Herr der Ringe Online",
        "Herr der Ringe Online",
        "Lord of the Rings Online",
    };

    public static IReadOnlyList<PluginDirectoryCandidate> FindCandidates(
        string? currentDirectory = null,
        IEnumerable<string>? documentRoots = null)
    {
        var results = new List<PluginDirectoryCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string path, string reason)
        {
            var full = SafeFullPath(path);
            if (full is null || !seen.Add(full)) return;
            results.Add(new PluginDirectoryCandidate(full, reason, Directory.Exists(full)));
        }

        if (!string.IsNullOrWhiteSpace(currentDirectory))
            Add(currentDirectory, "configured");

        var roots = (documentRoots ?? GetDocumentRoots()).Where(r => !string.IsNullOrWhiteSpace(r));
        foreach (var rawRoot in roots)
        {
            var root = SafeFullPath(rawRoot);
            if (root is null || !Directory.Exists(root)) continue;

            foreach (var folder in KnownGameFolders)
                Add(Path.Combine(root, folder, "Plugins"), "detected");

            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(root); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { continue; }

            foreach (var gameFolder in children)
            {
                try
                {
                    var name = Path.GetFileName(gameFolder);
                    if (name.Contains("Dungeons and Dragons", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Donjons et Dragons", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var plugins = Path.Combine(gameFolder, "Plugins");
                    if (!Directory.Exists(plugins)) continue;
                    var looksLikeLotro =
                        File.Exists(Path.Combine(gameFolder, "UserPreferences.ini")) ||
                        File.Exists(Path.Combine(gameFolder, "lotro.keymap")) ||
                        Directory.Exists(Path.Combine(gameFolder, "PluginData"));
                    if (looksLikeLotro)
                        Add(plugins, "detected");
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException) { }
            }
        }

        return results
            .OrderByDescending(c => c.Exists)
            .ThenBy(c => c.Reason == "configured" ? 0 : 1)
            .ToList();
    }

    public static IReadOnlyList<string> GetDocumentRoots()
    {
        var roots = new List<string>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path)) roots.Add(path);
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add(Path.Combine(profile, "Documents"));
        Add(Path.Combine(profile, "OneDrive", "Documents"));
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrWhiteSpace(oneDrive)) Add(Path.Combine(oneDrive, "Documents"));
        Add(Path.Combine(profile, "OneDrive"));
        return roots.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string GetFallbackDirectory()
    {
        var primary = GetDocumentRoots().FirstOrDefault()
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(primary, KnownGameFolders[0], "Plugins");
    }

    private static string? SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}
