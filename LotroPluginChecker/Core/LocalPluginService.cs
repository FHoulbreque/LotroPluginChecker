using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace LotroPluginChecker.Core;

public sealed record LocalPluginPreview(
    string UploadId,
    string FileName,
    long SizeBytes,
    int FileCount,
    bool HasCompendium,
    string SuggestedName,
    string SuggestedVersion,
    string SuggestedAuthor,
    string Description,
    int LocalPluginId,
    int? CompendiumId = null,
    string? CompendiumName = null,
    string? CompendiumVersion = null,
    string? CompendiumAuthor = null,
    int? OfficialPluginId = null,
    string? OfficialName = null,
    string? OfficialAuthor = null,
    string? FeedVersion = null,
    VersionRelation? OfficialVersionRelation = null);

/// <summary>
/// Handles user-supplied local ZIP archives: chunked temporary upload, validation as a
/// LOTRO add-on (a readable .plugin descriptor is required) and metadata suggestions.
/// The archive itself is installed through the normal PluginInstallService pipeline.
/// </summary>
public sealed class LocalPluginService
{
    public const int LocalIdBase = 2_000_000_000;
    public const int LocalIdRange = 147_000_000;
    public const long MaxUploadBytes = ArchivePlanner.MaxUncompressedBytes;
    private const long MaxDescriptorBytes = 2 * 1024 * 1024;
    private readonly string _uploadDirectory;

    private sealed record PluginDescriptor(string Path, string Name, string Version, string Author, string Description);

    public LocalPluginService(AppPaths paths)
    {
        _uploadDirectory = paths.StagingDirectory;
        CleanupStaleUploads();
    }

    public static int MakeLocalId(string identity)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(identity.Trim().ToLowerInvariant()));
        var value = BitConverter.ToUInt32(hash, 0);
        return LocalIdBase + (int)(value % LocalIdRange);
    }

    public static bool IsValidUploadId(string token) =>
        token.Length == 32 && token.All(c => char.IsAsciiHexDigit(c));

    public string UploadPath(string token)
    {
        if (!IsValidUploadId(token)) throw new AppException("local.invalid_upload");
        return Path.Combine(_uploadDirectory, $"local-upload-{token}.zip");
    }

    public long SaveChunk(string token, long offset, string dataBase64)
    {
        var path = UploadPath(token);
        if (offset < 0 || offset > MaxUploadBytes) throw new AppException("local.invalid_upload");
        byte[] data;
        try { data = Convert.FromBase64String(dataBase64); }
        catch (FormatException) { throw new AppException("local.invalid_upload"); }
        if (data.Length == 0 || offset + data.Length > MaxUploadBytes)
            throw new AppException("local.zip_too_large", new { maxBytes = MaxUploadBytes });
        Directory.CreateDirectory(_uploadDirectory);
        using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        stream.Position = offset;
        stream.Write(data);
        return stream.Length;
    }

    public LocalPluginPreview Analyze(string token, string fileName)
    {
        var path = UploadPath(token);
        if (!File.Exists(path)) throw new AppException("local.upload_not_found");
        var info = new FileInfo(path);
        if (info.Length <= 0) throw new AppException("local.empty_file");
        if (info.Length > MaxUploadBytes) throw new AppException("local.zip_too_large", new { maxBytes = MaxUploadBytes });
        return AnalyzeArchive(path, token, fileName);
    }

    public LocalPluginPreview AnalyzeArchive(string archivePath, string uploadId, string fileName)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        ArchivePlan plan;
        try
        {
            plan = ArchivePlanner.Plan(archive, fileName);
        }
        catch (InvalidDataException ex)
        {
            throw new AppException("local.not_a_plugin", innerException: ex);
        }
        catch (AppException ex) when (ex.Code.StartsWith("archive.", StringComparison.Ordinal))
        {
            if (ex.Code is "archive.empty" or "archive.no_plugin_files")
                throw new AppException("local.not_a_plugin", innerException: ex);
            throw;
        }

        var descriptors = new List<PluginDescriptor>();
        foreach (var file in plan.Files.Where(f => f.TargetPath.EndsWith(".plugin", StringComparison.OrdinalIgnoreCase)))
        {
            if (file.Entry.Length <= 0 || file.Entry.Length > MaxDescriptorBytes) continue;
            try
            {
                using var stream = file.Entry.Open();
                var descriptor = ParseDescriptor(stream, file.TargetPath);
                if (descriptor is not null) descriptors.Add(descriptor);
            }
            catch (Exception ex) when (ex is XmlException or InvalidOperationException or IOException or AppException)
            {
                // A broken descriptor is not accepted as proof of a valid add-on.
            }
        }
        if (descriptors.Count == 0) throw new AppException("local.not_a_plugin");

        var primary = descriptors[0];
        var compendium = plan.Compendiums.FirstOrDefault();
        var name = FirstNonEmpty(compendium?.Name, primary.Name, Path.GetFileNameWithoutExtension(fileName));
        var version = FirstNonEmpty(compendium?.Version, primary.Version, "1.0");
        var author = FirstNonEmpty(compendium?.Author, primary.Author);
        var description = CleanText(primary.Description);
        var identity = $"{primary.Name}\n{primary.Author}\n{primary.Path}";
        return new LocalPluginPreview(
            uploadId, fileName, new FileInfo(archivePath).Length, plan.Files.Count,
            plan.Compendiums.Count > 0, name, version, author, description, MakeLocalId(identity),
            compendium?.Id, compendium?.Name, compendium?.Version, compendium?.Author);
    }

    /// <summary>
    /// A local ZIP that embeds a LOTRO Interface compendium with the same normalized name
    /// and an ID present in the official feed is managed as that official plugin. Its
    /// embedded version is kept; the catalogue then compares it with the feed version.
    /// </summary>
    public static LocalPluginPreview EnrichWithOfficialRecognition(
        LocalPluginPreview preview, IEnumerable<FeedItem> officialItems)
    {
        if (preview.CompendiumId is not int id) return preview;
        var official = officialItems.FirstOrDefault(i => i.Id == id && i.Id < 1_000_000_000);
        if (official is null) return preview;
        var compendiumName = preview.CompendiumName ?? preview.SuggestedName;
        if (CustomCatalogService.NameKey(official.Name) != CustomCatalogService.NameKey(compendiumName)) return preview;
        return preview with
        {
            OfficialPluginId = official.Id,
            OfficialName = official.Name,
            OfficialAuthor = official.Author,
            FeedVersion = official.Version,
            OfficialVersionRelation = VersionComparer.CompareRemoteToInstalled(official.Version, preview.SuggestedVersion),
        };
    }

    private static PluginDescriptor? ParseDescriptor(Stream stream, string path)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = true,
            IgnoreComments = true,
            MaxCharactersInDocument = MaxDescriptorBytes,
        };
        using var reader = XmlReader.Create(stream, settings);
        var document = XDocument.Load(reader);
        var root = document.Root;
        if (root is null || !root.Name.LocalName.Equals("Plugin", StringComparison.OrdinalIgnoreCase)) return null;
        var info = root.Elements().FirstOrDefault(e => e.Name.LocalName.Equals("Information", StringComparison.OrdinalIgnoreCase));
        if (info is null) return null;
        return new PluginDescriptor(
            path,
            CleanText(Child(info, "Name")),
            CleanText(Child(info, "Version")),
            CleanText(Child(info, "Author")),
            CleanText(Child(info, "Description")));
    }

    private static string Child(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value ?? "";

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    private static string CleanText(string? value) =>
        string.Join(" ", (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Trim();

    public void DeleteUpload(string token)
    {
        try
        {
            var path = UploadPath(token);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AppException) { }
    }

    private void CleanupStaleUploads()
    {
        try
        {
            if (!Directory.Exists(_uploadDirectory)) return;
            var cutoff = DateTime.UtcNow.AddHours(-24);
            foreach (var file in Directory.EnumerateFiles(_uploadDirectory, "local-upload-*.zip"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
