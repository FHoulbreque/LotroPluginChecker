using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace LotroPluginChecker.Core;

public sealed record LauncherCandidate(
    string Kind,
    string DisplayName,
    string Target,
    string? ExecutablePath,
    string? Arguments,
    string Source);

public sealed record LauncherTarget(string Kind, string DisplayName, string FileName, string Arguments, string? WorkingDirectory);

/// <summary>
/// Finds a usable launcher and opens it through the Windows shell. Steam shortcuts
/// are read (never modified) from the local shortcuts.vdf files; custom non-Steam
/// entries are launched with steam://rungameid/UNSIGNED_APPID so Steam keeps its overlay.
/// </summary>
public static partial class LauncherResolver
{
    public static IReadOnlyList<LauncherCandidate> Detect()
    {
        var results = new List<LauncherCandidate>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(LauncherCandidate candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate.Target)) return;
            var key = candidate.Kind + "|" + candidate.Target;
            if (seen.Add(key)) results.Add(candidate);
        }

        AddRange(DiscoverSteamShortcuts(), Add);
        AddRange(DiscoverSteamOfficial(), Add);
        AddRange(DiscoverOneLauncher(), Add);
        AddRange(DiscoverOfficial(), Add);
        return results;
    }

    private static void AddRange(IEnumerable<LauncherCandidate> candidates, Action<LauncherCandidate> add)
    {
        foreach (var candidate in candidates) add(candidate);
    }

    public static LauncherTarget Resolve(AppSettings settings, IReadOnlyList<LauncherCandidate> detected)
    {
        var mode = (settings.LauncherMode ?? "auto").Trim().ToLowerInvariant();
        if (mode == "steam")
        {
            if (!TryNormalizeSteamId(settings.LauncherSteamAppId, out var id))
                throw new AppException("launcher.steam_invalid");
            return new LauncherTarget("steam", "Steam", $"steam://rungameid/{id}", "", null);
        }
        if (mode is "official" or "onelauncher" or "custom")
        {
            var path = settings.LauncherPath;
            if (mode != "custom" && !MatchesKind(mode, path))
                path = null;
            if (string.IsNullOrWhiteSpace(path))
            {
                var fallback = detected.FirstOrDefault(c => c.Kind == mode && !string.IsNullOrEmpty(c.ExecutablePath));
                path = fallback?.ExecutablePath;
            }
            if (string.IsNullOrWhiteSpace(path)) throw new AppException("launcher.not_configured");
            return ResolveExecutable(mode, path, mode == "custom" ? settings.LauncherArguments : "", detected);
        }

        // No automatic priority: the user explicitly chooses the launcher on first run
        // (or in Settings).
        throw new AppException("launcher.not_configured");
    }

    private static bool MatchesKind(string kind, string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        var name = Path.GetFileName(path);
        return kind switch
        {
            "onelauncher" => name.Contains("onelauncher", StringComparison.OrdinalIgnoreCase),
            "official" => name.Contains("lotrolauncher", StringComparison.OrdinalIgnoreCase) ||
                          name.Contains("turbinelauncher", StringComparison.OrdinalIgnoreCase),
            _ => true,
        };
    }

    private static LauncherTarget ResolveExecutable(string kind, string path, string arguments, IReadOnlyList<LauncherCandidate> detected)
    {
        if (!File.Exists(path))
        {
            var known = detected.FirstOrDefault(c => c.Kind == kind && c.ExecutablePath is not null);
            if (known is not null && File.Exists(known.ExecutablePath)) path = known.ExecutablePath;
            else throw new AppException("launcher.path_missing");
        }
        return new LauncherTarget(kind, Path.GetFileNameWithoutExtension(path), path, arguments ?? "", Path.GetDirectoryName(path));
    }

    public static bool TryNormalizeSteamId(string? raw, out string appId)
    {
        appId = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var value = raw.Trim();
        var isUrl = value.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase);
        if (isUrl)
            value = value["steam://rungameid/".Length..];
        if (!Regex.IsMatch(value, @"^\d{1,20}$")) return false;
        if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var numeric) || numeric == 0) return false;
        // A raw shortcuts.vdf appid (32 bit) maps to Steam's custom shortcut launch ID.
        if (!isUrl && numeric <= uint.MaxValue) numeric = ShortcutLaunchId((uint)numeric);
        appId = numeric.ToString(CultureInfo.InvariantCulture);
        return true;
    }

    public static ulong ShortcutLaunchId(uint appId) => ((ulong)appId << 32) | 0x02000000UL;

    internal static string? FindSteamRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string path && Directory.Exists(path)) return path;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException) { }
        foreach (var candidate in new[] { @"C:\Program Files (x86)\Steam", @"C:\Program Files\Steam" })
            if (Directory.Exists(candidate)) return candidate;
        return null;
    }

    internal static IReadOnlyList<LauncherCandidate> ReadSteamShortcuts(string steamRoot)
    {
        var result = new List<LauncherCandidate>();
        var userData = Path.Combine(steamRoot, "userdata");
        if (!Directory.Exists(userData)) return result;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(userData, "shortcuts.vdf", SearchOption.AllDirectories); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return result; }
        foreach (var file in files)
        {
            try
            {
                var shortcuts = ParseShortcuts(File.ReadAllBytes(file));
                foreach (var shortcut in shortcuts)
                {
                    var haystack = shortcut.Name + " " + shortcut.Exe;
                    if (!Regex.IsMatch(haystack, @"onelauncher|\blotro\b|lord of the rings|seigneur des anneaux|herr der ringe", RegexOptions.IgnoreCase))
                        continue;
                    var url = $"steam://rungameid/{shortcut.LaunchId}";
                    result.Add(new LauncherCandidate("steam", shortcut.Name, url, shortcut.Exe, "", "steam-shortcut"));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return result;
    }

    public const string LotroSteamAppId = "212500";

    private static IEnumerable<LauncherCandidate> DiscoverSteamOfficial()
    {
        var steam = FindSteamRoot();
        if (steam is null) yield break;
        var libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        try
        {
            var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
            {
                foreach (Match match in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    var path = match.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(path)) libraries.Add(path);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        foreach (var library in libraries)
        {
            var steamApps = Path.Combine(library, "steamapps");
            var manifest = Path.Combine(steamApps, $"appmanifest_{LotroSteamAppId}.acf");
            if (!File.Exists(manifest)) continue;
            string? launcher = null;
            try
            {
                var text = File.ReadAllText(manifest);
                var match = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"");
                if (match.Success)
                {
                    var candidate = Path.Combine(steamApps, "common", match.Groups[1].Value, "LotroLauncher.exe");
                    if (File.Exists(candidate)) launcher = candidate;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            yield return new LauncherCandidate(
                "steam", "LOTRO", $"steam://rungameid/{LotroSteamAppId}", launcher, "", "steam-official");
        }
    }

    public sealed record SteamShortcut(string Name, string Exe, uint AppId, ulong LaunchId);

    /// <summary>Minimal binary VDF reader for Steam's shortcuts.vdf.</summary>
    public static IReadOnlyList<SteamShortcut> ParseShortcuts(byte[] data)
    {
        var position = 0;
        var root = ReadMap(data, ref position)
            ?? throw new InvalidDataException("Not a binary VDF map.");
        var shortcuts = new List<SteamShortcut>();
        if (!TryGet(root, "shortcuts", out var shortcutsObj) || shortcutsObj is not Dictionary<string, object?> map) return shortcuts;
        foreach (var entry in map.Values)
        {
            if (entry is not Dictionary<string, object?> item) continue;
            if (!TryGet(item, "appid", out var appObj) || appObj is not int signed) continue;
            var name = TryGet(item, "appname", out var nameObj) ? Convert.ToString(nameObj) ?? "" : "";
            var exe = TryGet(item, "exe", out var exeObj) ? Convert.ToString(exeObj) ?? "" : "";
            exe = exe.Trim().Trim('"');
            var appId = unchecked((uint)signed);
            shortcuts.Add(new SteamShortcut(name, exe, appId, ShortcutLaunchId(appId)));
        }
        return shortcuts;
    }

    private static Dictionary<string, object?>? ReadMap(byte[] data, ref int pos)
    {
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        while (pos < data.Length)
        {
            var type = data[pos++];
            if (type == 0x08) break;
            var key = ReadCString(data, ref pos);
            switch (type)
            {
                case 0x00:
                    map[key] = ReadMap(data, ref pos);
                    break;
                case 0x01:
                    map[key] = ReadCString(data, ref pos);
                    break;
                case 0x02 when pos + 4 <= data.Length:
                    map[key] = BitConverter.ToInt32(data, pos);
                    pos += 4;
                    break;
                case 0x07 when pos + 8 <= data.Length:
                    map[key] = BitConverter.ToUInt64(data, pos);
                    pos += 8;
                    break;
                default:
                    return map;
            }
        }
        return map;
    }

    private static string ReadCString(byte[] data, ref int pos)
    {
        var start = pos;
        while (pos < data.Length && data[pos] != 0) pos++;
        var value = Encoding.UTF8.GetString(data, start, pos - start);
        pos++;
        return value;
    }

    private static bool TryGet(Dictionary<string, object?> map, string key, out object? value) =>
        map.TryGetValue(key, out value);

    private static IEnumerable<LauncherCandidate> DiscoverSteamShortcuts()
    {
        var steam = FindSteamRoot();
        return steam is null ? Array.Empty<LauncherCandidate>() : ReadSteamShortcuts(steam);
    }

    private static IEnumerable<LauncherCandidate> DiscoverOneLauncher()
    {
        var paths = new List<string>();
        try
        {
            foreach (var process in Process.GetProcessesByName("onelauncher"))
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) paths.Add(path);
                }
                finally { process.Dispose(); }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        var steam = FindSteamRoot();
        if (steam is not null)
            foreach (var shortcut in ReadSteamShortcuts(steam))
                if (!string.IsNullOrWhiteSpace(shortcut.ExecutablePath) &&
                    Path.GetFileName(shortcut.ExecutablePath).Contains("onelauncher", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(shortcut.ExecutablePath)) paths.Add(shortcut.ExecutablePath);
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(path =>
            new LauncherCandidate("onelauncher", "OneLauncher", path, path, "", "filesystem"));
    }

    private static IEnumerable<LauncherCandidate> DiscoverOfficial()
    {
        var gameDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var processName in new[] { "lotroclient64", "lotroclient" })
            foreach (var process in Process.GetProcessesByName(processName))
            {
                try
                {
                    var exe = process.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(exe))
                    {
                        var dir = Path.GetDirectoryName(exe);
                        if (dir is not null && Path.GetFileName(dir).Equals("x64", StringComparison.OrdinalIgnoreCase) && Directory.GetParent(dir) is { } parent)
                            gameDirs.Add(parent.FullName);
                    }
                }
                finally { process.Dispose(); }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        try
        {
            var olGames = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "onelauncher", "games");
            if (Directory.Exists(olGames))
            {
                foreach (var config in Directory.EnumerateFiles(olGames, "config.toml", SearchOption.AllDirectories))
                {
                    var line = File.ReadLines(config).FirstOrDefault(l => l.TrimStart().StartsWith("game_directory", StringComparison.Ordinal));
                    if (line is null) continue;
                    var match = Regex.Match(line, "\\\"((?:\\\\.|[^\\\"])*)\\\"");
                    if (!match.Success) continue;
                    var path = Regex.Unescape(match.Groups[1].Value);
                    if (Directory.Exists(path)) gameDirs.Add(path);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        var results = new List<LauncherCandidate>();
        foreach (var dir in gameDirs)
        {
            var exe = Path.Combine(dir, "LotroLauncher.exe");
            if (File.Exists(exe))
                results.Add(new LauncherCandidate("official", "LOTRO", exe, exe, "", "game-directory"));
        }
        return results;
    }
}
