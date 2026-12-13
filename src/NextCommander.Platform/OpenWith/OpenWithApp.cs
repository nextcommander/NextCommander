namespace NextCommander.Platform.OpenWith;

/// <summary>
/// A program the system offers to open files with (Finder's and Explorer's "Open With"; user's request, 12 December
/// 2026). <see cref="Id"/> is what <see cref="IPlatformService.OpenWith"/> starts: the bundle's path on macOS, the
/// desktop file's path on Linux, the handler's name (mostly the program's path) on Windows.
/// </summary>
/// <param name="Name">The name shown (in the system's language).</param>
/// <param name="Id">The app's identity, kept as the parameter of <c>nc_OpenWithApp</c>.</param>
/// <param name="IsDefault">The system opens the files with it on a double click.</param>
/// <param name="Icon">
/// Where its icon comes from: the bundle (macOS), an icon name of the icon theme or a file (Linux), a program or
/// .ico file (Windows); null when it has none.
/// </param>
public sealed record OpenWithApp(string Name, string Id, bool IsDefault, string? Icon = null)
{
    /// <summary>Text after the name when two apps have the same name (the folder of the second one), else null.</summary>
    public string? Detail { get; init; }

    /// <summary>
    /// The apps of every file's list that open all of them (Finder offers only those for a selection), the default first
    /// (the first file's default when it opens the others too), then by name; same names get their folder as the detail.
    /// </summary>
    public static IReadOnlyList<OpenWithApp> Common(IReadOnlyList<IReadOnlyList<OpenWithApp>> perFile, StringComparer idComparer)
    {
        if (perFile.Count == 0)
        {
            return [];
        }
        var result = perFile[0].DistinctBy(a => a.Id, idComparer).ToList();
        foreach (var other in perFile.Skip(1))
        {
            var ids = other.Select(a => a.Id).ToHashSet(idComparer);
            result.RemoveAll(a => !ids.Contains(a.Id));
        }
        var defaults = perFile.Select(list => list.FirstOrDefault(a => a.IsDefault)?.Id).ToList();
        // the default only when every file has it as its default; else none is marked (Finder shows none either)
        var common = defaults.All(d => d is not null && idComparer.Equals(d, defaults[0])) ? defaults[0] : null;
        var sorted = result
            .Select(a => a with { IsDefault = common is not null && idComparer.Equals(a.Id, common) })
            .OrderByDescending(a => a.IsDefault)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var repeated = sorted.GroupBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g.Skip(1)).ToHashSet();
        return sorted.Select(a => repeated.Contains(a) ? a with { Detail = FolderOf(a.Id) } : a).ToList();
    }

    private static string? FolderOf(string id)
    {
        var folder = Path.GetDirectoryName(id.TrimEnd('/', '\\'));
        return string.IsNullOrEmpty(folder) ? null : folder;
    }
}
