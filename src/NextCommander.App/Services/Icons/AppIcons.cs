using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using NextCommander.Platform.OpenWith;
using Serilog;

namespace NextCommander.App.Services.Icons;

/// <summary>
/// The icons of the "Open With" apps: the bundle's own (macOS NSWorkspace), the icon theme's or an icon file (Linux),
/// the program's (Windows shell); cached by where they come from.
/// </summary>
public static class AppIcons
{
    private const int Size = 32;

    private static readonly ConcurrentDictionary<string, Bitmap?> s_cache = new(StringComparer.Ordinal);

    /// <summary>The app's icon, or null (the menu shows none then).</summary>
    public static Bitmap? Of(OpenWithApp app) => app.Icon is { Length: > 0 } icon ? s_cache.GetOrAdd(icon, Load) : null;

    private static Bitmap? Load(string icon)
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                return SystemFolderIcons.MacIcon(icon, Size);
            }
            if (OperatingSystem.IsWindows())
            {
                return File.Exists(icon) ? WindowsShellIconService.LoadPath(icon) : null;
            }
            if (OperatingSystem.IsLinux())
            {
                var file = Path.IsPathRooted(icon) ? icon : FreedesktopIconTheme.Find([icon], Size);
                return file is not null && File.Exists(file) ? SystemFolderIcons.LoadFile(file, Size) : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException
                                       or NotSupportedException or System.Runtime.InteropServices.ExternalException
                                       or EntryPointNotFoundException or DllNotFoundException)
        {
            Log.Debug(ex, "No icon for the app {Icon}", icon);
        }
        return null;
    }
}
