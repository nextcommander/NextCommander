namespace NextCommander.Core.Config;

/// <summary>
/// The folder for the program's temporary copies. On Linux /tmp is shared by every user: a folder or file of a known name
/// there can be made, read or swapped by another user before the program uses it, so the copies live in a folder only the
/// user can enter (~/.cache, on the disk: a copy of a big file would fill the memory-backed /run/user). Windows and macOS
/// already give each user a temp folder of their own.
/// </summary>
public static class PrivateTemp
{
    private const UnixFileMode OwnerFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static readonly Lazy<string> s_root = new(() => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? Path.GetTempPath()
        : ResolveRoot(CacheBase()));

    public static string Root => s_root.Value;

    /// <summary>A new, empty folder with an unpredictable name below <see cref="Root"/>.</summary>
    public static string Folder(string prefix)
    {
        var path = Path.Combine(Root, Name(prefix));
        PrivateFiles.CreateDirectory(path);
        return path;
    }

    /// <summary>A path with an unpredictable name below <see cref="Root"/>; the file is not made.</summary>
    public static string FilePath(string prefix, string extension = "") => Path.Combine(Root, Name(prefix) + extension);

    /// <summary>Prefix and 128 random bits.</summary>
    public static string Name(string prefix) => prefix + "-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// The private root below <paramref name="cacheBase"/> (made for the owner only, a mode that is wider is narrowed); a
    /// folder that is a link, cannot be narrowed (it is another user's) or cannot be written gives an unpredictable folder
    /// of the system's temp instead (made for its creator only by the runtime).
    /// </summary>
    public static string ResolveRoot(string cacheBase)
    {
        try
        {
            var root = Path.Combine(cacheBase, "NextCommander", "tmp");
            PrivateFiles.CreateDirectory(root);
            if (IsUsable(root))
            {
                return root;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // not usable: a folder of its own below the system's temp
        }
        return Directory.CreateTempSubdirectory("NextCommander-").FullName;
    }

    private static bool IsUsable(string root)
    {
        var info = new DirectoryInfo(root);
        if (info.LinkTarget is not null)
        {
            return false;
        }
        if (!OperatingSystem.IsWindows() && File.GetUnixFileMode(root) != OwnerFolder)
        {
            File.SetUnixFileMode(root, OwnerFolder); // refused for a folder of another user
        }
        var probe = Path.Combine(root, "probe-" + Guid.NewGuid().ToString("N"));
        using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
        {
        }
        return true;
    }

    private static string CacheBase()
    {
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (!string.IsNullOrWhiteSpace(cache) && Path.IsPathRooted(cache))
        {
            return cache;
        }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
    }
}
