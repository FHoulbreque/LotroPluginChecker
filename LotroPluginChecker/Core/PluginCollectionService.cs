using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed class PluginCollectionEntry
{
    public string Source { get; set; } = "";
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Author { get; set; } = "";
    public string? Repository { get; set; }
    public string? DisplayName { get; set; }
    public string? Tag { get; set; }
    public string? AssetPattern { get; set; }
    public bool IncludePrereleases { get; set; }
    public string? ArchiveName { get; set; }
    public string? ArchiveFile { get; set; }
}

public sealed class PluginCollectionPack
{
    public const string CurrentFormat = "lotro-plugin-checker-collection";
    public string Format { get; set; } = CurrentFormat;
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Author { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public List<PluginCollectionEntry> Plugins { get; set; } = new();
}

public sealed record PluginCollectionWriteResult(int PluginCount, int LocalArchiveCount, long SizeBytes);

public sealed class PluginCollectionService
{
    public const int MaxEntries = 500;
    public const int MaxManifestBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    public async Task<PluginCollectionPack> ReadAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        try
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var manifestEntry = archive.Entries.FirstOrDefault(e =>
                e.FullName.Replace('\\', '/').Equals("collection.json", StringComparison.OrdinalIgnoreCase));
            if (manifestEntry is null || manifestEntry.Length <= 0 || manifestEntry.Length > MaxManifestBytes)
                throw new AppException("collection.invalid_pack");
            PluginCollectionPack? pack;
            await using (var stream = manifestEntry.Open())
            {
                pack = await JsonSerializer.DeserializeAsync<PluginCollectionPack>(stream, JsonOptions, cancellationToken);
            }
            if (pack is null || !string.Equals(pack.Format, PluginCollectionPack.CurrentFormat, StringComparison.Ordinal) ||
                pack.SchemaVersion != 1)
                throw new AppException("collection.invalid_pack");
            pack.Plugins ??= new();
            if (pack.Plugins.Count > MaxEntries) throw new AppException("collection.invalid_pack");
            pack.Name = CleanText(pack.Name, 100);
            pack.Author = CleanText(pack.Author, 100);
            pack.Description = CleanText(pack.Description, 1000);
            if (pack.Name.Length == 0) pack.Name = "LOTRO plugin collection";
            foreach (var entry in pack.Plugins)
            {
                entry.Source = (entry.Source ?? "").Trim().ToLowerInvariant();
                entry.Name = CleanText(entry.Name, 150);
                entry.Version = CleanText(entry.Version, 100);
                entry.Author = CleanText(entry.Author, 100);
                switch (entry.Source)
                {
                    case "lotrointerface":
                        if (entry.Id < 0 || entry.Id >= 1_000_000_000) throw new AppException("collection.invalid_pack");
                        break;
                    case "github":
                        try { entry.Repository = CustomCatalogService.NormalizeRepository(entry.Repository ?? ""); }
                        catch (AppException) { throw new AppException("collection.invalid_pack"); }
                        entry.DisplayName = CleanText(entry.DisplayName, 100);
                        entry.Tag = CleanText(entry.Tag, 100);
                        entry.AssetPattern = CleanText(entry.AssetPattern, 200);
                        entry.ArchiveFile = null;
                        break;
                    case "local":
                        if ((long)entry.Id < LocalPluginService.LocalIdBase ||
                            (long)entry.Id >= (long)LocalPluginService.LocalIdBase + LocalPluginService.LocalIdRange)
                            throw new AppException("collection.invalid_pack");
                        if (string.IsNullOrWhiteSpace(entry.ArchiveFile) || !SafeArchivePath(entry.ArchiveFile))
                            throw new AppException("collection.invalid_pack");
                        entry.ArchiveFile = entry.ArchiveFile.Replace('\\', '/');
                        var localEntry = archive.Entries.FirstOrDefault(e =>
                            e.FullName.Replace('\\', '/').Equals(entry.ArchiveFile, StringComparison.OrdinalIgnoreCase));
                        if (localEntry is null || localEntry.Length <= 0 || localEntry.Length > ArchivePlanner.MaxUncompressedBytes)
                            throw new AppException("collection.invalid_pack");
                        entry.ArchiveName = Path.GetFileName(CleanText(entry.ArchiveName, 200));
                        break;
                    default:
                        throw new AppException("collection.invalid_pack");
                }
            }
            return pack;
        }
        catch (AppException) { throw; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
        {
            throw new AppException("collection.invalid_pack", innerException: ex);
        }
    }

    public async Task<PluginCollectionWriteResult> WriteAsync(
        string destinationZip,
        string pluginRoot,
        IReadOnlyDictionary<int, InstallManifest> manifests,
        PluginCollectionPack pack,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pack.Name)) throw new AppException("collection.name_required");
        if (pack.Plugins.Count == 0) throw new AppException("collection.empty");
        if (pack.Plugins.Count > MaxEntries) throw new AppException("collection.too_many");
        pack.Format = PluginCollectionPack.CurrentFormat;
        pack.SchemaVersion = 1;
        pack.CreatedAtUtc = DateTimeOffset.UtcNow;
        pack.Name = CleanText(pack.Name, 100);
        pack.Author = CleanText(pack.Author, 100);
        pack.Description = CleanText(pack.Description, 1000);

        var localEntries = new List<(PluginCollectionEntry Entry, InstallManifest Manifest)>();
        foreach (var entry in pack.Plugins)
        {
            if (entry.Source != "local") continue;
            if (!manifests.TryGetValue(entry.Id, out var manifest))
                throw new AppException("collection.local_not_managed", new { name = entry.Name });
            entry.ArchiveFile = $"archives/{entry.Id}.zip";
            entry.ArchiveName = string.IsNullOrWhiteSpace(entry.ArchiveName) ? $"plugin-{entry.Id}.zip" : entry.ArchiveName;
            localEntries.Add((entry, manifest));
        }

        var directory = Path.GetDirectoryName(destinationZip);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var temp = destinationZip + ".tmp-" + Guid.NewGuid().ToString("N");
        var localCount = 0;
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false))
            {
                var manifestEntry = archive.CreateEntry("collection.json", CompressionLevel.Optimal);
                await using (var manifestStream = manifestEntry.Open())
                {
                    var json = JsonSerializer.SerializeToUtf8Bytes(pack, JsonOptions);
                    await manifestStream.WriteAsync(json, cancellationToken);
                }

                foreach (var (entry, manifest) in localEntries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var archiveEntry = archive.CreateEntry(entry.ArchiveFile!, CompressionLevel.Optimal);
                    await using var archiveStream = archiveEntry.Open();
                    using (var localZip = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        var added = 0;
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var raw in manifest.Files)
                        {
                            var relative = InstallPaths.NormalizeRelative(raw);
                            if (relative.Length == 0 || !seen.Add(relative)) continue;
                            string full;
                            try { full = InstallPaths.ResolveUnderRoot(pluginRoot, relative); }
                            catch (AppException) { continue; }
                            if (!File.Exists(full)) continue;
                            var fileEntry = localZip.CreateEntry(relative, CompressionLevel.Optimal);
                            await using var target = fileEntry.Open();
                            await using var source = File.OpenRead(full);
                            await source.CopyToAsync(target, 81920, cancellationToken);
                            added++;
                        }
                        if (added == 0)
                            throw new AppException("collection.local_files_missing", new { name = entry.Name });
                        localCount++;
                    }
                }
            }
            File.Move(temp, destinationZip, overwrite: true);
            return new PluginCollectionWriteResult(pack.Plugins.Count, localCount, new FileInfo(destinationZip).Length);
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            throw;
        }
    }

    public async Task ExtractLocalArchiveAsync(
        string archivePath, string archiveFile, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var normalized = archiveFile.Replace('\\', '/');
        var entry = archive.Entries.FirstOrDefault(e =>
            e.FullName.Replace('\\', '/').Equals(normalized, StringComparison.OrdinalIgnoreCase));
        if (entry is null) throw new AppException("collection.invalid_pack");
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        await using var input = entry.Open();
        await using var output = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await input.CopyToAsync(output, 81920, cancellationToken);
    }

    private static bool SafeArchivePath(string path)
    {
        var normalized = path.Replace('\\', '/').TrimStart('/');
        var parts = normalized.Split('/');
        return parts.Length == 2 && parts[0].Equals("archives", StringComparison.OrdinalIgnoreCase) &&
               parts[1].Length > 0 && parts[1] != "." && parts[1] != ".." && parts[1].IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    private static string CleanText(string? value, int maxLength)
    {
        var text = string.Join(" ", (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }
}
