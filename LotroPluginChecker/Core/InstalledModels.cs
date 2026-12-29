using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed record InstalledPluginInfo(
    int? Id,
    string Name,
    string Version,
    string Author,
    string? CompendiumRelativePath,
    string FolderRelativePath,
    IReadOnlyList<string> Descriptors,
    IReadOnlyList<int> Dependencies,
    string Source,
    bool ManagedByApp);

public sealed record ScanIssue(string RelativePath, string Code, string Detail);

public sealed record InstalledScanResult(
    IReadOnlyList<InstalledPluginInfo> Plugins,
    IReadOnlyList<ScanIssue> Issues);

public sealed class InstallManifest
{
    public int PluginId { get; set; }
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTimeOffset InstalledAtUtc { get; set; }
    public string ArchiveFileName { get; set; } = "";
    public string? CompendiumPath { get; set; }
    public string FolderPath { get; set; } = "";
    public List<string> Files { get; set; } = new();
}

public sealed class ManifestStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _directory;

    public ManifestStore(string directory)
    {
        _directory = directory;
    }

    public string ManifestPath(int pluginId) => Path.Combine(_directory, $"{pluginId}.json");

    public async Task<Dictionary<int, InstallManifest>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<int, InstallManifest>();
        if (!Directory.Exists(_directory)) return result;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(_directory, "*.json"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return result; }

        var reads = files.Select(async file =>
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
                var manifest = JsonSerializer.Deserialize<InstallManifest>(bytes, JsonOptions);
                if (manifest is null || manifest.PluginId < 0 || manifest.Files.Count == 0) return null;
                if (!int.TryParse(Path.GetFileNameWithoutExtension(file), out var fileId) || fileId != manifest.PluginId)
                    return null;
                return manifest;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // A corrupt manifest must not prevent scanning the plugin folder.
                return null;
            }
        }).ToArray();
        foreach (var manifest in await Task.WhenAll(reads))
        {
            if (manifest is not null) result[manifest.PluginId] = manifest;
        }
        return result;
    }

    public Task SaveAsync(InstallManifest manifest, CancellationToken cancellationToken = default) =>
        AtomicFile.WriteAllTextAsync(
            ManifestPath(manifest.PluginId),
            JsonSerializer.Serialize(manifest, JsonOptions),
            cancellationToken);

    public void Delete(int pluginId)
    {
        var path = ManifestPath(pluginId);
        if (File.Exists(path)) File.Delete(path);
    }
}
