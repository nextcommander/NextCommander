using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// Finder's Services menu (user's request, 20 December 2026): "Open in NextCommander" for the selected files and folders
/// (Info.plist's NSServices, message <see cref="Message"/>). The program makes an Objective-C class at run time whose
/// method takes the pasteboard's file URLs and hands their paths to <see cref="Register"/>'s callback, and makes an
/// object of it NSApp's services provider. Called on the main thread.
/// </summary>
public static unsafe class MacServices
{
    /// <summary>NSServices' NSMessage in Info.plist: the selector is "openInNextCommander:userData:error:".</summary>
    public const string Message = "openInNextCommander";

    private static Action<IReadOnlyList<string>>? s_open;
    private static IntPtr s_provider;

    /// <summary>Makes the program the provider of its service; the paths go to <paramref name="open"/> (on the main thread).</summary>
    public static bool Register(Action<IReadOnlyList<string>> open)
    {
        s_open = open;
        if (!OperatingSystem.IsMacOS() || s_provider != IntPtr.Zero)
        {
            return s_provider != IntPtr.Zero;
        }
        try
        {
            var name = Marshal.StringToCoTaskMemUTF8("NCServiceProvider");
            var types = Marshal.StringToCoTaskMemUTF8("v@:@@^@");
            try
            {
                var cls = objc_getClass(name);
                if (cls == IntPtr.Zero)
                {
                    cls = objc_allocateClassPair(objc_getClass(Utf8("NSObject")), name, 0);
                    delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void> method = &OpenFromService;
                    class_addMethod(cls, Sel(Message + ":userData:error:"), (IntPtr)method, types);
                    objc_registerClassPair(cls);
                }
                s_provider = Send(Send(cls, Sel("alloc")), Sel("init"));
                var app = Send(objc_getClass(Utf8("NSApplication")), Sel("sharedApplication"));
                Send(app, Sel("setServicesProvider:"), s_provider);
                NSUpdateDynamicServices();
                return true;
            }
            finally
            {
                Marshal.FreeCoTaskMem(name);
                Marshal.FreeCoTaskMem(types);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    /// <summary>The service's method: the pasteboard's file URLs as paths.</summary>
    [UnmanagedCallersOnly]
    private static void OpenFromService(IntPtr self, IntPtr selector, IntPtr pasteboard, IntPtr userData, IntPtr error)
    {
        try
        {
            var paths = new List<string>();
            var classes = Send(objc_getClass(Utf8("NSArray")), Sel("arrayWithObject:"), objc_getClass(Utf8("NSURL")));
            var urls = Send(pasteboard, Sel("readObjectsForClasses:options:"), classes, IntPtr.Zero);
            var count = urls == IntPtr.Zero ? 0 : (long)Send(urls, Sel("count"));
            for (nuint i = 0; i < (nuint)count; i++)
            {
                var url = SendIndex(urls, Sel("objectAtIndex:"), i);
                var path = Send(url, Sel("path"));
                if (path != IntPtr.Zero && Marshal.PtrToStringUTF8(Send(path, Sel("UTF8String"))) is { Length: > 0 } text)
                {
                    paths.Add(text);
                }
            }
            if (paths.Count > 0)
            {
                s_open?.Invoke(paths);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // never let an exception cross into the Objective-C runtime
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
    private const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";

#pragma warning disable SYSLIB1054 // DllImport: a few calls of the Objective-C runtime
    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName(IntPtr name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, IntPtr name, nuint extraBytes);

    [DllImport(ObjC)]
    private static extern void objc_registerClassPair(IntPtr cls);

    [DllImport(ObjC)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool class_addMethod(IntPtr cls, IntPtr selector, IntPtr implementation, IntPtr types);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(AppKit)]
    private static extern void NSUpdateDynamicServices();
#pragma warning restore SYSLIB1054
}
