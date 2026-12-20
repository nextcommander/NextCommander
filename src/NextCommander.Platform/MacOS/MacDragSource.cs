using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// Lets files dragged out of the program reach applications that only take a "generic" drag (user's report, 20 December
/// 2026: VLC refused a video dragged from a panel). Avalonia.Native's drag source (<c>AvnDndSource</c>) offers exactly the
/// operations the drag was started with (copy, move, link); VLC's drop view, like other older Cocoa views, accepts a drag
/// only when its mask holds <c>NSDragOperationGeneric</c>, which Finder's drags always do. So the source's
/// <c>draggingSession:sourceOperationMaskForDraggingContext:</c> is wrapped once at run time: outside the application it
/// adds Generic to what Avalonia answers; inside it answers as before.
/// </summary>
public static unsafe class MacDragSource
{
    private const nuint DragOperationGeneric = 4;
    private const nint OutsideApplication = 0; // NSDraggingContextOutsideApplication

    private static delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint, nuint> s_original;
    private static int s_done;

    /// <summary>Wraps the drag source once; false when there is none (not macOS, or not Avalonia.Native: the tests).</summary>
    public static bool AllowGenericOutside()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }
        if (Interlocked.Exchange(ref s_done, 1) != 0)
        {
            return s_original != null;
        }
        try
        {
            var name = Marshal.StringToCoTaskMemUTF8("AvnDndSource");
            var selector = Marshal.StringToCoTaskMemUTF8("draggingSession:sourceOperationMaskForDraggingContext:");
            var cls = objc_getClass(name);
            if (cls == IntPtr.Zero)
            {
                return false;
            }
            var method = class_getInstanceMethod(cls, sel_registerName(selector));
            if (method == IntPtr.Zero)
            {
                return false;
            }
            delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint, nuint> mask = &Mask;
            s_original = (delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint, nuint>)method_setImplementation(method, (IntPtr)mask);
            return s_original != null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    [UnmanagedCallersOnly]
    private static nuint Mask(IntPtr self, IntPtr selector, IntPtr session, nint context)
    {
        var mask = s_original(self, selector, session, context);
        return context == OutsideApplication && mask != 0 ? mask | DragOperationGeneric : mask;
    }

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

#pragma warning disable SYSLIB1054 // DllImport: a few calls of the Objective-C runtime
    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr class_getInstanceMethod(IntPtr cls, IntPtr selector);

    [DllImport(ObjC)]
    private static extern IntPtr method_setImplementation(IntPtr method, IntPtr implementation);
#pragma warning restore SYSLIB1054
}
