namespace NextCommander.App.Services;

/// <summary>
/// Folder totals added up on the disk for the shown folder sizes (folders the file index does not cover), by full path.
/// A total counts while the folder keeps its own time and for <see cref="MaxAge"/> at most (a change deeper down does not
/// change the folder's time); <see cref="Forget"/> drops a folder and the folders holding it (a watched change); at most
/// <see cref="MaxFolders"/> are kept, the oldest go first. Thread-safe.
/// </summary>
public static class FolderSizeCache
{
    public const int MaxFolders = 20_000;

    public static TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(10);

    private readonly record struct Kept(long Size, DateTime FolderTime, long At);

    private static readonly Dictionary<string, Kept> s_kept = new(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

    public static int Count
    {
        get
        {
            lock (s_kept)
            {
                return s_kept.Count;
            }
        }
    }

    public static bool TryGet(string path, DateTime folderTime, out long size)
    {
        lock (s_kept)
        {
            if (s_kept.TryGetValue(path, out var kept) && kept.FolderTime == folderTime
                && Environment.TickCount64 - kept.At <= (long)MaxAge.TotalMilliseconds)
            {
                size = kept.Size;
                return true;
            }
            s_kept.Remove(path);
        }
        size = 0;
        return false;
    }

    public static void Set(string path, DateTime folderTime, long size)
    {
        lock (s_kept)
        {
            if (s_kept.Count >= MaxFolders && !s_kept.ContainsKey(path))
            {
                // a quarter of the oldest out at once, not one by one
                foreach (var old in s_kept.OrderBy(k => k.Value.At).Take(MaxFolders / 4).Select(k => k.Key).ToList())
                {
                    s_kept.Remove(old);
                }
            }
            s_kept[path] = new Kept(size, folderTime, Environment.TickCount64);
        }
    }

    /// <summary>Something in <paramref name="folder"/> changed: its total and those of the folders above it are stale.</summary>
    public static void Forget(string folder)
    {
        lock (s_kept)
        {
            for (var path = folder; !string.IsNullOrEmpty(path); path = Path.GetDirectoryName(path))
            {
                s_kept.Remove(path);
            }
        }
    }

    public static void Clear()
    {
        lock (s_kept)
        {
            s_kept.Clear();
        }
    }

    /// <summary>Adds up the files under a local folder (links and junctions not followed, unreadable folders left out).</summary>
    public static long Measure(string folder, CancellationToken cancellationToken)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        long sum = 0;
        var seen = 0;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", options))
        {
            if ((++seen & 0xFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            sum += file.Length;
        }
        return sum;
    }
}
