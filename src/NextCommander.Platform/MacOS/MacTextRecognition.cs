using System.Runtime.InteropServices;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// The text in a picture through macOS' Vision framework (user's request, 19 December 2026), offline as Live Text:
/// VNRecognizeTextRequest at the accurate level with language correction and the language found by itself, run by a
/// VNImageRequestHandler on the file (JPEG, PNG, HEIC, TIFF ... whatever ImageIO reads); the lines top to bottom.
/// </summary>
public static class MacTextRecognition
{
    private static readonly Lazy<bool> s_vision = new(() =>
        NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _)
        && NativeLibrary.TryLoad("/System/Library/Frameworks/Vision.framework/Vision", out _));

    public static bool Available => OperatingSystem.IsMacOS() && s_vision.Value && Class("VNRecognizeTextRequest") != IntPtr.Zero;

    /// <summary>The picture's text, a line per piece of text Vision found (empty when none); null when it could not be read.</summary>
    public static string? Recognize(string path)
    {
        if (!Available)
        {
            return null;
        }
        var pool = objc_autoreleasePoolPush();
        IntPtr request = IntPtr.Zero, handler = IntPtr.Zero;
        try
        {
            request = Send(Send(Class("VNRecognizeTextRequest"), Sel("alloc")), Sel("init"));
            SendLong(request, Sel("setRecognitionLevel:"), 0); // VNRequestTextRecognitionLevelAccurate
            SendBoolArgument(request, Sel("setUsesLanguageCorrection:"), true);
            if (SendBool(request, Sel("respondsToSelector:"), Sel("setAutomaticallyDetectsLanguage:")))
            {
                SendBoolArgument(request, Sel("setAutomaticallyDetectsLanguage:"), true);
            }
            var url = Send(Class("NSURL"), Sel("fileURLWithPath:"), NSString(path));
            var options = Send(Class("NSDictionary"), Sel("dictionary"));
            handler = Send(Send(Class("VNImageRequestHandler"), Sel("alloc")), Sel("initWithURL:options:"), url, options);
            var requests = Send(Class("NSArray"), Sel("arrayWithObject:"), request);
            if (handler == IntPtr.Zero || !SendWithError(handler, Sel("performRequests:error:"), requests, out _))
            {
                return null;
            }
            var results = Send(request, Sel("results"));
            var lines = new List<string>();
            var count = results == IntPtr.Zero ? 0 : SendCount(results, Sel("count"));
            for (nuint i = 0; i < count; i++)
            {
                var observation = SendIndex(results, Sel("objectAtIndex:"), i);
                var candidates = SendIndex(observation, Sel("topCandidates:"), 1);
                if (candidates != IntPtr.Zero && SendCount(candidates, Sel("count")) > 0
                    && Text(Send(SendIndex(candidates, Sel("objectAtIndex:"), 0), Sel("string"))) is { Length: > 0 } line)
                {
                    lines.Add(line);
                }
            }
            return string.Join('\n', lines);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return null;
        }
        finally
        {
            if (handler != IntPtr.Zero)
            {
                Send(handler, Sel("release"));
            }
            if (request != IntPtr.Zero)
            {
                Send(request, Sel("release"));
            }
            objc_autoreleasePoolPop(pool);
        }
    }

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

    [DllImport(ObjC)]
    private static extern IntPtr objc_autoreleasePoolPush();

    [DllImport(ObjC)]
    private static extern void objc_autoreleasePoolPop(IntPtr pool);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr first, IntPtr second);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendLong(IntPtr receiver, IntPtr selector, nint argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendBoolArgument(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nuint SendCount(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIndex(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SendWithError(IntPtr receiver, IntPtr selector, IntPtr argument, out IntPtr error);
#pragma warning restore SYSLIB1054
}
