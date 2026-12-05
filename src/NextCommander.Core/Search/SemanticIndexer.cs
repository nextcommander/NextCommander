using NextCommander.Core.Vfs;

namespace NextCommander.Core.Search;

/// <summary>
/// The files the background search by meaning reads (user's request, 5 December 2026): text files and documents under
/// the chosen folders, from the program's file index when it covers a folder (no walk of the disk), else from the disk;
/// hidden and system folders, links and the usual build and package folders left out; the newest first.
/// </summary>
public static class SemanticIndexer
{
    /// <summary>At most this many files are considered (the newest), so a whole disk is never read.</summary>
    public const int MaxFiles = 20_000;

    /// <summary>Folders whose files are not worth reading for their meaning.</summary>
    private static readonly HashSet<string> s_skippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".svn", ".hg", "bin", "obj", "build", "dist", "target", "__pycache__", ".venv", "venv",
        ".cache", ".gradle", ".idea", ".vs", "site-packages", "vendor", "Pods", "DerivedData",
    };

    /// <summary>The roots ("; " separated in the settings), each a full path; the defaults when none are set.</summary>
    public static IReadOnlyList<string> Roots(string? setting)
    {
        var chosen = (setting ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Path.GetFullPath).ToList();
        return chosen.Count > 0 ? chosen : DefaultRoots();
    }

    /// <summary>Documents, Desktop and Downloads: where the files people look for by their contents usually are.</summary>
    public static IReadOnlyList<string> DefaultRoots()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return [.. new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Path.Combine(home, "Downloads"),
            }
            .Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Whether a local path lies in one of the roots (or is one).</summary>
    public static bool IsUnder(string path, IEnumerable<string> roots) => roots.Any(root =>
    {
        var r = Path.TrimEndingDirectorySeparator(root);
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.Equals(r, comparison)
            || (path.StartsWith(r, comparison) && path.Length > r.Length && (path[r.Length] == Path.DirectorySeparatorChar || path[r.Length] == Path.AltDirectorySeparatorChar));
    });

    /// <summary>Whether a path goes through a folder that is skipped.</summary>
    public static bool IsSkipped(string path, string root)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path) ?? root);
        return relative != "." && relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(part => part.StartsWith('.') || s_skippedFolders.Contains(part));
    }

    /// <summary>
    /// The files to read under <paramref name="roots"/>, the newest first, at most <see cref="MaxFiles"/>.
    /// <paramref name="index"/> gives the paths of a root it covers.
    /// </summary>
    public static List<VfsEntry> ListFiles(IReadOnlyList<string> roots, LocalFileIndex? index, CancellationToken cancellationToken)
    {
        var found = new List<VfsEntry>();
        foreach (var root in roots.Where(Directory.Exists))
        {
            IEnumerable<string> paths;
            if (index is { IsReady: true } && index.Covers(root))
            {
                paths = index.Query(root, [], cancellationToken);
            }
            else
            {
                paths = Directory.EnumerateFiles(root, "*", new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
                });
            }
            var seen = 0;
            foreach (var path in paths)
            {
                if ((++seen & 0x3FF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                var name = Path.GetFileName(path);
                if (Path.GetExtension(name).Length == 0 || !SemanticIndex.CanRead(name) || IsSkipped(path, root))
                {
                    continue;
                }
                var info = new FileInfo(path);
                try
                {
                    if (!info.Exists || info.Length == 0)
                    {
                        continue;
                    }
                    found.Add(new VfsEntry { Name = name, Path = VfsPath.FromFullLocalPath(info.FullName), Size = info.Length, LastWriteTime = info.LastWriteTime });
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        return [.. found.DistinctBy(f => f.Path.ToString()).OrderByDescending(f => f.LastWriteTime).Take(MaxFiles)];
    }
}
