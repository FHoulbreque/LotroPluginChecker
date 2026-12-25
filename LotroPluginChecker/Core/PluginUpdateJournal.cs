using System.Text.Json;

namespace LotroPluginChecker.Core;

public sealed record PluginUpdateBundleItem(
    int PluginId,
    string Name,
    string FromVersion,
    string ToVersion,
    string Action,
    string Outcome,
    string ErrorCode);

public sealed record PluginUpdateBundle(
    string BundleId,
    DateTimeOffset TimestampUtc,
    string ConfigBackup,
    List<PluginUpdateBundleItem> Plugins);

/// <summary>Legacy single-plugin journal line, still read for backwards compatibility.</summary>
public sealed record PluginUpdateJournalEntry(
    DateTimeOffset TimestampUtc,
    int PluginId,
    string Name,
    string FromVersion,
    string ToVersion,
    string Action,
    string ConfigBackup);

/// <summary>Append-only local journal of plugin update bundles.</summary>
public sealed class PluginUpdateJournal
{
    private readonly string _path;
    private readonly object _gate = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public PluginUpdateJournal(string path) => _path = path;

    public void Append(PluginUpdateBundle bundle)
    {
        var line = JsonSerializer.Serialize(bundle, JsonOptions) + "\n";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The journal is informational; a read-only data folder must not fail an install.
            }
        }
    }

    public IReadOnlyList<PluginUpdateBundle> ReadRecent(int max = 50)
    {
        if (!File.Exists(_path)) return Array.Empty<PluginUpdateBundle>();
        try
        {
            var result = new List<PluginUpdateBundle>();
            foreach (var line in File.ReadLines(_path))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    using var document = JsonDocument.Parse(line);
                    if (document.RootElement.TryGetProperty("plugins", out _))
                    {
                        var bundle = JsonSerializer.Deserialize<PluginUpdateBundle>(line, JsonOptions);
                        if (bundle is not null) result.Add(bundle);
                    }
                    else
                    {
                        var legacy = JsonSerializer.Deserialize<PluginUpdateJournalEntry>(line, JsonOptions);
                        if (legacy is null) continue;
                        result.Add(new PluginUpdateBundle(
                            $"legacy-{legacy.TimestampUtc.UtcTicks}",
                            legacy.TimestampUtc,
                            legacy.ConfigBackup,
                            new List<PluginUpdateBundleItem>
                            {
                                new(legacy.PluginId, legacy.Name, legacy.FromVersion, legacy.ToVersion,
                                    legacy.Action, "completed", ""),
                            }));
                    }
                }
                catch (JsonException) { }
            }
            return result.OrderByDescending(e => e.TimestampUtc).Take(max).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<PluginUpdateBundle>();
        }
    }
}
