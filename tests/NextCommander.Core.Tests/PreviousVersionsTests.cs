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
}
