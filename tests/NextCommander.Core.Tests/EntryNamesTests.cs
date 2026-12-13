using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

public sealed class EntryNamesTests : IDisposable
{
    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    [Theory]
    [InlineData("a.txt", true, true)]
    [InlineData("ünï cödé file.txt", true, true)]
    [InlineData(".hidden", true, true)]
    [InlineData("name with spaces .txt", true, true)]
    [InlineData("a.b.c", true, true)]
    [InlineData("..", false, false)]
    [InlineData(".", false, false)]
    [InlineData("", false, false)]
    [InlineData("a/b", false, false)]
    [InlineData("/etc/x", false, false)]
    [InlineData("a/../../b", false, false)]
    [InlineData("a\0b", false, false)]
    [InlineData("..\\..\\evil.bat", false, true)]
    [InlineData("C:\\x", false, true)]
    [InlineData("C:x", false, true)]
    [InlineData("file.txt:stream", false, true)]
    [InlineData(".. ", false, true)]
    [InlineData("...", false, true)]
    [InlineData("NUL", false, true)]
    [InlineData("con.txt", false, true)]
    [InlineData("COM1", false, true)]
    public void A_name_is_checked_for_windows_and_for_other_systems(string name, bool safeOnWindows, bool safeElsewhere)
    {
        Assert.Equal(safeOnWindows, EntryNames.IsSafe(name, windows: true));
        Assert.Equal(safeElsewhere, EntryNames.IsSafe(name, windows: false));
    }

    [Theory]
    [InlineData("dir/name.txt", true)]
    [InlineData("a/b/c", true)]
    [InlineData("a//b", true)]
    [InlineData("../x", false)]
    [InlineData("a/../b", false)]
    [InlineData("a/./b", false)]
    [InlineData("/x", false)]
    [InlineData("a/..", false)]
    [InlineData("..\\x", false)]
    [InlineData("C:\\x", false)]
    public void A_relative_path_never_leaves_its_folder_on_windows(string path, bool safe) =>
        Assert.Equal(safe, EntryNames.IsSafeRelative(path, windows: true));

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../b")]
    [InlineData("/etc/x")]
    public void A_relative_path_never_leaves_its_folder_elsewhere(string path) =>
        Assert.False(EntryNames.IsSafeRelative(path, windows: false));

    [Theory]
    [InlineData("good.txt", "good.txt")]
    [InlineData("..", "_")]
    [InlineData("", "_")]
    [InlineData("..\\..\\evil.bat", "evil.bat")]
    [InlineData("a/../../evil.bat", "evil.bat")]
    [InlineData("/etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\x.dll", "x.dll")]
    public void A_temp_copy_name_is_the_last_level_only(string name, string expected) =>
        Assert.Equal(expected, EntryNames.Leaf(name));

    [Fact]
    public void Combine_refuses_names_that_leave_the_folder()
    {
        var local = _tmp.VPath("dst");
        foreach (var name in new[] { "..", "../x", "a/../../b", Path.Combine(Path.GetTempPath(), "x") })
        {
            Assert.Throws<UnsafeEntryNameException>(() => local.Combine(name));
        }
        var remote = VfsPath.Create("evil", "host", "/dir");
        foreach (var name in new[] { "..", "../x", "a/../../b", "..\\..\\x" })
        {
            Assert.Throws<UnsafeEntryNameException>(() => remote.Combine(name));
        }
        Assert.Equal(VfsPath.Create("evil", "host", "/dir/a/b.txt"), remote.Combine("a/b.txt"));
        Assert.Equal(Path.Combine(_tmp.Root, "dst", "ünï.txt"), local.Combine("ünï.txt").Path);
        Assert.StartsWith(Path.Combine(_tmp.Root, "dst"), local.Combine("sub/x.txt").Path);
    }

    [Fact]
    public async Task A_server_s_names_cannot_write_outside_the_target_folder()
    {
        var evil = new EvilProvider(["..\\..\\evil.bat", "C:\\evil.txt", "/etc/evil", "a/../../evil2", "..", "good.txt", "ünï cödé.txt", ".hidden"]);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), evil]);
        var folder = VfsPath.Create("evil", "host", "/dir");
        var entries = await evil.ListAsync(folder, CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(_tmp.Root, "outer", "dst"));
        var target = _tmp.VPath("outer", "dst");

        var job = new CopyMoveJob(registry, entries, target, move: false);
        await job.RunAsync();

        var outer = Path.Combine(_tmp.Root, "outer");
        var landed = Directory.EnumerateFileSystemEntries(_tmp.Root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(_tmp.Root, f).Replace('\\', '/')).ToList();
        Assert.True(File.Exists(Path.Combine(outer, "dst", "good.txt")));
        Assert.True(File.Exists(Path.Combine(outer, "dst", "ünï cödé.txt")));
        Assert.True(File.Exists(Path.Combine(outer, "dst", ".hidden")));
        Assert.DoesNotContain(landed, f => !f.StartsWith("outer/dst", StringComparison.Ordinal) && f != "outer");
        Assert.False(File.Exists(Path.Combine(outer, "evil2")));
        Assert.False(File.Exists(Path.Combine(outer, "evil.bat")));
        Assert.False(File.Exists(Path.Combine(_tmp.Root, "evil.bat")));
        Assert.NotEmpty(job.Errors);
    }

    [Fact]
    public async Task A_folder_s_children_with_unsafe_names_are_left_out_of_a_copy()
    {
        var evil = new EvilProvider(["good.txt", "../escape.txt", "x/../../escape2.txt"]);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), evil]);
        var tree = new VfsEntry { Name = "tree", Path = VfsPath.Create("evil", "host", "/tree"), IsDirectory = true };
        Directory.CreateDirectory(Path.Combine(_tmp.Root, "outer", "dst"));

        var job = new CopyMoveJob(registry, [tree], _tmp.VPath("outer", "dst"), move: false);
        await job.RunAsync();

        Assert.True(File.Exists(Path.Combine(_tmp.Root, "outer", "dst", "tree", "good.txt")));
        Assert.False(File.Exists(Path.Combine(_tmp.Root, "outer", "escape.txt")));
        Assert.False(File.Exists(Path.Combine(_tmp.Root, "outer", "dst", "escape2.txt")));
        Assert.False(File.Exists(Path.Combine(_tmp.Root, "outer", "escape2.txt")));
        Assert.NotEmpty(job.Errors);
    }

    [Fact]
    public void A_listing_keeps_only_names_it_may_show()
    {
        var entries = new[] { "ok.txt", "..", ".", "a/b", "S3:key", "back\\slash" }
            .Select(n => new VfsEntry { Name = n, Path = VfsPath.Create("evil", "host", "/x/" + n) }).ToList();
        var dropped = new List<string>();

        var kept = EntryNames.OnlyListable(entries, e => dropped.Add(e.Name));

        Assert.Equal(["ok.txt", "S3:key", "back\\slash"], kept.Select(e => e.Name));
        Assert.Equal(["..", ".", "a/b"], dropped);
        var clean = entries.Take(1).ToList();
        Assert.Same(clean, EntryNames.OnlyListable(clean, null));
    }

    [Theory]
    [InlineData("file.txt", true)]
    [InlineData("sub/file.txt", true)]
    [InlineData("./file.txt", true)]
    [InlineData("/etc/passwd", false)]
    [InlineData("\\server\\share", false)]
    [InlineData("C:\\Windows", false)]
    [InlineData("../x", false)]
    [InlineData("a/../../x", false)]
    [InlineData("a\\..\\x", false)]
    [InlineData("", false)]
    public void A_link_target_from_another_system_must_point_down_from_its_folder(string target, bool safe) =>
        Assert.Equal(safe, EntryNames.IsSafeLinkTarget(target));

    [Fact]
    public async Task Links_of_a_server_with_an_outside_target_are_not_recreated_but_a_file_link_is_copied_as_its_content()
    {
        var evil = new EvilProvider([]);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), evil]);
        Directory.CreateDirectory(Path.Combine(_tmp.Root, "dst"));
        var fileLink = new VfsEntry { Name = "f.txt", Path = VfsPath.Create("evil", "host", "/dir/f.txt"), Size = 4, IsLink = true, LinkTarget = "/etc/passwd" };
        var dirLink = new VfsEntry { Name = "d", Path = VfsPath.Create("evil", "host", "/dir/d"), IsDirectory = true, IsLink = true, LinkTarget = "../../.." };

        var job = new CopyMoveJob(registry, [fileLink, dirLink], _tmp.VPath("dst"), move: false, new CopyOptions { CopyFileLinksAsLinks = true });
        await job.RunAsync();

        var copied = new FileInfo(Path.Combine(_tmp.Root, "dst", "f.txt"));
        Assert.True(copied.Exists);
        Assert.Null(copied.LinkTarget);
        Assert.False(Directory.Exists(Path.Combine(_tmp.Root, "dst", "d")));
        Assert.Contains(job.Errors, e => e.Message.Contains("outside its folder", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_walk_over_a_folder_leaves_out_names_that_would_leave_it()
    {
        var evil = new EvilProvider(["good.txt", "..", "a/b", "../escape.txt"]);
        var registry = new ProviderRegistry([evil]);
        var folder = VfsPath.Create("evil", "host", "/dir");
        var root = new VfsEntry { Name = "dir", Path = folder, IsDirectory = true };

        var files = await BranchLister.ListAsync(registry, [root]);

        Assert.Equal(["good.txt"], files.Select(f => f.Name));
    }

    private sealed class EvilProvider(IReadOnlyList<string> names) : IFileSystemProvider
    {
        public string Scheme => "evil";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read;

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VfsEntry>>([.. names.Select(n => new VfsEntry
            {
                Name = n,
                Path = VfsPath.Create("evil", "host", directory.Path.TrimEnd('/') + "/" + n),
                Size = 4,
                LastWriteTime = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Local),
            })]);

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<VfsEntry?>(path.Path == "/dir" || path.Path == "/tree" || path.Path.EndsWith('/') ? null
                : new VfsEntry { Name = path.Name, Path = path, Size = 4 });

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream("data"u8.ToArray()));

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
