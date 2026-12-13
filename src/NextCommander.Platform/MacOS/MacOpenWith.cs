using System.Runtime.InteropServices;
using NextCommander.Platform.OpenWith;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// Finder's "Open With" list: NSWorkspace's apps for each file (<c>URLsForApplicationsToOpenURL:</c>, macOS 12) and the
/// default one (<c>URLForApplicationToOpenURL:</c>), named as Finder names them (NSFileManager's displayNameAtPath:).
/// </summary>
internal static class MacOpenWith
{
    /// <summary>The apps opening every one of <paramref name="paths"/>; empty when AppKit cannot be asked.</summary>
    public static IReadOnlyList<OpenWithApp> AppsFor(IReadOnlyList<string> paths)
    {
        try
        {
            if (!s_appKit.Value)
            {
                return [];
            }
            return OpenWithApp.Common(paths.Select(AppsFor).ToList(), StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return [];
        }
    }

    /// <summary>AppKit loaded (NSWorkspace lives there; the window has it already, a process without one not).</summary>
    private static readonly Lazy<bool> s_appKit = new(() => NativeLibrary.TryLoad("/System/Library/Frameworks/AppKit.framework/AppKit", out _));

    private static IReadOnlyList<OpenWithApp> AppsFor(string path)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var workspace = Send(Class("NSWorkspace"), Sel("sharedWorkspace"));
            var url = Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));
            if (workspace == IntPtr.Zero || url == IntPtr.Zero)
            {
                return [];
            }
            var defaultApp = PathOf(Send(workspace, Sel("URLForApplicationToOpenURL:"), url));
            var apps = Send(workspace, Sel("URLsForApplicationsToOpenURL:"), url);
            var fileManager = Send(Class("NSFileManager"), Sel("defaultManager"));
            var result = new List<OpenWithApp>();
            var count = apps == IntPtr.Zero ? 0 : (int)SendCount(apps, Sel("count"));
            for (var i = 0; i < count; i++)
            {
                if (PathOf(SendIndex(apps, Sel("objectAtIndex:"), (nuint)i)) is not { } app || InTrash(app))
                {
                    continue;
                }
                var name = Text(Send(fileManager, Sel("displayNameAtPath:"), NSString(app))) ?? Path.GetFileName(app);
                if (name.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^4];
                }
                result.Add(new OpenWithApp(name, app, app == defaultApp, app));
            }
            return result;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    /// <summary>Apps in the Trash are left out, as Finder does.</summary>
    private static bool InTrash(string app) =>
        app.Contains("/.Trash/", StringComparison.Ordinal) || app.Contains("/.Trashes/", StringComparison.Ordinal);

    private static string? PathOf(IntPtr url) => url == IntPtr.Zero ? null : Text(Send(url, Sel("path")));

    private static string? Text(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero)
        {
            return null;
        }
        var utf8 = Send(nsString, Sel("UTF8String"));
        return utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
    }

    private static IntPtr NSString(string text) => WithUtf8(text, p => Send(Class("NSString"), Sel("stringWithUTF8String:"), p));

    private static IntPtr Class(string name) => WithUtf8(name, objc_getClass);

    private static IntPtr Sel(string name) => WithUtf8(name, sel_registerName);

    private static IntPtr WithUtf8(string text, Func<IntPtr, IntPtr> call)
    {
        var utf8 = Marshal.StringToCoTaskMemUTF8(text);
        try
        {
            return call(utf8);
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

    [DllImport(ObjC)]
    private static extern IntPtr objc_autoreleasePoolPush();

    [DllImport(ObjC)]
    private static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nuint SendCount(IntPtr receiver, IntPtr selector);
#pragma warning restore SYSLIB1054
}
