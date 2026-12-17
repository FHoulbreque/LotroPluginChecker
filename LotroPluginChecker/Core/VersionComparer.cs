using System.Globalization;
using System.Numerics;
using System.Text;

namespace LotroPluginChecker.Core;

public enum VersionRelation
{
    Equal,
    RemoteNewer,
    RemoteOlder,
    Unknown,
}

/// <summary>
/// Compares the many version styles found in plugin compendiums ("v4.13.0", "1.2.3-beta",
/// "0.9.0a", "1.2", …). It is deliberately conservative: ambiguous pairs are reported as
/// Unknown instead of silently triggering a downgrade.
/// </summary>
public static class VersionComparer
{
    private enum TokenKind { Number, Text }
    private readonly record struct Token(TokenKind Kind, string Value, BigInteger Number);

    public static VersionRelation CompareRemoteToInstalled(string remoteVersion, string installedVersion)
    {
        var remote = NormalizeHead(remoteVersion);
        var installed = NormalizeHead(installedVersion);
        if (remote.Length == 0 || installed.Length == 0) return VersionRelation.Unknown;
        if (string.Equals(remote, installed, StringComparison.OrdinalIgnoreCase)) return VersionRelation.Equal;

        var left = Tokenize(remote);
        var right = Tokenize(installed);
        if (left.Count == 0 || right.Count == 0) return VersionRelation.Unknown;

        var common = Math.Min(left.Count, right.Count);
        for (var i = 0; i < common; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a.Kind != b.Kind) return VersionRelation.Unknown;
            var cmp = a.Kind == TokenKind.Number
                ? a.Number.CompareTo(b.Number)
                : string.Compare(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
            if (cmp != 0)
            {
                if (a.Kind == TokenKind.Text)
                {
                    // Same-shaped suffixes (alpha/beta/rc) compare lexically; exotic mixes stay Unknown.
                    if (!IsKnownPrerelease(a.Value) || !IsKnownPrerelease(b.Value)) return VersionRelation.Unknown;
                }
                return cmp > 0 ? VersionRelation.RemoteNewer : VersionRelation.RemoteOlder;
            }
        }

        if (left.Count == right.Count) return VersionRelation.Equal;
        var leftIsLonger = left.Count > right.Count;
        var longer = leftIsLonger ? left : right;
        var remainder = longer.Skip(common).ToList();

        VersionRelation LongerIsNewer()
        {
            var longerSideNewer = leftIsLonger;
            return longerSideNewer ? VersionRelation.RemoteNewer : VersionRelation.RemoteOlder;
        }
        VersionRelation LongerIsOlder()
        {
            var longerSideNewer = leftIsLonger;
            return longerSideNewer ? VersionRelation.RemoteOlder : VersionRelation.RemoteNewer;
        }

        // Missing numeric components count as zero: 1.2 == 1.2.0.
        var index = 0;
        while (index < remainder.Count && remainder[index].Kind == TokenKind.Number && remainder[index].Number.IsZero)
            index++;
        if (index == remainder.Count) return VersionRelation.Equal;
        if (remainder[index].Kind == TokenKind.Text)
        {
            // A suffix on an otherwise equal release is a pre-release: 1.0-beta < 1.0.
            return LongerIsOlder();
        }
        return LongerIsNewer();
    }

    private static string NormalizeHead(string? version)
    {
        var value = (version ?? "").Trim();
        if (value.Length > 1 && (value[0] == 'v' || value[0] == 'V') && char.IsDigit(value[1]))
            value = value[1..];
        return value.Trim();
    }

    private static List<Token> Tokenize(string value)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < value.Length)
        {
            var ch = value[i];
            if (char.IsDigit(ch))
            {
                var start = i;
                while (i < value.Length && char.IsDigit(value[i])) i++;
                var text = value[start..i];
                tokens.Add(new Token(TokenKind.Number, text, BigInteger.Parse(text, CultureInfo.InvariantCulture)));
            }
            else if (char.IsLetter(ch))
            {
                var start = i;
                while (i < value.Length && char.IsLetter(value[i])) i++;
                tokens.Add(new Token(TokenKind.Text, value[start..i], BigInteger.Zero));
            }
            else
            {
                i++;
            }
        }
        return tokens;
    }

    private static bool IsKnownPrerelease(string value)
    {
        var lower = value.ToLowerInvariant();
        return lower is "alpha" or "beta" or "rc" or "pre" or "preview" or "dev" or "snapshot" or "a" or "b" or "c";
    }
}
