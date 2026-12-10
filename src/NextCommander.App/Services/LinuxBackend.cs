using Avalonia;
using Avalonia.Controls;
using NextCommander.Core.Config;
using Serilog;

namespace NextCommander.App.Services;

/// <summary>
/// Linux: the windowing backend. Avalonia's platform detection always takes X11, so a Wayland session runs the program
/// through XWayland, where GNOME does not pass a drag of files out to native Wayland programs (user's report, 8 December
/// 2026). <see cref="AppSettings.UseWayland"/> (on by default since 10 December 2026; FM_WAYLAND=1 / 0 overrides it)
/// starts the native Wayland backend instead, falling back to X11 when no compositor answers.
/// </summary>
internal static class LinuxBackend
{
    /// <summary>Whether this start asked for the native Wayland backend.</summary>
    public static bool Requested { get; private set; }

    /// <summary>Whether the program's windows are native Wayland windows (known once the first window is open).</summary>
    public static bool IsWayland { get; private set; }

    /// <summary>The handle kind of the first window ("XID" for X11), for the log.</summary>
    public static string? HandleKind { get; private set; }

    /// <summary>Whether the native Wayland backend is wanted: Linux, a Wayland session, the setting (or FM_WAYLAND).</summary>
    public static bool Wanted(Func<bool> setting)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return false;
        }
        return Environment.GetEnvironmentVariable("FM_WAYLAND") switch
        {
            "1" or "true" => true,
            "0" or "false" => false,
            _ => setting(),
        };
    }

    /// <summary>The builder with the Wayland backend over the detected one when <paramref name="wayland"/>.</summary>
    public static AppBuilder Apply(AppBuilder builder, bool wayland)
    {
        Requested = wayland;
        return wayland ? builder.UseWaylandWithFallback() : builder;
    }

    /// <summary>Notes which backend the first window got (its handle kind) and turns off what needs X11 windows.</summary>
    public static void Observe(Window window)
    {
        if (!OperatingSystem.IsLinux() || HandleKind is not null)
        {
            return;
        }
        HandleKind = window.TryGetPlatformHandle()?.HandleDescriptor ?? string.Empty;
        IsWayland = HandleKind != "XID";
        NextCommander.Platform.RemoteDesktopLauncher.WindowsAreX11 = !IsWayland;
        Log.Information("Windowing backend: {Backend} (handle {Handle}; Wayland asked: {Requested}, session: {Session})",
            IsWayland ? "Wayland" : "X11", HandleKind, Requested, Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "?");
        if (Requested && !IsWayland)
        {
            Log.Warning("The native Wayland backend did not start; X11 (XWayland) is used");
        }
    }
}
