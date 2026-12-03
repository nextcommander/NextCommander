namespace NextCommander.Platform;

/// <summary>
/// macOS applications (.app bundles) for choosing a program (start menu, buttons, plugin settings): the system's file
/// dialog opens a bundle like a folder and does not hand it back as a file (user's report, 3 December 2026), so the
/// program picker lists them itself. A bundle is started with <c>open -a</c> (<see cref="PlatformServiceBase.StartProgram"/>).
/// </summary>
public static class MacApplications
{
    /// <summary>The folders macOS keeps applications in (one level of subfolders too: Utilities ...).</summary>
    public static IReadOnlyList<string> Folders =>
    [
        "/Applications",
        "/System/Applications",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications"),
    ];

    /// <summary>The .app bundles in the folders and their direct subfolders, by name (a name found twice: the first folder's).</summary>
    public static IReadOnlyList<string> List(IEnumerable<string> folders)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in folders)
        {
            foreach (var app in BundlesIn(folder, depth: 2))
            {
                found.TryAdd(Path.GetFileNameWithoutExtension(app), app);
            }
        }
        return [.. found.OrderBy(p => p.Key, StringComparer.CurrentCultureIgnoreCase).Select(p => p.Value)];
    }

    private static IEnumerable<string> BundlesIn(string folder, int depth)
    {
        IEnumerable<string> children;
        try
        {
            children = Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).ToList() : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var child in children)
        {
            if (IsBundle(child))
            {
                yield return child;
            }
            else if (depth > 1)
            {
                foreach (var inner in BundlesIn(child, depth - 1))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>An application bundle: a folder named *.app.</summary>
    public static bool IsBundle(string path) =>
        path.TrimEnd('/').EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(path);

    /// <summary>
    /// A path inside a bundle (the dialog lets one open it and pick Contents/MacOS/x) → the bundle; another path as it is.
    /// </summary>
    public static string BundleOf(string path)
    {
        var index = path.IndexOf(".app/", StringComparison.OrdinalIgnoreCase);
        return index > 0 ? path[..(index + 4)] : path.TrimEnd('/');
    }
}
