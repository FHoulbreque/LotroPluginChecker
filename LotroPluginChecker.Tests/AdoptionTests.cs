using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class AdoptionTests
{
    [Fact]
    public async Task Adopt_SharedFolder_ClaimsOnlyPluginOwnFilesAndBecomesManaged()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(Path.Combine(root, "Author", "Alpha"));
        Directory.CreateDirectory(Path.Combine(root, "Author", "Beta"));
        Directory.CreateDirectory(Path.Combine(root, "Author", "Common"));
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Alpha.plugincompendium"), TestData.Compendium(101, "Alpha", "1.0", new[] { "Author\\Alpha.plugin" }));
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Beta.plugincompendium"), TestData.Compendium(202, "Beta", "1.0", new[] { "Author\\Beta.plugin" }));
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Alpha.plugin"), "<Plugin/>");
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Beta.plugin"), "<Plugin/>");
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Alpha", "Alpha.lua"), "-- alpha");
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Beta", "Beta.lua"), "-- beta");
        await File.WriteAllTextAsync(Path.Combine(root, "Author", "Common", "shared.lua"), "-- common");

        var scan = new InstalledPluginScanner().Scan(root);
        var alpha = scan.Plugins.Single(p => p.Id == 101);
        var store = new ManifestStore(temp.Combine("manifests"));
        var manifest = await new PluginAdoptionService(store).AdoptAsync(root, alpha, scan.Plugins);

        Assert.Contains("Author/Alpha.plugincompendium", manifest.Files);
        Assert.Contains("Author/Alpha.plugin", manifest.Files);
        Assert.Contains("Author/Alpha/Alpha.lua", manifest.Files);
        Assert.DoesNotContain(manifest.Files, f => f.Contains("Beta", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(manifest.Files, f => f.Contains("Common", StringComparison.OrdinalIgnoreCase));
        var after = new InstalledPluginScanner().Scan(root, await store.LoadAllAsync());
        Assert.True(after.Plugins.Single(p => p.Id == 101).ManagedByApp);
        Assert.False(after.Plugins.Single(p => p.Id == 202).ManagedByApp);
    }

    [Fact]
    public async Task Adopt_SinglePluginFolder_ClaimsRecursiveFiles()
    {
        using var temp = new TempDirectory();
        var root = temp.Combine("Plugins");
        Directory.CreateDirectory(Path.Combine(root, "Solo", "Resources"));
        await File.WriteAllTextAsync(Path.Combine(root, "Solo", "Solo.plugincompendium"), TestData.Compendium(303, "Solo", "1.0", new[] { "Solo\\Solo.plugin" }));
        await File.WriteAllTextAsync(Path.Combine(root, "Solo", "Solo.plugin"), "<Plugin/>");
        await File.WriteAllTextAsync(Path.Combine(root, "Solo", "Resources", "icon.tga"), "icon");
        var scan = new InstalledPluginScanner().Scan(root);
        var manifest = await new PluginAdoptionService(new ManifestStore(temp.Combine("manifests")))
            .AdoptAsync(root, Assert.Single(scan.Plugins), scan.Plugins);
        Assert.Equal(3, manifest.Files.Count);
        Assert.Contains("Solo/Resources/icon.tga", manifest.Files);
    }
}
