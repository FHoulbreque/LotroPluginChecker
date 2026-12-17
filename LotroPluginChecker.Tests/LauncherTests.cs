using System.Buffers.Binary;
using System.Text;
using LotroPluginChecker.Core;

namespace LotroPluginChecker.Tests;

public sealed class LauncherTests
{
    private static byte[] Vdf(params (string Name, int AppId, string Exe)[] shortcuts)
    {
        using var stream = new MemoryStream();
        void Str(string value) => stream.Write(Encoding.UTF8.GetBytes(value + "\0"));
        void Node(string key) { stream.WriteByte(0); Str(key); }
        void Text(string key, string value) { stream.WriteByte(1); Str(key); Str(value); }
        void Int(string key, int value) { stream.WriteByte(2); Str(key); stream.Write(BitConverter.GetBytes(value)); }
        Node("shortcuts");
        for (var i = 0; i < shortcuts.Length; i++)
        {
            Node(i.ToString());
            Int("appid", shortcuts[i].AppId);
            Text("appname", shortcuts[i].Name);
            Text("exe", "\"" + shortcuts[i].Exe + "\"");
            Text("StartDir", Path.GetDirectoryName(shortcuts[i].Exe) ?? "");
            Int("AllowOverlay", 1);
            stream.WriteByte(8);
        }
        stream.WriteByte(8);
        stream.WriteByte(8);
        return stream.ToArray();
    }

    [Fact]
    public void ParseShortcuts_ReadsNullableAppIdAndUnsignedSteamUrl()
    {
        var shortcuts = LauncherResolver.ParseShortcuts(Vdf(("OneLauncher", -99160605, @"J:\Games\OneLauncher\onelauncher.exe")));
        var shortcut = Assert.Single(shortcuts);
        Assert.Equal("OneLauncher", shortcut.Name);
        Assert.Equal(@"J:\Games\OneLauncher\onelauncher.exe", shortcut.Exe);
        Assert.Equal(4195806691u, shortcut.AppId);
        Assert.Equal(18020852518216531968UL, shortcut.LaunchId);
    }

    [Theory]
    [InlineData("4195806691", "18020852518216531968")]
    [InlineData("steam://rungameid/18020852518216531968", "18020852518216531968")]
    [InlineData("steam://rungameid/212500", "212500")]
    [InlineData("not-an-id", null)]
    [InlineData("", null)]
    public void NormalizeSteamId_AcceptsIdOrUrl(string input, string? expected)
    {
        var ok = LauncherResolver.TryNormalizeSteamId(input, out var id);
        Assert.Equal(expected is not null, ok);
        if (expected is not null) Assert.Equal(expected, id);
    }

    [Fact]
    public void Resolve_UnconfiguredLauncherIsRejected()
    {
        var settings = new AppSettings();
        var candidates = new List<LauncherCandidate>
        {
            new("steam", "OneLauncher", "steam://rungameid/18020852518216531968", @"J:\Games\OneLauncher\onelauncher.exe", "", "steam-shortcut"),
            new("official", "LOTRO", @"J:\Games\LOTRO\LotroLauncher.exe", @"J:\Games\LOTRO\LotroLauncher.exe", "", "game-directory"),
        };
        var error = Assert.Throws<AppException>(() => LauncherResolver.Resolve(settings, candidates));
        Assert.Equal("launcher.not_configured", error.Code);
    }

    [Fact]
    public void Resolve_SteamModeUsesCustomEntryUrl()
    {
        var settings = new AppSettings { LauncherMode = "steam", LauncherSteamAppId = "steam://rungameid/18020852518216531968" };
        var target = LauncherResolver.Resolve(settings, Array.Empty<LauncherCandidate>());
        Assert.Equal("steam://rungameid/18020852518216531968", target.FileName);
    }

    [Fact]
    public void Resolve_InvalidSteamIdIsRejected()
    {
        var settings = new AppSettings { LauncherMode = "steam", LauncherSteamAppId = "https://example.test" };
        var error = Assert.Throws<AppException>(() => LauncherResolver.Resolve(settings, Array.Empty<LauncherCandidate>()));
        Assert.Equal("launcher.steam_invalid", error.Code);
    }

    [Fact]
    public void Validate_PreservesLauncherConfiguration()
    {
        using var temp = new TempDirectory();
        var settings = SettingsValidator.NormalizeAndValidate(new AppSettings
        {
            PluginDirectory = temp.Combine("Plugins"),
            FeedUrl = "https://example.test/feed.xml",
            LauncherMode = "STEAM",
            LauncherPath = "  \"C:\\Games\\OneLauncher\\onelauncher.exe\"  ",
            LauncherArguments = " --foo ",
            LauncherSteamAppId = " 4195806691 ",
        });
        Assert.Equal("steam", settings.LauncherMode);
        Assert.Equal(@"C:\Games\OneLauncher\onelauncher.exe", settings.LauncherPath);
        Assert.Equal("--foo", settings.LauncherArguments);
        Assert.Equal("4195806691", settings.LauncherSteamAppId);
    }

    [Fact]
    public void Resolve_IgnoresPathFromAnotherLauncherKind()
    {
        using var temp = new TempDirectory();
        var stale = temp.Combine("onelauncher.exe");
        var official = temp.Combine("LotroLauncher.exe");
        File.WriteAllText(stale, "");
        File.WriteAllText(official, "");
        var settings = new AppSettings { LauncherMode = "official", LauncherPath = stale };
        var candidates = new List<LauncherCandidate>
        {
            new("onelauncher", "OneLauncher", stale, stale, "", "filesystem"),
            new("official", "LOTRO", official, official, "", "game-directory"),
        };
        var target = LauncherResolver.Resolve(settings, candidates);
        Assert.Equal("official", target.Kind);
        Assert.Equal(official, target.FileName);
    }
}
