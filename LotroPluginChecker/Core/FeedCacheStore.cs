using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed class FeedCacheStore
{
    private sealed record CacheMetadata(
        string SourceUrl,
        DateTimeOffset FetchedAt,
        int ItemCount,
        string Sha256);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _xmlFile;
    private readonly string _metadataFile;

    public FeedCacheStore(string xmlFile, string metadataFile)
    {
        _xmlFile = xmlFile;
        _metadataFile = metadataFile;
    }

    public async Task SaveAsync(FeedSnapshot snapshot, string xml, CancellationToken cancellationToken = default)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(xml))).ToLowerInvariant();
        var metadata = new CacheMetadata(snapshot.SourceUrl, snapshot.FetchedAt, snapshot.Items.Count, hash);
        await AtomicFile.WriteAllTextAsync(_xmlFile, xml, cancellationToken);
        await AtomicFile.WriteAllTextAsync(
            _metadataFile, JsonSerializer.Serialize(metadata, JsonOptions), cancellationToken);
    }

    public async Task<FeedSnapshot?> LoadAsync(string expectedSourceUrl, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_xmlFile) || !File.Exists(_metadataFile)) return null;
        try
        {
            var metadata = JsonSerializer.Deserialize<CacheMetadata>(
                await File.ReadAllTextAsync(_metadataFile, cancellationToken), JsonOptions);
            if (metadata is null || !string.Equals(metadata.SourceUrl, expectedSourceUrl, StringComparison.Ordinal))
                return null;
            var xml = await File.ReadAllTextAsync(_xmlFile, cancellationToken);
            var result = FeedXmlParser.Parse(xml);
            if (result.Items.Count != metadata.ItemCount) return null;
            return new FeedSnapshot(metadata.SourceUrl, metadata.FetchedAt, result.Items);
        }
        catch (Exception ex) when (ex is IOException or JsonException or AppException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
