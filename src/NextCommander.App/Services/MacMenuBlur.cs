using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace NextCommander.App.Services;

/// <summary>
/// The system's blur behind a menu's window (macOS look; user's report, 12 December 2026: the menus were not see-through).
/// Avalonia's popups on macOS take no transparency (their ActualTransparencyLevel stays None), so the popup's NSWindow is
/// made see-through here and the blur view Avalonia keeps in its content view (hidden while there is no transparency) is
/// shown with the menu material, the box drawing the opaque background hidden.
/// </summary>
internal static class MacMenuBlur
{
    /// <summary>What happened at the last menu (tests and the log).</summary>
    internal static string? LastResult { get; private set; }

    public static void Apply(TopLevel top, double cornerRadius)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            var handle = top.TryGetPlatformHandle();
            if (handle is null)
            {
                LastResult = "no handle";
                return;
            }
            var window = handle.HandleDescriptor switch
            {
                "NSWindow" => handle.Handle,
                "NSView" => Send(handle.Handle, Sel("window")),
                _ => IntPtr.Zero,
            };
            if (window == IntPtr.Zero)
            {
                LastResult = "no window: " + handle.HandleDescriptor;
                return;
            }
            var content = Send(window, Sel("contentView"));
            if (content == IntPtr.Zero)
            {
                LastResult = "no content view";
                return;
            }
            SendBool(window, Sel("setOpaque:"), false);
            Send(window, Sel("setBackgroundColor:"), Send(Class("NSColor"), Sel("clearColor")));
            // Avalonia's content view holds its own blur view (hidden while the popup has no transparency) and a box
            // drawing the opaque background: the blur shown with the menu material, the box hidden
            var subviews = Send(content, Sel("subviews"));
            var count = (long)Send(subviews, Sel("count"));
            for (var i = 0L; i < count; i++)
            {
                var view = SendIndex(subviews, Sel("objectAtIndex:"), (nuint)i);
                if (IsKind(view, "NSBox"))
                {
                    SendBool(view, Sel("setHidden:"), true);
                }
                else if (IsKind(view, "NSVisualEffectView"))
                {
                    // the first is Avalonia's blur behind (hidden), a later one the title bar's material; both shown
                    // active (an inactive one is drawn as a plain gray: the popup's window is never the key window)
                    SendBool(view, Sel("setHidden:"), false);
                    SendLong(view, Sel("setMaterial:"), 5); // NSVisualEffectMaterialMenu
                    SendLong(view, Sel("setBlendingMode:"), 0); // behind the window
                    SendLong(view, Sel("setState:"), 1); // always active
                    SendBool(view, Sel("setWantsLayer:"), true);
                    var layer = Send(view, Sel("layer"));
                    if (layer != IntPtr.Zero)
                    {
                        SendDouble(layer, Sel("setCornerRadius:"), cornerRadius);
                        SendBool(layer, Sel("setMasksToBounds:"), true);
                    }
                }
            }
            MakeClear(content);
            Send(window, Sel("invalidateShadow"));
            LastResult = "blurred";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            LastResult = ex.Message;
        }
    }

    /// <summary>The content view and its layers not opaque, so what is not drawn shows the blur.</summary>
    private static void MakeClear(IntPtr view)
    {
        SendBool(view, Sel("setWantsLayer:"), true);
        var layer = Send(view, Sel("layer"));
        if (layer != IntPtr.Zero)
        {
            SendBool(layer, Sel("setOpaque:"), false);
            var sublayers = Send(layer, Sel("sublayers"));
            var count = sublayers == IntPtr.Zero ? 0 : (long)Send(sublayers, Sel("count"));
            for (var i = 0L; i < count; i++)
            {
                SendBool(SendIndex(sublayers, Sel("objectAtIndex:"), (nuint)i), Sel("setOpaque:"), false);
            }
        }
    }

    private static bool IsKind(IntPtr o, string cls) => ((long)Send(o, Sel("isKindOfClass:"), Class(cls)) & 1) == 1;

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

#pragma warning disable SYSLIB1054 // DllImport: a few calls of the Objective-C runtime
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
    private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendLong(IntPtr receiver, IntPtr selector, long value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendDouble(IntPtr receiver, IntPtr selector, double value);

#pragma warning restore SYSLIB1054
}
