using NextCommander.Platform.Windows;

namespace NextCommander.Core.Tests;

/// <summary>OneDrive's Always keep on this device / Free up space (user's request, 19 December 2026).</summary>
public sealed class WindowsCloudFilesTests
{
    [Fact]
    public void A_cloud_placeholder_is_a_reparse_point_with_a_cloud_tag()
    {
        Assert.True(WindowsCloudFiles.IsCloudPlaceholder(0x400 | 0x20, 0x9000001A)); // IO_REPARSE_TAG_CLOUD
        Assert.True(WindowsCloudFiles.IsCloudPlaceholder(0x400, 0x9000601A)); // IO_REPARSE_TAG_CLOUD_6 (OneDrive)
        Assert.False(WindowsCloudFiles.IsCloudPlaceholder(0x20, 0x9000601A)); // not a reparse point
        Assert.False(WindowsCloudFiles.IsCloudPlaceholder(0x400, 0xA000000C)); // a symbolic link
    }

    [Fact]
    public void A_folder_is_pinned_with_everything_inside()
    {
        Assert.Equal([["+P", "-U", @"C:\OneDrive\a.txt"]], WindowsCloudFiles.AttribCalls(@"C:\OneDrive\a.txt", isFolder: false, "+P", "-U"));
        var calls = WindowsCloudFiles.AttribCalls(@"C:\OneDrive\Photos\", isFolder: true, "-P", "+U");
        Assert.Equal(["-P", "+U", @"C:\OneDrive\Photos"], calls[0]);
        Assert.Equal(["-P", "+U", @"C:\OneDrive\Photos\*", "/S", "/D"], calls[1]);
    }
}
