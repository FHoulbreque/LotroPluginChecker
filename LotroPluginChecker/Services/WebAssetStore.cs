using System.Reflection;

namespace LotroPluginChecker.Services;

public sealed record WebAsset(byte[] Content, string ContentType);

/// <summary>
/// Serves the HTML/CSS/JS interface from resources embedded in the executable, so the
/// published application has no mutable wwwroot directory next to the EXE.
/// </summary>
public static class WebAssetStore
{
    private const string Prefix = "LotroPluginChecker.Web.";
    private static readonly Lazy<IReadOnlyDictionary<string, WebAsset>> Assets = new(Load);

    public static bool TryGet(string path, out WebAsset asset)
    {
        var normalized = (path ?? "").TrimStart('/');
        if (normalized.Length == 0) normalized = "index.html";
        return Assets.Value.TryGetValue(normalized, out asset!);
    }

    private static IReadOnlyDictionary<string, WebAsset> Load()
    {
        var result = new Dictionary<string, WebAsset>(StringComparer.OrdinalIgnoreCase)
        {
            ["index.html"] = Read("index.html", "text/html; charset=utf-8"),
            ["app.js"] = Read("app.js", "text/javascript; charset=utf-8"),
            ["styles.css"] = Read("styles.css", "text/css; charset=utf-8"),
            ["i18n-fr.js"] = Read("i18n-fr.js", "text/javascript; charset=utf-8"),
            ["i18n-en.js"] = Read("i18n-en.js", "text/javascript; charset=utf-8"),
            ["i18n-de.js"] = Read("i18n-de.js", "text/javascript; charset=utf-8"),
            ["i18n-es.js"] = Read("i18n-es.js", "text/javascript; charset=utf-8"),
            ["i18n-it.js"] = Read("i18n-it.js", "text/javascript; charset=utf-8"),
            ["assets/app.png"] = Read("assets.app.png", "image/png"),
        };
        return result;
    }

    private static WebAsset Read(string resourceSuffix, string contentType)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + resourceSuffix)
            ?? throw new InvalidOperationException($"Embedded web asset missing: {resourceSuffix}");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new WebAsset(memory.ToArray(), contentType);
    }
}
