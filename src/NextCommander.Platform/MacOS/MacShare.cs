using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// Finder's Share menu (user's request, 19 December 2026): the system's sharing picker (NSSharingServicePicker) for local
/// files, with AirDrop, Messages, Mail, Notes and the sharing extensions installed, shown at a point of a window.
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
    public static bool Show(IntPtr handle, string descriptor, IReadOnlyList<string> paths, double x, double y, double contentHeight)
    {
        if (!OperatingSystem.IsMacOS() || handle == IntPtr.Zero || paths.Count == 0)
        {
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
                return false;
            }
            var items = Send(Class("NSMutableArray"), Sel("array"));
            foreach (var path in paths)
            {
                var url = Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));
                if (url != IntPtr.Zero)
                {
                    Send(items, Sel("addObject:"), url);
                }
            }
            var picker = Send(Send(Class("NSSharingServicePicker"), Sel("alloc")), Sel("initWithItems:"), items);
            if (picker == IntPtr.Zero)
            {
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
            return false;
        }
    }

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
    private static extern void ShowRelative(IntPtr receiver, IntPtr selector, NSRect rect, IntPtr view, nuint edge);
#pragma warning restore SYSLIB1054
}
