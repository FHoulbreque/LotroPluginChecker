using LotroPluginChecker.Core;
using System.Globalization;

namespace LotroPluginChecker.Tests;

public sealed class SettingsTests
{
    [Theory]
    [InlineData("fr-FR", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("en-US", "en")]
    [InlineData("de-AT", "de")]
    [InlineData("es-MX", "es")]
    [InlineData("it-CH", "it")]
    [InlineData("nl-NL", "en")]
    [InlineData("ja-JP", "en")]
    [InlineData("pt-BR", "en")]
    public void DetectDefaultLanguage_UsesSupportedSystemLanguage_OtherwiseEnglish(string culture, string expected)
    {
        Assert.Equal(expected, SettingsValidator.DetectDefaultLanguage(CultureInfo.GetCultureInfo(culture)));
    }

    [Theory]
    [InlineData("ES", "es")]
    [InlineData("it", "it")]
    public void Validate_AcceptsSpanishAndItalian(string language, string expected)
    {
        using var temp = new TempDirectory();
        var settings = SettingsValidator.NormalizeAndValidate(new AppSettings
        {
            PluginDirectory = temp.Combine("Plugins"),
            FeedUrl = "https://example.test/feed.xml",
            Language = language,
        });
        Assert.Equal(expected, settings.Language);
    }

    [Fact]
    public void Validate_NormalizesAndExpandsDirectory()
    {
        using var temp = new TempDirectory();
        Environment.SetEnvironmentVariable("LOTRO_TEST_ROOT", temp.Path);
        try
        {
            var settings = SettingsValidator.NormalizeAndValidate(new AppSettings
            {
                PluginDirectory = "%LOTRO_TEST_ROOT%\\Plugins\\..\\Plugins",
                FeedUrl = "https://api.lotrointerface.com/fav/plugincompendium.xml",
                Language = "DE",
                Theme = "DARK",
            });
            Assert.Equal(Path.Combine(temp.Path, "Plugins"), settings.PluginDirectory);
            Assert.Equal("de", settings.Language);
            Assert.Equal("dark", settings.Theme);
        }
        finally { Environment.SetEnvironmentVariable("LOTRO_TEST_ROOT", null); }
    }

    [Theory]
    [InlineData("", "https://example.test/feed.xml")]
    [InlineData("relative\\Plugins", "https://example.test/feed.xml")]
    [InlineData("C:\\Plugins", "ftp://example.test/feed.xml")]
    [InlineData("C:\\Plugins", "not-a-url")]
    public void Validate_RejectsInvalidConfiguration(string directory, string feed)
    {
        Assert.Throws<AppException>(() => SettingsValidator.NormalizeAndValidate(new AppSettings
        {
            PluginDirectory = directory,
            FeedUrl = feed,
        }));
    }

    [Theory]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(120, 120)]
    [InlineData(240, 240)]
    [InlineData(7, 30)]
    [InlineData(0, 30)]
    public void Validate_NormalizesAutoRefreshMinutes(int input, int expected)
    {
        using var temp = new TempDirectory();
        var settings = SettingsValidator.NormalizeAndValidate(new AppSettings
        {
            PluginDirectory = temp.Combine("Plugins"),
            FeedUrl = "https://example.test/feed.xml",
            AutoRefreshMinutes = input,
        });
        Assert.Equal(expected, settings.AutoRefreshMinutes);
    }

    [Fact]
    public void Validate_PreservesCloseAfterLaunch_AndCopyKeepsIt()
    {
        using var temp = new TempDirectory();
        var settings = SettingsValidator.NormalizeAndValidate(new AppSettings
        {
            PluginDirectory = temp.Combine("Plugins"),
            FeedUrl = "https://example.test/feed.xml",
            CloseAfterLaunch = true,
        });

        Assert.True(settings.CloseAfterLaunch);
        Assert.True(settings.Copy().CloseAfterLaunch);
    }

    [Fact]
    public async Task Store_CorruptFile_IsBackedUpAndDefaultsReturned()
    {
        using var temp = new TempDirectory();
        var file = temp.Combine("settings.json");
        await File.WriteAllTextAsync(file, "{ not json");
        var store = new SettingsStore(file);
        var result = await store.LoadAsync("D:\\Plugins");

        Assert.True(result.ResetFromCorruptFile);
        Assert.Equal("D:\\Plugins", result.Settings.PluginDirectory);
        Assert.NotNull(result.BackupPath);
        Assert.True(File.Exists(result.BackupPath!));
        Assert.Contains("not json", await File.ReadAllTextAsync(result.BackupPath!));
    }

    [Fact]
    public async Task Store_SavesAndLoadsSettings()
    {
        using var temp = new TempDirectory();
        var store = new SettingsStore(temp.Combine("settings.json"));
        var settings = new AppSettings { PluginDirectory = temp.Combine("Plugins"), FeedUrl = "https://example.test/feed.xml", Language = "en", Theme = "light", AutoRefreshFeed = false, AutoRefreshMinutes = 60, CloseAfterLaunch = true };
        await store.SaveAsync(settings);
        var loaded = await store.LoadAsync("D:\\Fallback");
        Assert.False(loaded.ResetFromCorruptFile);
        Assert.Equal(settings.PluginDirectory, loaded.Settings.PluginDirectory);
        Assert.Equal(settings.FeedUrl, loaded.Settings.FeedUrl);
        Assert.Equal("en", loaded.Settings.Language);
        Assert.Equal("light", loaded.Settings.Theme);
        Assert.False(loaded.Settings.AutoRefreshFeed);
        Assert.Equal(60, loaded.Settings.AutoRefreshMinutes);
        Assert.True(loaded.Settings.CloseAfterLaunch);
    }

    [Fact]
    public void Locator_FindsLocalizedAndCustomLotroFolders_AndSkipsDdo()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("Le Seigneur des Anneaux Online", "Plugins"));
        File.WriteAllText(temp.Combine("Le Seigneur des Anneaux Online", "UserPreferences.ini"), "");
        Directory.CreateDirectory(temp.Combine("Der Herr der Ringe Online", "Plugins"));
        Directory.CreateDirectory(temp.Combine("Dungeons and Dragons Online", "Plugins"));
        File.WriteAllText(temp.Combine("Dungeons and Dragons Online", "UserPreferences.ini"), "");
        Directory.CreateDirectory(temp.Combine("Mon LOTRO perso", "Plugins"));
        File.WriteAllText(temp.Combine("Mon LOTRO perso", "lotro.keymap"), "");

        var found = PluginDirectoryLocator.FindCandidates(null, new[] { temp.Path });
        var paths = found.Where(c => c.Exists).Select(c => c.Path).ToList();
        Assert.Contains(temp.Combine("Le Seigneur des Anneaux Online", "Plugins"), paths);
        Assert.Contains(temp.Combine("Der Herr der Ringe Online", "Plugins"), paths);
        Assert.Contains(temp.Combine("Mon LOTRO perso", "Plugins"), paths);
        Assert.DoesNotContain(paths, p => p.Contains("Dungeons", StringComparison.OrdinalIgnoreCase));
    }
}
