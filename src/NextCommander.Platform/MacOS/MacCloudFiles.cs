using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// iCloud Drive's Download Now and Remove Download (user's request, 19 December 2026), as Finder's: NSFileManager's
/// startDownloadingUbiquitousItemAtURL: / evictUbiquitousItemAtURL:, which serve iCloud Drive and the File Provider
/// clients (OneDrive, Dropbox, Google Drive in ~/Library/CloudStorage) alike. Whether a file is only in the cloud is
/// read with the listing (<c>CloudFlags.IsDataless</c>).
/// </summary>
public static class MacCloudFiles
{
    private static readonly Lazy<bool> s_foundation = new(() => NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _));

    /// <summary>The file or folder is kept by iCloud Drive or another cloud client (NSURLIsUbiquitousItemKey).</summary>
    public static bool IsInCloud(string path)
    {
        if (!OperatingSystem.IsMacOS() || !s_foundation.Value)
        {
            return false;
        }
        try
        {
            var url = Url(path);
            if (url == IntPtr.Zero || !GetResource(url, Sel("getResourceValue:forKey:error:"), out var value, NSString("NSURLIsUbiquitousItemKey"), IntPtr.Zero) || value == IntPtr.Zero)
            {
                return false;
            }
            return SendBool(value, Sel("boolValue"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    /// <summary>The system is downloading the item from the cloud now (NSURLUbiquitousItemIsDownloadingKey).</summary>
    public static bool IsDownloading(string path) => BoolResource(path, "NSURLUbiquitousItemIsDownloadingKey");

    private static bool BoolResource(string path, string key)
    {
        if (!OperatingSystem.IsMacOS() || !s_foundation.Value)
        {
            return false;
        }
        try
        {
            var url = Url(path);
            if (url == IntPtr.Zero || !GetResource(url, Sel("getResourceValue:forKey:error:"), out var value, NSString(key), IntPtr.Zero) || value == IntPtr.Zero)
            {
                return false;
            }
            return SendBool(value, Sel("boolValue"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    /// <summary>Starts downloading the file or folder from the cloud (it arrives in the background); the system's error, or null.</summary>
    public static string? Download(string path) => Call(path, "startDownloadingUbiquitousItemAtURL:error:");

    /// <summary>Removes the downloaded copy, keeping the file in the cloud; the system's error, or null.</summary>
    public static string? RemoveDownload(string path) => Call(path, "evictUbiquitousItemAtURL:error:");

    private static string? Call(string path, string selector)
    {
        if (!OperatingSystem.IsMacOS() || !s_foundation.Value)
        {
            return "Not available on this system.";
        }
        try
        {
            var url = Url(path);
            var manager = Send(Class("NSFileManager"), Sel("defaultManager"));
            if (url == IntPtr.Zero || manager == IntPtr.Zero)
            {
                return "Not available on this system.";
            }
            if (SendWithError(manager, Sel(selector), url, out var error))
            {
                return null;
            }
            return error == IntPtr.Zero ? "The system refused." : Text(Send(error, Sel("localizedDescription"))) ?? "The system refused.";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return ex.Message;
        }
    }

    private static IntPtr Url(string path) => Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));

    private static string? Text(IntPtr nsString) =>
        nsString == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(Send(nsString, Sel("UTF8String")));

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
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendBool(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendWithError(IntPtr receiver, IntPtr selector, IntPtr argument, out IntPtr error);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool GetResource(IntPtr receiver, IntPtr selector, out IntPtr value, IntPtr key, IntPtr error);
#pragma warning restore SYSLIB1054
}
