using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NextCommander.App.ViewModels;
using Serilog;

namespace NextCommander.App.Services.Icons;

/// <summary>
/// macOS: folders drawn with Finder's icons (user's request, 11 December 2026: the built-in folder glyph did not look like
/// the system's). Every folder gets Finder's folder icon at once (one picture, <c>NSFolder</c>); a folder Finder shows
/// with an icon of its own gets that one from a worker thread: apps and other bundles (.app ...), the system's folders
/// (/Applications, /Library, /System, /Users ...), and folders with a custom icon (an "Icon\r" file) while
/// <see cref="IconSettings.SpecialFolderIcons"/> is on. The user folders keep <see cref="SystemFolderIcons"/>.
/// </summary>
public static class MacFolderIcons
{
    private const int Size = 64; // a single picture: sharp up to the 32 DIP list icons at 200%

    private static readonly Lazy<Bitmap?> s_folder = new(() => Safe(() => SystemFolderIcons.MacNamedIcon("NSFolder", Size)));

    /// <summary>Folder names Finder shows with their own icon (bundles), by extension.</summary>
    internal static readonly HashSet<string> BundleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "bundle", "framework", "plugin", "kext", "prefpane", "appex", "qlgenerator", "mdimporter", "saver",
        "xpc", "component", "xcodeproj", "xcworkspace", "xcarchive", "playground", "photoslibrary", "musiclibrary",
        "tvlibrary", "rtfd", "pages", "numbers", "key", "lproj", "dSYM", "wdgt", "workflow", "action", "systemextension",
    };

    private static readonly ConcurrentDictionary<string, Bitmap?> s_systemFolders = new(StringComparer.Ordinal);

    /// <summary>Finder's plain folder icon; null when it cannot be had.</summary>
    public static Bitmap? Folder => s_folder.Value;

    /// <summary>Whether Finder shows <paramref name="path"/> (a local folder) with an icon of its own, apart from a custom one.</summary>
    internal static bool HasOwnIcon(string path) =>
        BundleExtensions.Contains(Path.GetExtension(path).TrimStart('.')) || IsSystemFolder(path) || ICloudAppOf(path) is not null;

    /// <summary>The application whose icon an application's iCloud folder shows (Finder's Pages, Numbers ...), else null.</summary>
    internal static string? ICloudAppOf(string path) =>
        NextCommander.Platform.MacOS.ICloudDrive.AppFolderOf(path) is { AppPath: { } app } folder
            && string.Equals(path.TrimEnd('/'), folder.Documents, StringComparison.OrdinalIgnoreCase) ? app : null;

    /// <summary>The system's folders with their own Finder icon.</summary>
    internal static bool IsSystemFolder(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path is "/Applications" or "/Applications/Utilities" or "/Library" or "/System" or "/Users" or "/Users/Shared"
            || path == Path.Combine(home, "Applications") || path == Path.Combine(home, "Library")
            || path == Path.Combine(home, "Public") || path == Path.Combine(home, "Sites");
    }

    /// <summary>The icon of a folder in the tree: a user folder's, a system folder's (few, kept), else the plain folder.</summary>
    public static Bitmap? ForTree(string path) =>
        SystemFolderIcons.ForPath(path)
        ?? (IsSystemFolder(path) ? s_systemFolders.GetOrAdd(path, p => Safe(() => SystemFolderIcons.MacIcon(p, Size))) : null)
        ?? Folder;

    /// <summary>
    /// <paramref name="bitmap"/> at <see cref="Size"/> pixels: AppKit hands out its best picture (256 px for the folder,
    /// 128 for an app), and thousands of kept app icons would cost a lot of memory.
    /// </summary>
    private static Bitmap? Scaled(Bitmap? bitmap)
    {
        if (bitmap is null || bitmap.PixelSize.Width <= Size && bitmap.PixelSize.Height <= Size)
        {
            return bitmap;
        }
        var scale = (double)Size / Math.Max(bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        var scaled = bitmap.CreateScaledBitmap(new Avalonia.PixelSize(
            Math.Max(1, (int)Math.Round(bitmap.PixelSize.Width * scale)), Math.Max(1, (int)Math.Round(bitmap.PixelSize.Height * scale))));
        bitmap.Dispose();
        return scaled;
    }

    /// <summary>Runs an AppKit call; a failure gives no icon (the built-in glyph is drawn then).</summary>
    internal static Bitmap? Safe(Func<Bitmap?> load)
    {
        try
        {
            return Scaled(load());
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException
                                       or InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.ExternalException)
        {
            Log.Debug(ex, "No Finder icon");
            return null;
        }
    }
}

/// <summary>
/// The file list's icons on macOS: the user folders' (as <see cref="BuiltInIconService"/>), Finder's folder icon for the
/// other folders, and the own icons of apps, bundles, system and customized folders loaded on a worker thread.
/// </summary>
public sealed class MacIconService : IFileIconService, IDisposable
{
    /// <summary>The folders' own icons kept: at most this many, the oldest dropped first.</summary>
    internal const int MaxIcons = 4000;

    private readonly ConcurrentDictionary<string, Bitmap?> _cache = new(StringComparer.Ordinal);
    private readonly Queue<string> _keys = new(); // the worker's own
    private readonly ConcurrentDictionary<string, List<FileItemViewModel>> _pending = new(StringComparer.Ordinal);
    private readonly BlockingCollection<string> _queue = new();

    public MacIconService()
    {
        new Thread(Work) { IsBackground = true, Name = "Finder icons" }.Start();
    }

    public void Request(IReadOnlyList<FileItemViewModel> items)
    {
        foreach (var item in items)
        {
            if (item.Entry is not { IsDirectory: true } entry)
            {
                continue;
            }
            if (!entry.Path.IsLocal)
            {
                item.SystemIcon = MacFolderIcons.Folder;
                continue;
            }
            var path = entry.Path.Path;
            if (SystemFolderIcons.ForPath(path) is { } userFolder)
            {
                item.SystemIcon = userFolder;
                continue;
            }
            if (!MacFolderIcons.HasOwnIcon(path) && !IconSettings.SpecialFolderIcons)
            {
                item.SystemIcon = MacFolderIcons.Folder;
                continue;
            }
            if (_cache.TryGetValue(path, out var cached))
            {
                item.SystemIcon = cached;
                continue;
            }
            item.SystemIcon = MacFolderIcons.Folder; // until its own comes
            var isNew = false;
            var list = _pending.GetOrAdd(path, _ =>
            {
                isNew = true;
                return [];
            });
            lock (list)
            {
                list.Add(item);
            }
            if (isNew)
            {
                _queue.Add(path);
            }
        }
    }

    public void Dispose() => _queue.CompleteAdding();

    private void Work()
    {
        foreach (var path in _queue.GetConsumingEnumerable())
        {
            var own = MacFolderIcons.HasOwnIcon(path) || HasCustomIcon(path);
            var bitmap = own ? MacFolderIcons.Safe(() => SystemFolderIcons.MacIcon(MacFolderIcons.ICloudAppOf(path) ?? path, 64)) ?? MacFolderIcons.Folder : MacFolderIcons.Folder;
            _cache[path] = bitmap;
            _keys.Enqueue(path);
            while (_keys.Count > MaxIcons && _keys.TryDequeue(out var oldest))
            {
                _cache.TryRemove(oldest, out _); // a list still showing it keeps its bitmap
            }
            if (_pending.TryRemove(path, out var items) && own)
            {
                FileItemViewModel[] targets;
                lock (items)
                {
                    targets = [.. items];
                }
                Dispatcher.UIThread.Post(() =>
                {
                    foreach (var item in targets)
                    {
                        item.SystemIcon = bitmap;
                    }
                }, DispatcherPriority.Background);
            }
        }
    }

    /// <summary>A folder given its own icon in Finder (Get Info, paste): an "Icon\r" file inside it.</summary>
    private static bool HasCustomIcon(string path)
    {
        try
        {
            return File.Exists(Path.Combine(path, "Icon\r"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}
