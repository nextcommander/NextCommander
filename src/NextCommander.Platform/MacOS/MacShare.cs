using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// Finder's Share menu (user's request, 19 December 2026): the services that can share local files (AirDrop, Messages,
/// Mail, Notes and the sharing extensions installed) for a submenu, and the system's sharing picker
/// (NSSharingServicePicker) shown at a point of a window.
/// </summary>
public static class MacShare
{
    // the last picker, released when the next one is shown (it has to live while its menu is open)
    private static IntPtr s_picker;

    /// <summary>
    /// Shows the picker for <paramref name="paths"/> below the point (<paramref name="x"/>, <paramref name="y"/>), in
    /// points from the top left of the window's content (<paramref name="contentHeight"/> high).
    /// </summary>
    /// <param name="handle">The window's native handle: an NSView, or an NSWindow (its content view is used).</param>
    /// <param name="descriptor">The handle's kind ("NSView" / "NSWindow").</param>
    /// <returns>Whether the picker was shown.</returns>
    /// <summary>Why the last <see cref="Show"/> returned false (user's report, 20 December 2026: the reason was not told).</summary>
    public static string? LastProblem { get; private set; }

    public static bool Show(IntPtr handle, string descriptor, IReadOnlyList<string> paths, double x, double y, double contentHeight)
    {
        LastProblem = null;
        if (!OperatingSystem.IsMacOS() || handle == IntPtr.Zero || paths.Count == 0)
        {
            LastProblem = handle == IntPtr.Zero ? "no window" : paths.Count == 0 ? "no files" : "not macOS";
            return false;
        }
        try
        {
            var view = descriptor switch
            {
                "NSView" => handle,
                "NSWindow" => Send(handle, Sel("contentView")),
                _ => IntPtr.Zero,
            };
            if (view == IntPtr.Zero)
            {
                LastProblem = $"no view of the window ({descriptor})";
                return false;
            }
            var items = Urls(paths);
            var picker = Send(Send(Class("NSSharingServicePicker"), Sel("alloc")), Sel("initWithItems:"), items);
            if (picker == IntPtr.Zero)
            {
                LastProblem = "NSSharingServicePicker could not be made";
                return false;
            }
            if (s_picker != IntPtr.Zero)
            {
                Send(s_picker, Sel("release"));
            }
            s_picker = picker;
            // a view's y grows upwards unless it is flipped
            var flipped = ((long)Send(view, Sel("isFlipped")) & 1) == 1;
            var rect = new NSRect(x, flipped ? y : contentHeight - y, 1, 1);
            ShowRelative(picker, Sel("showRelativeToRect:ofView:preferredEdge:"), rect, view, flipped ? 3u : 1u); // below the point
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            LastProblem = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    // the services of the last list, retained until the next list (a menu item may be chosen while its menu is open)
    private static readonly List<IntPtr> s_services = [];

    /// <summary>
    /// The services that can share <paramref name="paths"/>, as Finder's Share submenu lists them (AirDrop, Mail,
    /// Messages ...); empty off macOS. The services of an earlier list can no longer be used.
    /// </summary>
    public static IReadOnlyList<MacShareService> Services(IReadOnlyList<string> paths)
    {
        if (!OperatingSystem.IsMacOS() || paths.Count == 0)
        {
            return [];
        }
        try
        {
            foreach (var old in s_services)
            {
                Send(old, Sel("release"));
            }
            s_services.Clear();
            // sharingServicesForItems: is deprecated in favor of the picker's own menu, which a menu of another
            // toolkit cannot hold; it still answers with the same services
            var services = Send(Class("NSSharingService"), Sel("sharingServicesForItems:"), Urls(paths));
            var count = services == IntPtr.Zero ? 0 : (long)Send(services, Sel("count"));
            var list = new List<MacShareService>();
            for (long i = 0; i < count; i++)
            {
                var service = SendIndex(services, Sel("objectAtIndex:"), (nuint)i);
                if (service == IntPtr.Zero || Text(Send(service, Sel("menuItemTitle"))) is not { Length: > 0 } title)
                {
                    continue;
                }
                Send(service, Sel("retain"));
                s_services.Add(service);
                list.Add(new MacShareService(title, Send(service, Sel("image")), service));
            }
            return list;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return [];
        }
    }

    /// <summary>Shares <paramref name="paths"/> with a service of the last list; whether it took them.</summary>
    public static bool Share(MacShareService service, IReadOnlyList<string> paths)
    {
        if (!OperatingSystem.IsMacOS() || !s_services.Contains(service.Handle) || paths.Count == 0)
        {
            return false;
        }
        var items = Urls(paths);
        if (((long)Send(service.Handle, Sel("canPerformWithItems:"), items) & 1) != 1)
        {
            return false;
        }
        Send(service.Handle, Sel("performWithItems:"), items);
        return true;
    }

    // the AirDrop service, retained while it shows its window (AppKit keeps no reference of its own)
    private static IntPtr s_airDrop;

    /// <summary>
    /// Sends <paramref name="paths"/> with AirDrop (user's request, 20 December 2026): the system's AirDrop window with
    /// the devices nearby, as Finder's Share > AirDrop; whether it took them.
    /// </summary>
    public static bool AirDrop(IReadOnlyList<string> paths)
    {
        if (!OperatingSystem.IsMacOS() || paths.Count == 0)
        {
            return false;
        }
        try
        {
            // NSSharingServiceNameSendViaAirDrop
            var service = Send(Class("NSSharingService"), Sel("sharingServiceNamed:"), NSString("com.apple.share.AirDrop.send"));
            if (service == IntPtr.Zero)
            {
                return false;
            }
            var items = Urls(paths);
            if (((long)Send(service, Sel("canPerformWithItems:"), items) & 1) != 1)
            {
                return false;
            }
            Send(service, Sel("retain"));
            if (s_airDrop != IntPtr.Zero)
            {
                Send(s_airDrop, Sel("release"));
            }
            s_airDrop = service;
            Send(service, Sel("performWithItems:"), items);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    private static IntPtr Urls(IReadOnlyList<string> paths)
    {
        var items = Send(Class("NSMutableArray"), Sel("array"));
        foreach (var path in paths)
        {
            var url = Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));
            if (url != IntPtr.Zero)
            {
                Send(items, Sel("addObject:"), url);
            }
        }
        return items;
    }

    private static string? Text(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(nsString, Sel("UTF8String")));

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct NSRect(double X, double Y, double Width, double Height);

    private static IntPtr NSString(string text)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return Send(Class("NSString"), Sel("stringWithUTF8String:"), utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private static IntPtr Class(string name)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            return objc_getClass(utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private static IntPtr Sel(string name)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            return sel_registerName(utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

#pragma warning disable SYSLIB1054 // DllImport: a few calls of the Objective-C runtime (a struct argument)
    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(IntPtr name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void ShowRelative(IntPtr receiver, IntPtr selector, NSRect rect, IntPtr view, nuint edge);
#pragma warning restore SYSLIB1054
}

/// <summary>A service of <see cref="MacShare.Services"/>: its name as the system shows it and its picture (an NSImage).</summary>
public sealed record MacShareService(string Title, IntPtr Image, IntPtr Handle);
