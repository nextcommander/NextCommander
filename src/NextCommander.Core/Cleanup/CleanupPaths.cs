namespace NextCommander.Core.Cleanup;

/// <summary>Folder patterns ("*" segments) and the size of a tree, for the disk cleanup.</summary>
public static class CleanupPaths
{
    /// <summary>The existing folders a list of patterns names ("…/User Data/*/Cache": every profile).</summary>
    public static IEnumerable<string> Expand(IEnumerable<string> patterns)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pattern in patterns)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                continue;
            }
            foreach (var folder in ExpandOne(pattern))
            {
                if (seen.Add(folder))
                {
                    yield return folder;
                }
            }
        }
    }

    private static IEnumerable<string> ExpandOne(string pattern)
    {
        var star = pattern.IndexOf('*', StringComparison.Ordinal);
        if (star < 0)
        {
            return Directory.Exists(pattern) ? [pattern] : [];
        }
        var start = pattern.LastIndexOfAny(['/', '\\'], star);
        var end = pattern.IndexOfAny(['/', '\\'], star);
        var parent = start <= 0 ? Path.GetPathRoot(pattern) ?? string.Empty : pattern[..start];
        var segment = pattern[(start + 1)..(end < 0 ? pattern.Length : end)];
        var rest = end < 0 ? string.Empty : pattern[(end + 1)..];
        if (!Directory.Exists(parent))
        {
            return [];
        }
        List<string> matches;
        try
        {
            matches = [.. Directory.EnumerateDirectories(parent, segment).Where(d => !File.GetAttributes(d).HasFlag(FileAttributes.ReparsePoint))];
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return [];
        }
        return rest.Length == 0 ? matches : matches.SelectMany(m => ExpandOne(Path.Combine(m, rest)));
    }

    /// <summary>
    /// The size, file count and newest change (UTC) of a file or a folder tree; links are not followed; unreadable:
    /// some folder inside could not be listed.
    /// </summary>
    public static (long Size, long Files, DateTime Newest, bool Unreadable) Measure(FileSystemInfo entry, CancellationToken ct)
    {
        if (entry is FileInfo file)
        {
            return (file.Length, 1, file.LastWriteTimeUtc, false);
        }
        long size = 0, files = 0;
        var newest = entry.LastWriteTimeUtc;
        var unreadable = false;
        var stack = new Stack<DirectoryInfo>();
        stack.Push((DirectoryInfo)entry);
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false };
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = stack.Pop();
            try
            {
                foreach (var child in folder.EnumerateFileSystemInfos("*", options))
                {
                    if (child.LastWriteTimeUtc > newest)
                    {
                        newest = child.LastWriteTimeUtc;
                    }
                    if (child is FileInfo f)
                    {
                        size += f.Length;
                        files++;
                    }
                    else if (!child.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        stack.Push((DirectoryInfo)child);
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                unreadable = true;
            }
        }
        return (size, files, newest, unreadable);
    }

    /// <summary>
    /// Deletes a file or a folder tree for good, read-only files too, never following links; what cannot be deleted (in
    /// use, no rights) is left and told in <paramref name="errors"/> (at most 20).
    /// </summary>
    public static void Delete(string path, List<string> errors)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.Directory) && !attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
                {
                    Delete(entry.FullName, errors);
                }
                Directory.Delete(path);
            }
            else if (attributes.HasFlag(FileAttributes.Directory))
            {
                Directory.Delete(path); // a link to a folder: the link only
            }
            else
            {
                if (attributes.HasFlag(FileAttributes.ReadOnly))
                {
                    File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
                }
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (errors.Count < 20 && ex is not DirectoryNotFoundException and not FileNotFoundException)
            {
                errors.Add($"{path}: {ex.Message}");
            }
        }
    }
}

/// <summary>The checks every path the disk cleanup deletes passes (here and in the elevated helper).</summary>
public static class CleanupSafety
{
    private static StringComparison Comparison => OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    /// <summary>
    /// Whether <paramref name="path"/> may be deleted for a rule with this root: strictly inside the root, neither a
    /// protected folder (home, documents ... a drive root) nor a folder holding one.
    /// </summary>
    public static bool IsSafe(string path, string root, CleanupEnvironment environment)
    {
        string full, top;
        try
        {
            full = Trim(Path.GetFullPath(path));
            top = Trim(Path.GetFullPath(root));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        if (!IsInside(full, top))
        {
            return false;
        }
        foreach (var guarded in environment.Protected)
        {
            if (guarded.Length == 0)
            {
                continue;
            }
            var folder = Trim(Path.GetFullPath(guarded));
            if (string.Equals(full, folder, Comparison) || IsInside(folder, full))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsInside(string path, string folder)
    {
        var prefix = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return path.Length > prefix.Length && path.StartsWith(prefix, Comparison);
    }

    private static string Trim(string path) =>
        path.Length > 1 && (path.EndsWith(Path.DirectorySeparatorChar) || path.EndsWith(Path.AltDirectorySeparatorChar)) && Path.GetPathRoot(path) != path
            ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : path;
}
