using NextCommander.Core.Vfs;

namespace NextCommander.Core.Operations;

/// <summary>
/// The devices a job works on, for the queue's parallel jobs (user's request, 20 December 2026): a local path's volume
/// (the longest mounted root holding it), a file inside an archive the archive's device, any other place the server of
/// its connection (scheme and host). Jobs whose devices do not overlap run side by side; jobs on the same device wait.
/// </summary>
public static class JobDevices
{
    private static readonly TimeSpan s_rootsLife = TimeSpan.FromSeconds(10);
    private static readonly object s_lock = new();
    private static string[] s_roots = [];
    private static DateTime s_rootsRead;

    /// <summary>The prefix of a local volume's key.</summary>
    public const string LocalPrefix = "local:";

    /// <summary>The volume root of a local path (null: not known); replaceable for tests.</summary>
    public static Func<string, string?> LocalVolumeOf { get; set; } = DefaultVolumeOf;

    /// <summary>The device keys of a job; empty when one of its places is not known (the job then runs alone).</summary>
    public static IReadOnlyCollection<string> Of(FileJob job)
    {
        var places = job.Places;
        if (places.Count == 0)
        {
            return [];
        }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var place in places)
        {
            if (KeyOf(place) is not { } key)
            {
                return [];
            }
            keys.Add(key);
        }
        return keys;
    }

    /// <summary>The device key of a place (null: not known).</summary>
    public static string? KeyOf(VfsPath path)
    {
        if (path.Container is { } container)
        {
            return KeyOf(container);
        }
        if (path.IsLocal)
        {
            return LocalVolumeOf(path.Path) is { Length: > 0 } volume ? LocalPrefix + volume : null;
        }
        var host = path.Authority;
        var at = host.LastIndexOf('@');
        if (at >= 0)
        {
            host = host[(at + 1)..];
        }
        if (!host.StartsWith('[') && host.LastIndexOf(':') is var colon and > 0 && host.IndexOf(':') == colon)
        {
            host = host[..colon]; // the port: another connection to the same server shares its line
        }
        return path.Scheme.ToLowerInvariant() + "://" + host.ToLowerInvariant();
    }

    /// <summary>The keys as the user reads them: a volume's root, a server's scheme and host.</summary>
    public static string Describe(IReadOnlyCollection<string> keys) =>
        keys.Count == 0 ? "?" : string.Join(" + ", keys.Select(k => k.StartsWith(LocalPrefix, StringComparison.Ordinal) ? k[LocalPrefix.Length..] : k).Order(StringComparer.Ordinal));

    /// <summary>Two key sets share a device; an empty (unknown) set shares one with every set.</summary>
    public static bool Overlap(IReadOnlyCollection<string> a, IReadOnlyCollection<string> b) =>
        a.Count == 0 || b.Count == 0 || a.Any(b.Contains);

    /// <summary>The longest mounted root holding the path (the drive on Windows), else the path's own root.</summary>
    public static string? DefaultVolumeOf(string path)
    {
        string[] roots;
        lock (s_lock)
        {
            if (DateTime.UtcNow - s_rootsRead > s_rootsLife)
            {
                try
                {
                    s_roots = [.. DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName).OrderByDescending(r => r.Length)];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    s_roots = [];
                }
                s_rootsRead = DateTime.UtcNow;
            }
            roots = s_roots;
        }
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var root in roots)
        {
            var trimmed = root.Length > 1 ? root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : root;
            if (path.Equals(trimmed, comparison) || path.StartsWith(root, comparison)
                || (path.StartsWith(trimmed, comparison) && path.Length > trimmed.Length && path[trimmed.Length] is '/' or '\\'))
            {
                return root;
            }
        }
        return Path.GetPathRoot(path) is { Length: > 0 } own ? own : null;
    }
}
