using NextCommander.Platform.Versions;

namespace NextCommander.Core.Tests;

/// <summary>Time Machine's local snapshots: tmutil's list, the paths in the data volume and the root script.</summary>
public sealed class MacLocalSnapshotsTests
{
    [Fact]
    public void The_list_is_read_newest_first()
    {
        var list = MacLocalSnapshots.Parse("Snapshots for disk /:\ncom.apple.TimeMachine.2026-12-19-080000.local\ncom.apple.os.update-1234\ncom.apple.TimeMachine.2026-12-20-093015.local\n");
        Assert.Equal(["com.apple.TimeMachine.2026-12-20-093015.local", "com.apple.TimeMachine.2026-12-19-080000.local"], list.Select(s => s.Name));
        Assert.Equal(new DateTime(2026, 12, 20, 9, 30, 15), list[0].Made);
    }

    [Fact]
    public void Only_the_data_volume_is_in_the_snapshots()
    {
        Assert.Equal("Users/alex/a.txt", MacLocalSnapshots.RelativeOf("/Users/alex/a.txt"));
        Assert.Equal("Users/alex/a.txt", MacLocalSnapshots.RelativeOf("/System/Volumes/Data/Users/alex/a.txt"));
        Assert.Null(MacLocalSnapshots.RelativeOf("/Volumes/Backup/a.txt"));
        Assert.Null(MacLocalSnapshots.RelativeOf("/System/Library/a.plist"));
    }

    [Fact]
    public void The_script_mounts_copies_and_unmounts_each_snapshot_with_its_words_quoted()
    {
        var snapshot = new LocalSnapshot("com.apple.TimeMachine.2026-12-20-093015.local", new DateTime(2026, 12, 20, 9, 30, 15));
        var script = MacLocalSnapshots.Script("/Users/alex/it's.txt", [snapshot], "/tmp/out", "alex")!;
        Assert.Contains("/sbin/mount_apfs -o rdonly,nobrowse -s 'com.apple.TimeMachine.2026-12-20-093015.local' /System/Volumes/Data \"$m\"", script, StringComparison.Ordinal);
        Assert.Contains("/bin/cp -p \"$m\"/'Users/alex/it'\\''s.txt' '/tmp/out/2026-12-20-093015/it'\\''s.txt'", script, StringComparison.Ordinal);
        Assert.Contains("/usr/sbin/chown -R 'alex' '/tmp/out/2026-12-20-093015'", script, StringComparison.Ordinal);
        Assert.Contains("/sbin/umount \"$m\"", script, StringComparison.Ordinal);
        Assert.Null(MacLocalSnapshots.Script("/Volumes/X/a.txt", [snapshot], "/tmp/out", "alex"));
        // a folder: copied whole, only up to the limit
        Assert.Contains("elif [ -d \"$m\"/'Users/alex/it'\\''s.txt' ] && [ \"$(/usr/bin/du -sk", script, StringComparison.Ordinal);
        Assert.Contains("-le " + MacLocalSnapshots.FolderLimitKb + " ]", script, StringComparison.Ordinal);
        Assert.Contains("/bin/cp -Rp \"$m\"/'Users/alex/it'\\''s.txt' '/tmp/out/2026-12-20-093015/it'\\''s.txt'", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Folder_copies_are_told_apart_by_their_files()
    {
        var root = Directory.CreateTempSubdirectory("nc-snap-").FullName;
        try
        {
            var one = Path.Combine(root, "one");
            var two = Path.Combine(root, "two");
            Directory.CreateDirectory(Path.Combine(one, "sub"));
            Directory.CreateDirectory(Path.Combine(two, "sub"));
            File.WriteAllText(Path.Combine(one, "sub", "a.txt"), "abc");
            File.WriteAllText(Path.Combine(two, "sub", "a.txt"), "abcd");
            var time = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(one, "sub", "a.txt"), time);
            File.SetLastWriteTimeUtc(Path.Combine(two, "sub", "a.txt"), time);
            Assert.Equal((time, 3L), MacLocalSnapshots.KeyOf(one));
            Assert.NotEqual(MacLocalSnapshots.KeyOf(one), MacLocalSnapshots.KeyOf(two));
            Assert.Null(MacLocalSnapshots.KeyOf(Path.Combine(root, "none")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
