using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Files only in the cloud (user's request, 19 December 2026): macOS' dataless flag read with lstat.</summary>
public sealed class CloudFlagsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("nc-cloud-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task A_file_on_the_disk_is_not_only_in_the_cloud()
    {
        var file = Path.Combine(_dir, "note ü.txt");
        File.WriteAllText(file, "twelve bytes");

        if (OperatingSystem.IsMacOS())
        {
            // the struct's offsets: the size lstat gives is the file's
            Assert.Equal(12, CloudFlags.Stat(file)?.Size);
            Assert.Null(CloudFlags.Stat(Path.Combine(_dir, "missing")));
            // and of the flags: Finder's hidden flag (UF_HIDDEN) set by chflags comes back
            using (var chflags = System.Diagnostics.Process.Start("/usr/bin/chflags", ["hidden", file]))
            {
                chflags.WaitForExit();
            }
            Assert.Equal(0x8000u, CloudFlags.Flags(file) & 0x8000u);
        }
        else
        {
            Assert.Null(CloudFlags.Stat(file));
        }
        Assert.False(CloudFlags.IsDataless(file));
        Assert.False(CloudFlags.IsDataless(_dir));

        var entry = await new LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(file), CancellationToken.None);
        Assert.False(entry!.Attributes.HasFlag(EntryAttributes.Offline));
    }
}
