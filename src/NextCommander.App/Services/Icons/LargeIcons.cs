using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using Serilog;

namespace NextCommander.App.Services.Icons;

/// <summary>
/// The large icons of the thumbnail view (user's request, 13 December 2026: the icon of a file without a preview was
/// drawn at 48 px at most, from a small picture): Finder's icon of a file or folder at the pixels the tile needs
/// (its size times the screen's scaling, rounded up to 64 / 128 / 256 / 512), loaded on a worker thread. Files share
/// their type's icon (by extension); folders with an icon of their own (apps, bundles, the user's and the system's
/// folders, customized ones) have theirs, the other folders Finder's folder. While the system's icons are on; since
/// 20 December 2026 (user's request) on Windows too (Explorer's icon at that size through IShellItemImageFactory, its
/// jumbo icon for big tiles; programs, shortcuts and icon files by their own path, customized folders by theirs) and on
/// Linux (the icon theme's file by the type shared-mime-info gives the name: <see cref="MimeIcons"/>).
/// </summary>
public static class LargeIcons
{
    /// <summary>Pictures kept: at most this many, the oldest dropped first.</summary>
    internal const int MaxIcons = 300;

    private static readonly int[] s_sizes = [64, 128, 256, 512];
    private static readonly ConcurrentDictionary<string, Bitmap?> s_cache = new(StringComparer.Ordinal);
    // one callback per control, however often it draws meanwhile
    private static readonly ConcurrentDictionary<string, HashSet<Action>> s_pending = new(StringComparer.Ordinal);
    private static readonly Queue<string> s_keys = new(); // the worker's own
    private static readonly Lazy<BlockingCollection<(string Key, string Path, int Pixels)>> s_queue = new(Start);

    /// <summary>Tests: loads a picture instead of AppKit (key, path, pixels); also turns the service on.</summary>
    internal static Func<string, string, int, Bitmap?>? LoaderOverride { get; set; }

    /// <summary>Whether large icons are looked for at all.</summary>
    public static bool Enabled => LoaderOverride is not null
        || (IconSettings.UseSystemIcons && (OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || OperatingSystem.IsLinux()));

    /// <summary>Windows: files whose icon is their own (programs, shortcuts, icon files), as the file list has them.</summary>
    private static readonly HashSet<string> s_ownIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".ico", ".lnk", ".url", ".msc", ".cpl", ".scr", ".appref-ms",
    };

    /// <summary>The size a picture is loaded at for <paramref name="pixels"/>.</summary>
    internal static int Bucket(int pixels) => s_sizes.FirstOrDefault(s => s >= pixels, s_sizes[^1]);

    /// <summary>
    /// The icon of <paramref name="entry"/> at least <paramref name="pixels"/> wide (or the largest kept), null while it is
    /// loaded (then <paramref name="ready"/> runs on the UI thread) or when there is none.
    /// </summary>
    public static Bitmap? Get(VfsEntry entry, int pixels, Action ready)
    {
        if (!Enabled || !entry.Path.IsLocal)
        {
            return null;
        }
        var size = Bucket(pixels);
        var path = entry.Path.Path;
        var key = KeyOf(entry) + "@" + size;
        if (s_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var isNew = false;
        var list = s_pending.GetOrAdd(key, _ =>
        {
            isNew = true;
            return [];
        });
        lock (list)
        {
            list.Add(ready);
        }
        if (isNew)
        {
            s_queue.Value.Add((key, path, size));
        }
        return null;
    }

    /// <summary>What an icon is shared by: a file's extension, Finder's plain folder, else the item's own path.</summary>
    internal static string KeyOf(VfsEntry entry)
    {
        var path = entry.Path.Path;
        if (!entry.IsDirectory)
        {
            var extension = Path.GetExtension(path);
            if (OperatingSystem.IsWindows() && s_ownIconExtensions.Contains(extension))
            {
                return "path:" + path;
            }
            if (string.IsNullOrEmpty(extension))
            {
                // Linux tells a Makefile or README by its name
                return OperatingSystem.IsLinux() ? "name:" + Path.GetFileName(path) : "file:";
            }
            return "ext:" + extension.ToLowerInvariant();
        }
        return SystemFolderIcons.ForPath(path) is not null || MacFolderIcons.HasOwnIcon(path) || HasCustomIcon(path) ? "path:" + path : "folder";
    }

    private static bool HasCustomIcon(string folder)
    {
        try
        {
            if (!IconSettings.SpecialFolderIcons)
            {
                return false;
            }
            if (OperatingSystem.IsWindows())
            {
                // a customized folder: read-only or system, with a desktop.ini
                var attributes = File.GetAttributes(folder);
                return (attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0 && File.Exists(Path.Combine(folder, "desktop.ini"));
            }
            return File.Exists(Path.Combine(folder, "Icon\r"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    private static BlockingCollection<(string Key, string Path, int Pixels)> Start()
    {
        var queue = new BlockingCollection<(string Key, string Path, int Pixels)>();
        var thread = new Thread(() => Work(queue)) { IsBackground = true, Name = "Large icons" };
        if (OperatingSystem.IsWindows())
        {
            thread.SetApartmentState(ApartmentState.STA); // the shell's objects want one
        }
        thread.Start();
        return queue;
    }

    private static void Work(BlockingCollection<(string Key, string Path, int Pixels)> queue)
    {
        foreach (var (key, path, pixels) in queue.GetConsumingEnumerable())
        {
            Bitmap? bitmap;
            try
            {
                bitmap = LoaderOverride is { } load ? load(key, path, pixels) : Load(key, path, pixels);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException
                                           or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.ExternalException)
            {
                Log.Debug(ex, "No large icon for {Path}", path);
                bitmap = null;
            }
            s_cache[key] = bitmap;
            s_keys.Enqueue(key);
            while (s_keys.Count > MaxIcons && s_keys.TryDequeue(out var old))
            {
                s_cache.TryRemove(old, out _); // not disposed: a frame may still draw it
            }
            if (s_pending.TryRemove(key, out var waiting))
            {
                Action[] callbacks;
                lock (waiting)
                {
                    callbacks = [.. waiting];
                }
                Dispatcher.UIThread.Post(() =>
                {
                    foreach (var callback in callbacks)
                    {
                        callback();
                    }
                });
            }
        }
    }

    /// <summary>The system's icon for an item of the key's kind at <paramref name="pixels"/>.</summary>
    private static Bitmap? Load(string key, string path, int pixels)
    {
        var folder = key.StartsWith("folder@", StringComparison.Ordinal);
        if (OperatingSystem.IsMacOS())
        {
            return folder ? SystemFolderIcons.MacNamedIcon("NSFolder", pixels) : SystemFolderIcons.MacIcon(path, pixels);
        }
        if (OperatingSystem.IsWindows())
        {
            return ThumbnailSources.ShellIcon(path, pixels);
        }
        if (OperatingSystem.IsLinux())
        {
            var isDirectory = folder || Directory.Exists(path);
            IReadOnlyList<string> names = isDirectory && KnownFolders.KindOf(path) is { } userFolder
                ? [.. SystemFolderIcons.FreedesktopNames(userFolder), "folder"]
                : MimeIcons.Default.IconNames(Path.GetFileName(path), isDirectory);
            return FreedesktopIconTheme.Find(names, pixels) is { } file ? SystemFolderIcons.LoadFile(file, pixels) : null;
        }
        return null;
    }

    /// <summary>Tests: forgets every kept picture.</summary>
    internal static void Clear() => s_cache.Clear();
}
