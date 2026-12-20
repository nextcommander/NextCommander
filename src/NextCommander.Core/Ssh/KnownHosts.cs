using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace NextCommander.Core.Ssh;

/// <summary>Where a trusted host key is kept.</summary>
public enum KnownHostSource
{
    /// <summary>OpenSSH's known_hosts file (ssh, scp, git ... use it).</summary>
    OpenSsh,
    /// <summary>The program's own list (<c>AppSettings.KnownHosts</c>: "sftp:host:22" → fingerprint).</summary>
    Program,
}

/// <summary>
/// One trusted host key: a line of known_hosts ("[@marker] hosts type base64 [comment]"; hosts comma separated, each a
/// name, "[name]:port", a pattern with * / ? / a leading !, or hashed "|1|salt|hash") or an entry of the program's list
/// (a fingerprint only).
/// </summary>
public sealed record KnownHostEntry
{
    public KnownHostSource Source { get; init; }

    /// <summary>The line in the file (from 1); 0 for the program's entries.</summary>
    public int LineNumber { get; init; }

    /// <summary>"@cert-authority", "@revoked" or empty.</summary>
    public string Marker { get; init; } = string.Empty;

    /// <summary>The hosts as written (the program's: "host:port").</summary>
    public string Hosts { get; init; } = string.Empty;

    /// <summary>The program's key ("sftp:host:22").</summary>
    public string? ProgramKey { get; init; }

    public string KeyType { get; init; } = string.Empty;

    public string KeyBase64 { get; init; } = string.Empty;

    public string Comment { get; init; } = string.Empty;

    public string Fingerprint { get; init; } = string.Empty;

    /// <summary>Every host name of the line is hashed (shown as hashed; found by <see cref="Matches"/> only).</summary>
    public bool IsHashed => HostPatterns.Count > 0 && HostPatterns.All(p => p.StartsWith("|1|", StringComparison.Ordinal));

    public IReadOnlyList<string> HostPatterns => Hosts.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>"ED25519", "RSA" ... ("" when only the fingerprint is known).</summary>
    public string Kind => KeyType.Length == 0 ? string.Empty : SshPublicKey.KindOf(KeyType);

    /// <summary>Whether the entry is for <paramref name="host"/> at <paramref name="port"/> (hashed names too; a matching "!pattern" excludes).</summary>
    public bool Matches(string host, int port = 22)
    {
        host = host.Trim();
        if (host.Length == 0)
        {
            return false;
        }
        if (Source == KnownHostSource.Program)
        {
            return KnownHosts.ParseHost(Hosts) is { } own && string.Equals(own.Host, host, StringComparison.OrdinalIgnoreCase) && own.Port == port;
        }
        var name = port == 22 ? host : $"[{host}]:{port.ToString(CultureInfo.InvariantCulture)}";
        var found = false;
        foreach (var pattern in HostPatterns)
        {
            if (pattern.StartsWith('!'))
            {
                if (KnownHosts.Wildcard(pattern[1..], name))
                {
                    return false;
                }
            }
            else if (pattern.StartsWith("|1|", StringComparison.Ordinal) ? KnownHosts.HashedMatches(pattern, name) : KnownHosts.Wildcard(pattern, name))
            {
                found = true;
            }
        }
        return found;
    }

    /// <summary>The search box: host text (not of hashed ones), type, fingerprint, comment, marker.</summary>
    public bool Contains(string text) =>
        (!IsHashed && Hosts.Contains(text, StringComparison.OrdinalIgnoreCase))
        || Kind.Contains(text, StringComparison.OrdinalIgnoreCase)
        || KeyType.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Fingerprint.Contains(text, StringComparison.Ordinal)
        || Comment.Contains(text, StringComparison.OrdinalIgnoreCase)
        || Marker.Contains(text, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads and edits OpenSSH's known_hosts and the program's own trusted host list.</summary>
#pragma warning disable CA5350 // OpenSSH hashes host names with HMAC-SHA1 (its format, not our choice)
public static class KnownHosts
{
    /// <summary>The lines of a known_hosts file as entries (comments, blank and unreadable lines left out).</summary>
    public static IReadOnlyList<KnownHostEntry> ReadFile(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        var result = new List<KnownHostEntry>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (ParseLine(lines[i], i + 1) is { } entry)
            {
                result.Add(entry);
            }
        }
        return result;
    }

    /// <summary>One known_hosts line; null for comments, blank lines and lines that are not an entry.</summary>
    public static KnownHostEntry? ParseLine(string line, int lineNumber)
    {
        var text = line.Trim();
        if (text.Length == 0 || text.StartsWith('#'))
        {
            return null;
        }
        var parts = text.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        var at = 0;
        var marker = string.Empty;
        if (parts[0].StartsWith('@'))
        {
            marker = parts[0];
            at = 1;
        }
        if (parts.Length < at + 3 || !SshPublicKey.IsBase64(parts[at + 2]))
        {
            return null;
        }
        var key = new SshPublicKey(parts[at + 1], parts[at + 2], string.Empty);
        return new KnownHostEntry
        {
            Source = KnownHostSource.OpenSsh,
            LineNumber = lineNumber,
            Marker = marker,
            Hosts = parts[at],
            KeyType = key.Type,
            KeyBase64 = key.Base64,
            Comment = parts.Length > at + 3 ? string.Join(' ', parts[(at + 3)..]) : string.Empty,
            Fingerprint = key.Fingerprint,
        };
    }

    /// <summary>The program's entries ("sftp:host:22" → "SHA256:...") as entries ("host:22").</summary>
    public static IReadOnlyList<KnownHostEntry> FromProgram(IReadOnlyDictionary<string, string> store) =>
        [.. store.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase).Select(p =>
        {
            var colon = p.Key.IndexOf(':', StringComparison.Ordinal);
            return new KnownHostEntry
            {
                Source = KnownHostSource.Program,
                ProgramKey = p.Key,
                Hosts = colon < 0 ? p.Key : p.Key[(colon + 1)..],
                KeyType = string.Empty,
                Comment = colon < 0 ? string.Empty : p.Key[..colon],
                Fingerprint = p.Value,
            };
        })];

    /// <summary>
    /// Removes lines (numbers from 1) from a known_hosts file; the file before is kept as "known_hosts.old" (as
    /// <c>ssh-keygen -R</c> does). The other lines stay byte for byte, the file's line ends too.
    /// </summary>
    public static int RemoveLines(string path, IEnumerable<int> lineNumbers)
    {
        var remove = lineNumbers.ToHashSet();
        var text = File.ReadAllText(path);
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = text.Split('\n');
        var kept = new List<string>(lines.Length);
        var removed = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (remove.Contains(i + 1) && !(i == lines.Length - 1 && lines[i].Length == 0))
            {
                removed++;
                continue;
            }
            kept.Add(lines[i].TrimEnd('\r'));
        }
        if (removed == 0)
        {
            return 0;
        }
        File.Copy(path, path + ".old", overwrite: true);
        File.WriteAllText(path, string.Join(newline, kept));
        return removed;
    }

    /// <summary>"host", "host:2222", "[host]:2222", an IPv6 address alone → host and port (22 by default); null when empty.</summary>
    public static (string Host, int Port)? ParseHost(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return null;
        }
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']', StringComparison.Ordinal);
            if (close > 1)
            {
                var host = text[1..close];
                var rest = text[(close + 1)..];
                return rest.StartsWith(':') && int.TryParse(rest[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is > 0 and < 65536
                    ? (host, p) : (host, 22);
            }
        }
        var colon = text.LastIndexOf(':');
        if (colon > 0 && text.IndexOf(':', StringComparison.Ordinal) == colon
            && int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and < 65536)
        {
            return (text[..colon], port);
        }
        return (text, 22);
    }

    /// <summary>"|1|base64 salt|base64 HMAC-SHA1(salt, name)" against a name.</summary>
    public static bool HashedMatches(string hashed, string name)
    {
        var parts = hashed.Split('|');
        if (parts.Length != 4 || parts[1] != "1")
        {
            return false;
        }
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var hash = Convert.FromBase64String(parts[3]);
            return CryptographicOperations.FixedTimeEquals(HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(name)), hash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>A hashed name as ssh-keygen -H writes it (tests make hashed lines with it).</summary>
    public static string Hash(string name, byte[] salt) =>
        $"|1|{Convert.ToBase64String(salt)}|{Convert.ToBase64String(HMACSHA1.HashData(salt, Encoding.UTF8.GetBytes(name)))}";

    /// <summary>OpenSSH's patterns: * any characters, ? one; letters' case ignored.</summary>
    public static bool Wildcard(string pattern, string name)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal) && !pattern.Contains('?', StringComparison.Ordinal))
        {
            return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        }
        return Match(pattern.ToLowerInvariant(), 0, name.ToLowerInvariant(), 0);

        static bool Match(string p, int i, string s, int j)
        {
            while (i < p.Length)
            {
                if (p[i] == '*')
                {
                    for (var k = j; k <= s.Length; k++)
                    {
                        if (Match(p, i + 1, s, k))
                        {
                            return true;
                        }
                    }
                    return false;
                }
                if (j >= s.Length || (p[i] != '?' && p[i] != s[j]))
                {
                    return false;
                }
                i++;
                j++;
            }
            return j == s.Length;
        }
    }
}
