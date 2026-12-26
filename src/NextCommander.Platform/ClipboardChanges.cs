using System.Runtime.InteropServices;

namespace NextCommander.Platform;

/// <summary>
/// A number that changes whenever the system's clipboard gets new contents, read without reading the contents
/// (user's request, 20 December 2026: the clipboard history takes what other programs copy): Windows' clipboard
/// sequence number, macOS' pasteboard change count; null where the system has none (Linux), which watches by the
/// contents instead.
/// </summary>
public static partial class ClipboardChanges
{
    private static bool s_macFailed;

    /// <summary>The current change number, or null when the system gives none.</summary>
    public static long? Count()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return GetClipboardSequenceNumber();
            }
            if (OperatingSystem.IsMacOS() && !s_macFailed)
            {
                return MacChangeCount();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            s_macFailed = true;
        }
        return null;
    }

    private static long MacChangeCount()
    {
        var pasteboard = Send(objc_getClass("NSPasteboard"), sel_registerName("generalPasteboard"));
        return pasteboard == IntPtr.Zero ? 0 : SendInteger(pasteboard, sel_registerName("changeCount"));
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetClipboardSequenceNumber();

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport(ObjC, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport(ObjC, EntryPoint = "objc_msgSend")]
    private static partial nint SendInteger(IntPtr receiver, IntPtr selector);
}
