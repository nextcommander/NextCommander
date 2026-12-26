using System.Runtime.InteropServices;
using NextCommander.Platform.MacOS;

namespace NextCommander.Core.Tests;

/// <summary>
/// The Quick Look panel's data source made at run time (<see cref="MacQuickLook"/>): its selectors answered as the panel
/// asks them, through objc_msgSend (no panel shown). macOS only.
/// </summary>
public sealed partial class MacQuickLookTests
{
    [Fact]
    public void The_data_source_answers_with_the_items_as_file_urls()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        var controller = MacQuickLook.Controller();
        Assert.NotEqual(IntPtr.Zero, controller);
        Assert.Equal(controller, MacQuickLook.Controller()); // one object
        Assert.True(RespondsTo(controller, "numberOfPreviewItemsInPreviewPanel:"));
        Assert.True(RespondsTo(controller, "previewPanel:previewItemAtIndex:"));
        Assert.True(RespondsTo(controller, "previewPanel:handleEvent:"));

        var paths = new[] { "/tmp/a b.txt", "/Users/Shared/ü.pdf" };
        MacQuickLook.SetItems(paths);
        Assert.Equal(2, (long)Send(controller, Sel("numberOfPreviewItemsInPreviewPanel:"), IntPtr.Zero));
        for (var i = 0; i < paths.Length; i++)
        {
            var url = SendIndex(controller, Sel("previewPanel:previewItemAtIndex:"), IntPtr.Zero, i);
            Assert.NotEqual(IntPtr.Zero, url);
            Assert.Equal(1, (long)Send(url, Sel("isFileURL")) & 1);
            // NSURL may give the decomposed form of a letter (ü as u + ¨)
            Assert.Equal(paths[i].Normalize(), Marshal.PtrToStringUTF8(Send(Send(url, Sel("path")), Sel("UTF8String")))?.Normalize());
        }
        Assert.Equal(IntPtr.Zero, SendIndex(controller, Sel("previewPanel:previewItemAtIndex:"), IntPtr.Zero, 5));

        // a key event that is not a key press is left to the panel
        Assert.Equal(0, SendEvent(controller, Sel("previewPanel:handleEvent:"), IntPtr.Zero, IntPtr.Zero));

        MacQuickLook.SetItems([]);
        Assert.Equal(0, (long)Send(controller, Sel("numberOfPreviewItemsInPreviewPanel:"), IntPtr.Zero));
    }

    private static bool RespondsTo(IntPtr instance, string selector) =>
        ((long)Send(instance, Sel("respondsToSelector:"), Sel(selector)) & 1) == 1;

    private static IntPtr Sel(string name) => sel_registerName(name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial IntPtr SendIndex(IntPtr receiver, IntPtr selector, IntPtr panel, nint index);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial byte SendEvent(IntPtr receiver, IntPtr selector, IntPtr panel, IntPtr nsEvent);
}
