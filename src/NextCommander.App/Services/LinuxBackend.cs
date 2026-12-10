using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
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
        // only a start that asked for it can be Wayland (Avalonia's own detection takes X11); headless windows of the
        // tests, neither X11 nor Wayland, are not taken for Wayland
        IsWayland = Requested && HandleKind != "XID";
        NextCommander.Platform.RemoteDesktopLauncher.WindowsAreX11 = !IsWayland;
        Log.Information("Windowing backend: {Backend} (handle {Handle}; Wayland asked: {Requested}, session: {Session})",
            IsWayland ? "Wayland" : "X11", HandleKind, Requested, Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "?");
        if (Requested && !IsWayland)
        {
            Log.Warning("The native Wayland backend did not start; X11 (XWayland) is used");
        }
    }

    /// <summary>
    /// Wayland's key repeat (user's report, 10 December 2026: one Shift+Del opened the delete question 300 times, and
    /// after the deleting one more said the files were gone). Avalonia.Wayland repeats a held key with a timer of the
    /// window that got it, stopped only by that key's release in the same window; losing the keyboard to a dialog the
    /// key opened does not stop it, so the window kept getting the key: while the dialog was open and after. The
    /// repeat is stopped when a window loses the activation, and a key reaching a window that is not active is dropped.
    /// </summary>
    public static void GuardKeyRepeat(Window window)
    {
        if (!IsWayland)
        {
            return;
        }
        window.Deactivated += (_, _) => StopKeyRepeat(window);
        window.AddHandler(InputElement.KeyDownEvent, (_, e) => DropRepeatOfInactive(window, e), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    /// <summary>
    /// A key going to a window that is not active (a repeat left running): stopped and marked handled. True when
    /// dropped; the main window asks first in its own key handler, which runs before the one added at opening.
    /// </summary>
    public static bool DropRepeatOfInactive(Window window, KeyEventArgs e)
    {
        if (!IsWayland || window.IsActive)
        {
            return false;
        }
        e.Handled = true;
        Log.Information("A key repeating into an inactive window was dropped ({Key}, {Modifiers}); repeat stopped: {Stopped}",
            e.Key, e.KeyModifiers, StopKeyRepeat(window));
        return true;
    }

    private static bool s_repeatUnreachable;

    /// <summary>
    /// Avalonia.Wayland's own StopKeyRepeat of the window's surface (12.1.6: WindowBaseImpl.CurrentSink). A window that
    /// is hidden or closed has no surface (its CurrentSink is null): nothing repeats there, and that is no failure; only
    /// members that are missing are (logged once).
    /// </summary>
    internal static bool StopKeyRepeat(TopLevel window)
    {
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        try
        {
            var impl = typeof(TopLevel).GetProperty("PlatformImpl", all)?.GetValue(window);
            if (impl is null)
            {
                return false; // closed
            }
            var sinkProperty = impl.GetType().GetProperty("CurrentSink", all);
            var sink = sinkProperty?.GetValue(impl);
            if (sinkProperty is not null && sink is null)
            {
                return false; // hidden or closed: no surface, no repeat
            }
            for (var type = sink?.GetType(); type is not null; type = type.BaseType)
            {
                if (type.GetMethod("StopKeyRepeat", all | BindingFlags.DeclaredOnly, Type.EmptyTypes) is { } stop)
                {
                    stop.Invoke(sink, null);
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is TargetInvocationException or MemberAccessException or InvalidOperationException)
        {
            Log.Warning(ex, "Could not stop Wayland's key repeat");
            return false;
        }
        if (!s_repeatUnreachable)
        {
            s_repeatUnreachable = true;
            Log.Warning("Wayland's key repeat cannot be stopped (Avalonia.Wayland changed); held keys may repeat into other windows");
        }
        return false;
    }
}
