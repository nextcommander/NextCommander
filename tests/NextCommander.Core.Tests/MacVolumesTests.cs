using NextCommander.Platform;
using NextCommander.Platform.MacOS;

namespace NextCommander.Core.Tests;

/// <summary>macOS: external disks, disk images and shares ejected from the panel (user's request, 5 December 2026).</summary>
[Collection("DiskImages")]
public sealed class MacVolumesTests : IDisposable
{
    private readonly Func<IReadOnlyList<string>>? _oldMounts = MacVolumes.MountPoints;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<(int Exit, string Output, string Error)>> _oldRun = DiskImages.Run;

    public MacVolumesTests()
    {
        MacVolumes.MountPoints = () => ["/", "/System/Volumes/Data", "/Volumes/USB", "/Volumes/My Image", "/Volumes/Share", "/Volumes/Recovery"];
    }

    public void Dispose()
    {
        MacVolumes.MountPoints = _oldMounts;
        DiskImages.Run = _oldRun;
    }

    [Fact]
    public void Only_mounted_volumes_right_under_Volumes_can_be_ejected()
    {
        Assert.True(MacVolumes.CanEject("/Volumes/USB"));
        Assert.True(MacVolumes.CanEject("/Volumes/My Image/"));
        Assert.False(MacVolumes.CanEject("/Volumes/USB/photos")); // a folder on it, not the volume
        Assert.False(MacVolumes.CanEject("/Volumes/Recovery"));
        Assert.False(MacVolumes.CanEject("/Volumes/Gone")); // not mounted
        Assert.False(MacVolumes.CanEject("/"));
        Assert.False(MacVolumes.CanEject("/System/Volumes/Data"));

        Assert.Equal("/Volumes/USB", MacVolumes.VolumeOf("/Volumes/USB/photos/2026/a.jpg"));
        Assert.Equal("/Volumes/My Image", MacVolumes.VolumeOf("/Volumes/My Image"));
        Assert.Null(MacVolumes.VolumeOf("/Users/me/Downloads"));
        Assert.Null(MacVolumes.VolumeOf("/Volumes/"));
        Assert.Null(MacVolumes.VolumeOf("/Volumes/Gone/x"));
    }

    [Fact]
    public async Task Eject_uses_diskutil_and_unmounts_a_share_says_why_it_could_not()
    {
        var calls = new List<string>();
        DiskImages.Run = (program, arguments, _) =>
        {
            calls.Add(program + " " + string.Join(' ', arguments));
            return Task.FromResult(arguments switch
            {
                ["eject", "/Volumes/USB"] => (0, "Disk /Volumes/USB ejected", ""),
                ["eject", "/Volumes/Share"] => (1, "", "Unable to find disk for /Volumes/Share"),
                ["unmount", "/Volumes/Share"] => (0, "Volume Share on smb unmounted", ""),
                ["eject", "/Volumes/My Image"] => (1, "", "Unmount of disk4 failed: at least one volume could not be unmounted (in use by Preview)"),
                _ => (1, "", "failed"),
            });
        };

        await MacVolumes.EjectAsync("/Volumes/USB", CancellationToken.None);
        Assert.Equal(["diskutil eject /Volumes/USB"], calls);

        calls.Clear();
        await MacVolumes.EjectAsync("/Volumes/Share", CancellationToken.None);
        Assert.Equal(["diskutil eject /Volumes/Share", "diskutil unmount /Volumes/Share"], calls);

        var error = await Assert.ThrowsAsync<IOException>(() => MacVolumes.EjectAsync("/Volumes/My Image", CancellationToken.None));
        Assert.Equal("My Image could not be ejected: Unmount of disk4 failed: at least one volume could not be unmounted (in use by Preview)", error.Message);
    }
}
