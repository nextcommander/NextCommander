using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

/// <summary>
/// The "Kind" Finder shows for a file ("PDF document", "Folder", "Application"), in the system's language, from the
/// Uniform Type Identifiers framework (UTType's localizedDescription); cached per extension. Null off macOS or when the
/// system has no description (the caller falls back to the program's own kinds).
/// </summary>
public static class MacKinds
{
    private static readonly ConcurrentDictionary<string, string?> s_cache = new(StringComparer.OrdinalIgnoreCase);

    private static int s_loaded;

    private static bool s_available;

    /// <summary>The kind of <paramref name="entry"/>, or null.</summary>
    public static string? Of(VfsEntry entry)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }
        string key;
        if (entry.IsDirectory)
        {
            // VfsEntry.Extension is empty for folders: a bundle's extension comes from its name
            var bundle = Path.GetExtension(entry.Name).TrimStart('.');
            key = bundle.Equals("app", StringComparison.OrdinalIgnoreCase) ? "id:com.apple.application-bundle"
                : bundle.Length > 0 && Icons.MacFolderIcons.BundleExtensions.Contains(bundle) ? "ext:" + bundle
                : "id:public.folder";
        }
        else
        {
            key = entry.Extension.Length == 0 ? "id:public.data" : "ext:" + entry.Extension;
        }
        return s_cache.GetOrAdd(key, Describe);
    }

    private static string? Describe(string key)
    {
        if (!Load())
        {
            return null;
        }
        var pool = objc_autoreleasePoolPush();
        try
        {
            var text = WithUtf8(key[(key.IndexOf(':') + 1)..], p => Send(Class("NSString"), Sel("stringWithUTF8String:"), p));
            var type = key.StartsWith("id:", StringComparison.Ordinal)
                ? Send(Class("UTType"), Sel("typeWithIdentifier:"), text)
                : Send(Class("UTType"), Sel("typeWithFilenameExtension:"), text);
            if (type == IntPtr.Zero)
            {
                return null;
            }
            var description = Send(type, Sel("localizedDescription"));
            if (description == IntPtr.Zero)
            {
                return null;
            }
            var utf8 = Send(description, Sel("UTF8String"));
            var result = utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
            // some descriptions come in lower case ("folder"): Finder's column starts with a capital
            return string.IsNullOrWhiteSpace(result) ? null
                : char.ToUpper(result[0], System.Globalization.CultureInfo.CurrentCulture) + result[1..];
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    private static bool Load()
    {
        if (Interlocked.Exchange(ref s_loaded, 1) == 0)
        {
            s_available = NativeLibrary.TryLoad("/System/Library/Frameworks/UniformTypeIdentifiers.framework/UniformTypeIdentifiers", out _)
                && Class("UTType") != IntPtr.Zero;
        }
        return s_available;
    }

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
#pragma warning restore SYSLIB1054
}
