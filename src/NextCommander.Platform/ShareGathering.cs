namespace NextCommander.Platform;

/// <summary>
/// Files of several folders for Windows' share window (user's request, 20 December 2026): the shell's menu is made for
/// the items of one folder, so items of a search result, a pool or a branch view are first gathered into a folder of
/// their own (<see cref="Gather"/>): files as hard links when they are on the same disk, else copied; folders copied.
/// The names keep their own, a repeated one gets " (2)".
/// </summary>
public static class ShareGathering
{
    /// <summary>The items are not all in one folder.</summary>
    public static bool NeedsGathering(IReadOnlyList<string> paths) =>
        paths.Select(p => Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)) ?? string.Empty)
            .Distinct(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Skip(1).Any();

    /// <summary>The name each item gets in the gathering folder, in order; a repeated name gets " (2)", " (3)" ... before its extension.</summary>
    public static IReadOnlyList<string> Names(IReadOnlyList<string> paths)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
            var candidate = name;
            for (var n = 2; !taken.Add(candidate); n++)
            {
                candidate = Directory.Exists(path)
                    ? $"{name} ({n})"
                    : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            }
            names.Add(candidate);
        }
        return names;
    }

    /// <summary>
    /// Puts the items into <paramref name="folder"/> under <see cref="Names"/>; returns their paths there. A file is
    /// linked by <paramref name="link"/> (default a hard link) and copied when that fails.
    /// </summary>
    public static IReadOnlyList<string> Gather(IReadOnlyList<string> paths, string folder, Action<string, string>? link = null)
    {
        link ??= (target, at) => Links.Create(LinkKind.Hard, at, target);
        Directory.CreateDirectory(folder);
        var names = Names(paths);
        var gathered = new List<string>();
        for (var i = 0; i < paths.Count; i++)
        {
            var at = Path.Combine(folder, names[i]);
            if (Directory.Exists(paths[i]))
            {
                CopyFolder(paths[i], at);
            }
            else
            {
                try
                {
                    link(paths[i], at);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    File.Copy(paths[i], at, overwrite: true);
                }
            }
            gathered.Add(at);
        }
        return gathered;
    }

    private static void CopyFolder(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var folder in Directory.EnumerateDirectories(source))
        {
            if (!new DirectoryInfo(folder).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                CopyFolder(folder, Path.Combine(target, Path.GetFileName(folder)));
            }
        }
    }
}
