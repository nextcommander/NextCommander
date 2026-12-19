using NextCommander.Platform.Versions;

namespace NextCommander.Core.Tests;

/// <summary>Previous versions (user's request, 19 December 2026): a file's copies found in made-up Time Machine backups.</summary>
public sealed class PreviousVersionsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-versions-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Backup(string name, string disk, string path, string text, DateTime written)
    {
        var file = Path.Combine([_root, name, disk, .. path.Split('/', StringSplitOptions.RemoveEmptyEntries)]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        File.SetLastWriteTime(file, written);
        return file;
    }

    [Fact]
    public void A_files_copies_are_found_newest_first_once_per_content()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // Time Machine's layout: '/' paths
        }
        var day = new DateTime(2026, 12, 1, 12, 0, 0);
        var oldest = Backup("2026-12-01-120000.backup", "Macintosh HD - Data", "/Users/alex/a.txt", "one", day);
        Backup("2026-12-02-120000.backup", "Macintosh HD - Data", "/Users/alex/a.txt", "one", day); // unchanged: the same version
        var newer = Backup("2026-12-03-120000.backup", "Macintosh HD - Data", "/Users/alex/a.txt", "two!", day.AddDays(2));
        var other = Backup("2026-12-03-120000.backup", "Photos", "/b.jpg", "x", day);
        Directory.CreateDirectory(Path.Combine(_root, "2026-12-04-120000.backup", "Macintosh HD - Data")); // a backup without it

        var backups = Directory.GetDirectories(_root)
            .Select(d => new VersionBackup(d, PreviousVersions.TimeOfName(Path.GetFileName(d))!.Value, "Time Machine"))
            .ToList();
        var versions = PreviousVersions.Find("/Users/alex/a.txt", backups);
        Assert.Equal([newer, Path.Combine(_root, "2026-12-02-120000.backup", "Macintosh HD - Data", "Users", "alex", "a.txt")], versions.Select(v => v.Path));
        Assert.Equal(new DateTime(2026, 12, 3, 12, 0, 0), versions[0].Kept);
        Assert.NotEqual(oldest, versions[1].Path); // the newest backup holding the old content stands for it

        // a file of another disk is kept below that disk's name
        Assert.Equal([other], PreviousVersions.Find("/Volumes/Photos/b.jpg", backups).Select(v => v.Path));
        Assert.Empty(PreviousVersions.Find("/Users/alex/none.txt", backups));
    }

    [Fact]
    public void A_shadow_copy_holds_the_volumes_folders_at_its_root()
    {
        var backup = new VersionBackup(@"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy3", DateTime.Now, "Shadow copy", @"C:\");
        Assert.Equal([@"\\?\GLOBALROOT\Device\HarddiskVolumeShadowCopy3\Users\alex\a.txt"], PreviousVersions.Candidates(backup, @"C:\Users\alex\a.txt"));
        Assert.Empty(PreviousVersions.Candidates(backup, @"D:\a.txt"));
    }

    [Fact]
    public void A_backups_time_is_read_from_its_name()
    {
        Assert.Equal(new DateTime(2026, 12, 5, 9, 30, 15), PreviousVersions.TimeOfName("2026-12-05-093015.backup"));
        Assert.Equal(new DateTime(2026, 12, 5, 9, 30, 15), PreviousVersions.TimeOfName("2026-12-05-093015"));
        Assert.Null(PreviousVersions.TimeOfName("Latest"));
    }

    [Fact]
    public void Linux_snapshots_beside_a_file_are_found()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        // Snapper at the root of the subvolume, ZFS at the dataset's root (the folder data), Timeshift's own folder
        var file = Path.Combine(_root, "data", "notes", "a.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "now");
        void Write(string path, string text, DateTime time)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            File.SetLastWriteTime(path, time);
        }
        var day = new DateTime(2026, 12, 1, 9, 0, 0);
        Write(Path.Combine(_root, ".snapshots", "7", "snapshot", "data", "notes", "a.txt"), "snapper", day);
        File.WriteAllText(Path.Combine(_root, ".snapshots", "7", "info.xml"), "<snapshot><num>7</num><date>2026-12-01 08:00:00</date></snapshot>");
        Write(Path.Combine(_root, "data", ".zfs", "snapshot", "autosnap_2026-12-02_10:00:00_daily", "notes", "a.txt"), "zfs", day.AddDays(1));
        var timeshift = Path.Combine(_root, "timeshift");
        Write(Path.Combine(timeshift, "2026-12-03_11-00-01", "localhost") + file, "timeshift", day.AddDays(2));

        var backups = PreviousVersions.SnapshotsFor(file, timeshift);
        Assert.Equal(["Snapper", "Timeshift", "ZFS"], backups.Select(b => b.Source).Order(StringComparer.Ordinal));
        Assert.Equal(new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc).ToLocalTime(), backups.Single(b => b.Source == "Snapper").Made);
        Assert.Equal(new DateTime(2026, 12, 2, 10, 0, 0), backups.Single(b => b.Source == "ZFS").Made);

        var versions = PreviousVersions.Find(file, backups);
        Assert.Equal(["timeshift", "zfs", "snapper"], versions.Select(v => File.ReadAllText(v.Path)));
    }

    [Fact]
    public void A_snapshots_time_is_read_from_its_name()
    {
        Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 0), PreviousVersions.TimeInName("zfs-auto-snap_daily-2026-12-01-1200"));
        Assert.Equal(new DateTime(2026, 12, 1, 12, 0, 5), PreviousVersions.TimeInName("2026-12-01_12-00-05"));
        Assert.Equal(new DateTime(2026, 12, 1), PreviousVersions.TimeInName("before-upgrade-2026-12-01"));
        Assert.Null(PreviousVersions.TimeInName("manual"));
    }
}
