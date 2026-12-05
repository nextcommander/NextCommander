using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>
/// The folder a panel starts in when the one it was closed in is gone (user's request, 5 December 2026): the nearest
/// folder above that still exists, the system drive when the drive itself is gone; no error message.
/// </summary>
public sealed class StartFolderTests
{
    private static readonly string Sep = Path.DirectorySeparatorChar.ToString();

    private static string Root(string drive) => OperatingSystem.IsWindows() ? drive + ":" + Sep : Sep + drive.ToLowerInvariant() + Sep;

    private static string Under(string drive, params string[] parts) => Path.Combine([Root(drive), .. parts]);

    private static VfsPath? For(string saved, params string[] folders) => For(VfsPath.Parse(saved), folders, []);

    private static VfsPath? For(VfsPath saved, string[] folders, string[] files)
    {
        var dirs = new HashSet<string>(folders, StringComparer.OrdinalIgnoreCase);
        var fileSet = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        return StartFolder.For(saved, dirs.Contains, fileSet.Contains, Root("C"));
    }

    [Fact]
    public void An_existing_folder_is_kept()
    {
        var folder = Under("D", "work", "docs");
        Assert.Equal(folder, For(folder, Root("D"), Under("D", "work"), folder)?.Path);
    }

    [Fact]
    public void A_folder_that_is_gone_gives_its_nearest_existing_parent()
    {
        Assert.Equal(Under("D", "work"), For(Under("D", "work", "old", "deeper"), Root("D"), Under("D", "work"))?.Path);
        Assert.Equal(Root("D"), For(Under("D", "gone"), Root("D"))?.Path);
    }

    [Fact]
    public void A_drive_that_is_gone_gives_the_system_drive()
    {
        Assert.Equal(Root("C"), For(Under("E", "photos", "2024"), Root("C"))?.Path);
        Assert.Equal(Root("C"), For(Root("E"), Root("C"))?.Path);
    }

    [Fact]
    public void An_archive_that_is_gone_starts_from_its_folder()
    {
        var zip = Under("D", "work", "pack.zip");
        var inside = VfsPath.Parse($"archive://{zip}!/inner");
        Assert.Equal(inside, For(inside, [Root("D"), Under("D", "work")], [zip])); // the archive is there: opened as before
        Assert.Equal(Under("D", "work"), For(inside, [Root("D"), Under("D", "work")], [])?.Path);
        Assert.Equal(Root("C"), For(inside, [Root("C")], [])?.Path);
    }

    [Fact]
    public void A_server_path_is_left_as_it_is()
    {
        var remote = VfsPath.Parse("sftp://host/home/user/gone");
        Assert.Equal(remote, For(remote, [], []));
    }
}
