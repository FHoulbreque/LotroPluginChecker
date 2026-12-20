using System.IO.Compression;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class FullProfileBackupTests
{
    [Fact]
    public async Task FullBackup_IncludesGameConfigsPluginsAndAppState_AndRestoresThem()
    {
        using var temp = new TempDirectory();
        var game = temp.Combine("The Lord of the Rings Online");
        var plugins = Path.Combine(game, "Plugins");
        Directory.CreateDirectory(Path.Combine(plugins, "MyMod"));
        Directory.CreateDirectory(Path.Combine(game, "PluginData"));
        Directory.CreateDirectory(Path.Combine(game, "ui", "layouts"));
        Directory.CreateDirectory(Path.Combine(game, "ui", "skins", "MySkin"));
        await File.WriteAllTextAsync(Path.Combine(plugins, "MyMod", "MyMod.plugin"), "<Plugin />");
        await File.WriteAllTextAsync(Path.Combine(plugins, "MyMod", "Main.lua"), "return {}");
        await File.WriteAllTextAsync(Path.Combine(game, "lotro.keymap"), "keys-original");
        await File.WriteAllTextAsync(Path.Combine(game, "UserPreferences.ini"), "preferences-original");
        await File.WriteAllTextAsync(Path.Combine(game, "PluginData", "MyMod.plugindata"), "data-original");
        await File.WriteAllTextAsync(Path.Combine(game, "ui", "layouts", "My.layout"), "layout-original");
        await File.WriteAllTextAsync(Path.Combine(game, "ui", "skins", "MySkin", "SkinDefinition.xml"), "skin-original");

        var appPaths = AppPaths.Create(temp.Combine("AppData"));
        var manifestPath = Path.Combine(appPaths.ManifestsDirectory, "77.json");
        await File.WriteAllTextAsync(manifestPath, "{\"pluginId\":77,\"name\":\"MyMod\"}");
        var catalogPath = appPaths.CustomCatalogFile;
        await File.WriteAllTextAsync(catalogPath, "{\"schemaVersion\":1,\"plugins\":[]}");

        var service = new ProfileBackupService(temp.Combine("Backups", "Profiles"), "1.0.0-test", appPaths);
        var archive = await service.CreateBackupAsync(plugins);

        Assert.True(archive.IncludesPlugins);
        Assert.Equal(2, archive.PluginFileCount);
        Assert.True(archive.IncludesKeymap);
        Assert.True(archive.IncludesPreferences);
        Assert.True(archive.IncludesManifests);
        Assert.Equal(1, archive.ManifestFileCount);
        Assert.True(archive.IncludesCustomCatalog);
        Assert.Equal(9, archive.FileCount);

        var archivePath = Path.Combine(temp.Path, "Backups", "Profiles", archive.FileName);
        using (var zip = ZipFile.OpenRead(archivePath))
        {
            Assert.NotNull(zip.GetEntry("Plugins/MyMod/MyMod.plugin"));
            Assert.NotNull(zip.GetEntry("Plugins/MyMod/Main.lua"));
            Assert.NotNull(zip.GetEntry("lotro.keymap"));
            Assert.NotNull(zip.GetEntry("UserPreferences.ini"));
            Assert.NotNull(zip.GetEntry("app/Manifests/77.json"));
            Assert.NotNull(zip.GetEntry("app/custom-catalog.json"));
        }

        // Change or delete everything, and add an extra plugin file.
        await File.WriteAllTextAsync(Path.Combine(plugins, "MyMod", "Main.lua"), "changed");
        await File.WriteAllTextAsync(Path.Combine(plugins, "MyMod", "Extra.lua"), "extra");
        await File.WriteAllTextAsync(Path.Combine(game, "lotro.keymap"), "keys-changed");
        await File.WriteAllTextAsync(Path.Combine(game, "UserPreferences.ini"), "preferences-changed");
        await File.WriteAllTextAsync(manifestPath, "{\"pluginId\":77,\"name\":\"Changed\"}");
        await File.WriteAllTextAsync(catalogPath, "{\"schemaVersion\":1,\"plugins\":[{}]}");
        await File.WriteAllTextAsync(Path.Combine(game, "ui", "layouts", "My.layout"), "layout-changed");
        await File.WriteAllTextAsync(Path.Combine(game, "ui", "skins", "MySkin", "SkinDefinition.xml"), "skin-changed");

        var result = await service.RestoreAsync(plugins, archive.FileName);

        Assert.Equal(9, result.FilesRestored);
        Assert.NotNull(result.SafetyBackupFileName);
        Assert.Equal("keys-original", await File.ReadAllTextAsync(Path.Combine(game, "lotro.keymap")));
        Assert.Equal("preferences-original", await File.ReadAllTextAsync(Path.Combine(game, "UserPreferences.ini")));
        Assert.Equal("return {}", await File.ReadAllTextAsync(Path.Combine(plugins, "MyMod", "Main.lua")));
        Assert.False(File.Exists(Path.Combine(plugins, "MyMod", "Extra.lua")));
        Assert.Equal("{\"pluginId\":77,\"name\":\"MyMod\"}", await File.ReadAllTextAsync(manifestPath));
        Assert.Equal("{\"schemaVersion\":1,\"plugins\":[]}", await File.ReadAllTextAsync(catalogPath));
        Assert.Equal("layout-original", await File.ReadAllTextAsync(Path.Combine(game, "ui", "layouts", "My.layout")));
        Assert.Equal("skin-original", await File.ReadAllTextAsync(Path.Combine(game, "ui", "skins", "MySkin", "SkinDefinition.xml")));

        var safety = service.ListBackups().Single(b => b.FileName == result.SafetyBackupFileName);
        Assert.True(safety.IsPreRestoreBackup);
        Assert.True(safety.IncludesPlugins);
        Assert.True(safety.IncludesKeymap);
        Assert.True(safety.IncludesPreferences);
        Assert.Equal(3, safety.PluginFileCount);

        // The safety backup can put the changed state back (including Extra.lua and changed keymap).
        await service.RestoreAsync(plugins, safety.FileName);
        Assert.Equal("changed", await File.ReadAllTextAsync(Path.Combine(plugins, "MyMod", "Main.lua")));
        Assert.Equal("extra", await File.ReadAllTextAsync(Path.Combine(plugins, "MyMod", "Extra.lua")));
        Assert.Equal("keys-changed", await File.ReadAllTextAsync(Path.Combine(game, "lotro.keymap")));
        Assert.Equal("preferences-changed", await File.ReadAllTextAsync(Path.Combine(game, "UserPreferences.ini")));
    }
}
