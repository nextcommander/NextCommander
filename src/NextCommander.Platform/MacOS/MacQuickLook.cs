using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>A key the Quick Look panel hands back to the program (<see cref="MacQuickLook.KeyPressed"/>).</summary>
public enum QuickLookKey
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>
/// The system's Quick Look panel (QLPreviewPanel of Quartz' QuickLookUI) as Finder shows it (user's request, 20 December
/// 2026). The program makes one Objective-C class at run time, <c>NCQuickLookController</c>, which is the panel's data
/// source (<c>numberOfPreviewItemsInPreviewPanel:</c>, <c>previewPanel:previewItemAtIndex:</c> answering NSURLs of
/// <see cref="Show"/>'s paths) and delegate (<c>previewPanel:handleEvent:</c>: the arrow keys go back to the program through
/// <see cref="KeyPressed"/>, so the file list's cursor moves as in Finder; Space and Esc close the panel).
/// <para>
/// The panel looks for a controller in the key window's responder chain when it is shown (<c>acceptsPreviewPanelControl:</c>);
/// without one it complains when a data source is set ("called while the panel has no controller") and may drop it. So
/// the three controller methods are added to the class of NSApp, which ends every responder chain:
/// <c>acceptsPreviewPanelControl:</c> says yes while the program shows the panel, <c>beginPreviewPanelControl:</c> sets the
/// data source and delegate, <c>endPreviewPanelControl:</c> takes them away. <see cref="IsOpen"/> asks the panel whether it is visible (its close button closes it too). The data source
/// and delegate are also set directly after the panel is ordered front, in case another responder took the panel.
/// </para>
/// Everything runs on the main thread (an NSWindow off it aborts the process).
/// </summary>
public static unsafe class MacQuickLook
{
    private const string QuartzPath = "/System/Library/Frameworks/Quartz.framework/Quartz";

    private static readonly List<IntPtr> s_urls = [];
    private static IntPtr s_controller;
    private static bool s_showing;
    private static bool s_appMethods;

    /// <summary>An arrow key pressed in the panel (the program moves its cursor and calls <see cref="Update"/>).</summary>
    public static Action<QuickLookKey>? KeyPressed { get; set; }

    /// <summary>The items the data source answers with (their paths).</summary>
    public static IReadOnlyList<string> Items { get; private set; } = [];

    /// <summary>Whether the panel is on the screen (shown by the program and not closed since).</summary>
    public static bool IsOpen => s_showing && Panel(create: false) is var panel && panel != IntPtr.Zero && (Send(panel, Sel("isVisible")) & 1) == 1;

    /// <summary>
    /// The run-time class's object (the data source and delegate), made the first time; zero off macOS or when the
    /// runtime refuses. The paths it answers with are set by <see cref="SetItems"/>.
    /// </summary>
    public static IntPtr Controller()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return IntPtr.Zero;
        }
        if (s_controller != IntPtr.Zero)
        {
            return s_controller;
        }
        try
        {
            var cls = objc_getClass(Utf8("NCQuickLookController"));
            if (cls == IntPtr.Zero)
            {
                cls = objc_allocateClassPair(objc_getClass(Utf8("NSObject")), Utf8("NCQuickLookController"), 0);
                if (cls == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }
                delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint> count = &NumberOfItems;
                delegate* unmanaged<IntPtr, IntPtr, IntPtr, nint, IntPtr> item = &ItemAt;
                delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, byte> handle = &HandleEvent;
                class_addMethod(cls, Sel("numberOfPreviewItemsInPreviewPanel:"), (IntPtr)count, Utf8("q@:@"));
                class_addMethod(cls, Sel("previewPanel:previewItemAtIndex:"), (IntPtr)item, Utf8("@@:@q"));
                class_addMethod(cls, Sel("previewPanel:handleEvent:"), (IntPtr)handle, Utf8("B@:@@"));
                LoadQuartz();
                foreach (var protocol in new[] { "QLPreviewPanelDataSource", "QLPreviewPanelDelegate" })
                {
                    if (objc_getProtocol(Utf8(protocol)) is var p && p != IntPtr.Zero)
                    {
                        class_addProtocol(cls, p);
                    }
                }
                objc_registerClassPair(cls);
            }
            s_controller = Send(Send(cls, Sel("alloc")), Sel("init"));
            return s_controller;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>The paths the data source answers with: file URLs retained until the next call.</summary>
    public static void SetItems(IReadOnlyList<string> paths)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        foreach (var old in s_urls)
        {
            Send(old, Sel("release"));
        }
        s_urls.Clear();
        foreach (var path in paths)
        {
            var url = Send(objc_getClass(Utf8("NSURL")), Sel("fileURLWithPath:"), NSString(path));
            if (url != IntPtr.Zero)
            {
                Send(url, Sel("retain"));
                s_urls.Add(url);
            }
        }
        Items = [.. paths];
    }

    /// <summary>Shows the panel with <paramref name="paths"/>, at the item <paramref name="index"/>; whether it was shown.</summary>
    public static bool Show(IReadOnlyList<string> paths, int index)
    {
        if (!OperatingSystem.IsMacOS() || paths.Count == 0 || Controller() == IntPtr.Zero)
        {
            return false;
        }
        try
        {
            AddControllerMethodsToApp();
            SetItems(paths);
            var panel = Panel(create: true);
            if (panel == IntPtr.Zero)
            {
                return false;
            }
            s_showing = true;
            Send(panel, Sel("updateController"));
            Send(panel, Sel("makeKeyAndOrderFront:"), IntPtr.Zero);
            UseController(panel);
            Send(panel, Sel("reloadData"));
            SendIndex(panel, Sel("setCurrentPreviewItemIndex:"), Math.Clamp(index, 0, paths.Count - 1));
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            s_showing = false;
            return false;
        }
    }

    /// <summary>The open panel shows <paramref name="paths"/> at <paramref name="index"/> (the cursor moved); nothing when it is closed.</summary>
    public static void Update(IReadOnlyList<string> paths, int index)
    {
        if (!IsOpen || paths.Count == 0)
        {
            return;
        }
        var panel = Panel(create: false);
        if (!paths.SequenceEqual(Items))
        {
            SetItems(paths);
            UseController(panel);
            Send(panel, Sel("reloadData"));
        }
        SendIndex(panel, Sel("setCurrentPreviewItemIndex:"), Math.Clamp(index, 0, paths.Count - 1));
    }

    /// <summary>Closes the panel.</summary>
    public static void Close()
    {
        if (!OperatingSystem.IsMacOS() || Panel(create: false) is var panel && panel == IntPtr.Zero)
        {
            return;
        }
        Send(panel, Sel("orderOut:"), IntPtr.Zero);
        Ended();
    }

    private static void Ended() => s_showing = false;

    /// <summary>The shared panel, or zero (only made when <paramref name="create"/>: asking makes it).</summary>
    private static IntPtr Panel(bool create)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return IntPtr.Zero;
        }
        LoadQuartz();
        var cls = objc_getClass(Utf8("QLPreviewPanel"));
        if (cls == IntPtr.Zero || (!create && (Send(cls, Sel("sharedPreviewPanelExists")) & 1) != 1))
        {
            return IntPtr.Zero;
        }
        return Send(cls, Sel("sharedPreviewPanel"));
    }

    private static void UseController(IntPtr panel)
    {
        if (panel == IntPtr.Zero || s_controller == IntPtr.Zero)
        {
            return;
        }
        if (Send(panel, Sel("dataSource")) != s_controller)
        {
            Send(panel, Sel("setDataSource:"), s_controller);
        }
        if (Send(panel, Sel("delegate")) != s_controller)
        {
            Send(panel, Sel("setDelegate:"), s_controller);
        }
    }

    private static bool s_quartz;

    private static void LoadQuartz()
    {
        if (!s_quartz)
        {
            s_quartz = true;
            NativeLibrary.TryLoad(QuartzPath, out _);
        }
    }

    /// <summary>The controller methods on NSApp's class (see the class's remarks); once.</summary>
    private static void AddControllerMethodsToApp()
    {
        if (s_appMethods)
        {
            return;
        }
        s_appMethods = true;
        var app = Send(objc_getClass(Utf8("NSApplication")), Sel("sharedApplication"));
        if (app == IntPtr.Zero)
        {
            return;
        }
        var cls = object_getClass(app);
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, byte> accepts = &AcceptsControl;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> begin = &BeginControl;
        delegate* unmanaged<IntPtr, IntPtr, IntPtr, void> end = &EndControl;
        // class_addMethod refuses a selector the class has itself (another controller there wins)
        class_addMethod(cls, Sel("acceptsPreviewPanelControl:"), (IntPtr)accepts, Utf8("B@:@"));
        class_addMethod(cls, Sel("beginPreviewPanelControl:"), (IntPtr)begin, Utf8("v@:@"));
        class_addMethod(cls, Sel("endPreviewPanelControl:"), (IntPtr)end, Utf8("v@:@"));
    }

    [UnmanagedCallersOnly]
    private static nint NumberOfItems(IntPtr self, IntPtr selector, IntPtr panel) => s_urls.Count;

    [UnmanagedCallersOnly]
    private static IntPtr ItemAt(IntPtr self, IntPtr selector, IntPtr panel, nint index) =>
        index >= 0 && index < s_urls.Count ? s_urls[(int)index] : IntPtr.Zero;

    [UnmanagedCallersOnly]
    private static byte HandleEvent(IntPtr self, IntPtr selector, IntPtr panel, IntPtr nsEvent)
    {
        try
        {
            if (nsEvent == IntPtr.Zero || Send(nsEvent, Sel("type")) != 10) // NSEventTypeKeyDown
            {
                return 0;
            }
            var modifiers = (ulong)Send(nsEvent, Sel("modifierFlags")) & 0x1E0000; // Shift, Control, Option, Command
            if (modifiers != 0)
            {
                return 0;
            }
            var code = (long)Send(nsEvent, Sel("keyCode")) & 0xFFFF;
            QuickLookKey? key = code switch
            {
                126 => QuickLookKey.Up,
                125 => QuickLookKey.Down,
                123 => QuickLookKey.Left,
                124 => QuickLookKey.Right,
                _ => null,
            };
            if (key is { } arrow)
            {
                KeyPressed?.Invoke(arrow);
                return 1;
            }
            if (code is 49 or 53) // Space, Esc
            {
                Send(panel, Sel("orderOut:"), IntPtr.Zero);
                Ended();
                return 1;
            }
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return 0; // never let an exception cross into the Objective-C runtime
        }
    }

    [UnmanagedCallersOnly]
    private static byte AcceptsControl(IntPtr self, IntPtr selector, IntPtr panel) => s_showing ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly]
    private static void BeginControl(IntPtr self, IntPtr selector, IntPtr panel)
    {
        try
        {
            UseController(panel);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // never cross into the runtime
        }
    }

    [UnmanagedCallersOnly]
    private static void EndControl(IntPtr self, IntPtr selector, IntPtr panel)
    {
        try
        {
            if (panel != IntPtr.Zero)
            {
                Send(panel, Sel("setDataSource:"), IntPtr.Zero);
                Send(panel, Sel("setDelegate:"), IntPtr.Zero);
            }
            // not Ended(): the panel ends a controller's control also when another window becomes key, and asks
            // the new chain again (NSApp is in it: still ours while shown)
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // never cross into the runtime
        }
    }

    private static IntPtr NSString(string text)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return Send(objc_getClass(Utf8("NSString")), Sel("stringWithUTF8String:"), utf8);
        }
        finally
        {
            Marshal.FreeCoTaskMem(utf8);
        }
    }

    private static readonly Dictionary<string, IntPtr> s_strings = [];

    /// <summary>A UTF-8 copy of the text kept for the program's life (class and selector names are few).</summary>
    private static IntPtr Utf8(string text)
    {
        lock (s_strings)
        {
            if (!s_strings.TryGetValue(text, out var pointer))
            {
                pointer = Marshal.StringToCoTaskMemUTF8(text);
                s_strings[text] = pointer;
            }
            return pointer;
        }
    }

    private static IntPtr Sel(string name) => sel_registerName(Utf8(name));

    private const string ObjC = "/usr/lib/libobjc.A.dylib";

#pragma warning disable SYSLIB1054 // DllImport: a few calls of the Objective-C runtime
    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_getProtocol(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr object_getClass(IntPtr instance);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, IntPtr name, nuint extraBytes);

    [DllImport(ObjC)]
    private static extern void objc_registerClassPair(IntPtr cls);

    [DllImport(ObjC)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addMethod(IntPtr cls, IntPtr selector, IntPtr implementation, IntPtr types);

    [DllImport(ObjC)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addProtocol(IntPtr cls, IntPtr protocol);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendIndex(IntPtr receiver, IntPtr selector, nint index);
#pragma warning restore SYSLIB1054
}
