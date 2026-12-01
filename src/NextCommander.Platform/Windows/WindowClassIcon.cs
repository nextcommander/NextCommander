using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NextCommander.Platform.Windows;

/// <summary>
/// The program's icon as the window class icon of a window (user's report, 1 December 2026: the taskbar button now and
/// then showed Windows' default icon). Avalonia registers every window's class without an icon and gives the icon only
/// through WM_SETICON / WM_GETICON. When Explorer asks again (its taskbar button made again: Explorer restarted, a DPI
/// or theme change, resuming, a remote session) and the UI thread is busy, its WM_GETICON times out, Explorer takes
/// the class icon, finds none and keeps IDI_APPLICATION. With the class icon set, that fallback is the program's own.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowClassIcon
{
    private const int GclpHIcon = -14;
    private const int GclpHIconSm = -34;
    private const int SmCxIcon = 11;
    private const int SmCxSmIcon = 49;

    private static readonly Lock s_gate = new();

    /// <summary>The icons by size, made once and kept for the program's life (classes keep pointing at them).</summary>
    private static readonly Dictionary<int, nint> s_icons = [];

    /// <summary>The program file that carries the icon; null when this process is not NextCommander (tests).</summary>
    private static readonly string? s_program = Environment.ProcessPath is { } path
        && string.Equals(Path.GetFileNameWithoutExtension(path), "NextCommander", StringComparison.OrdinalIgnoreCase)
            ? path
            : null;

    /// <summary>Sets the class icons (large and small at the window's DPI) of the window's class; quietly nothing on failure.</summary>
    public static void Apply(nint hwnd)
    {
        if (hwnd == 0 || s_program is null)
        {
            return;
        }
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            if (dpi == 0)
            {
                dpi = 96;
            }
            var large = IconOfSize(GetSystemMetricsForDpi(SmCxIcon, dpi));
            var small = IconOfSize(GetSystemMetricsForDpi(SmCxSmIcon, dpi));
            if (large != 0)
            {
                SetClassIcon(hwnd, GclpHIcon, large);
            }
            if (small != 0)
            {
                SetClassIcon(hwnd, GclpHIconSm, small);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // an old Windows without the DPI functions: the window keeps what Avalonia gave it
        }
    }

    private static nint IconOfSize(int size)
    {
        if (size <= 0)
        {
            return 0;
        }
        lock (s_gate)
        {
            if (!s_icons.TryGetValue(size, out var icon))
            {
                var sizes = (uint)(size | (size << 16));
                icon = SHDefExtractIconW(s_program!, 0, 0, out var made, out var alsoMade, sizes) == 0 ? made : 0;
                if (alsoMade != 0)
                {
                    DestroyIcon(alsoMade); // the call makes the small size too: only one is wanted
                }
                s_icons[size] = icon;
            }
            return icon;
        }
    }

    private static void SetClassIcon(nint hwnd, int index, nint icon)
    {
        if (IntPtr.Size == 8)
        {
            _ = SetClassLongPtrW(hwnd, index, icon);
        }
        else
        {
            _ = SetClassLongW(hwnd, index, (int)icon);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    [LibraryImport("user32.dll")]
    private static partial nint SetClassLongPtrW(nint hwnd, int index, nint value);

    [LibraryImport("user32.dll")]
    private static partial int SetClassLongW(nint hwnd, int index, int value);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHDefExtractIconW(string iconFile, int index, uint flags, out nint large, out nint small, uint sizes);
}
