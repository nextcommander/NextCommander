using System.IO.Compression;
using System.Text;
using NextCommander.Core.Compare;
using NextCommander.Core.Tools;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Archive;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Compare archives: equal files found by the CRCs archives store, and which archives can be changed.</summary>
public sealed class ArchiveCompareTests : IAsyncLifetime
{
    private static readonly string s_rars = Path.Combine(AppContext.BaseDirectory, "TestArchives", "Rar");

    private readonly TempDir _dir = new();
    private readonly ArchiveFileSystemProvider _archives = new();
    private ProviderRegistry _registry = null!;

    public ValueTask InitializeAsync()
    {
        _registry = new ProviderRegistry([new LocalFileSystemProvider(), _archives]);
        _archives.Registry = _registry;
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _archives.DisposeAsync();
        _dir.Dispose();
    }

    private string MakeZip(string name, DateTime time, params (string Name, string Content)[] entries)
    {
        var path = Path.Combine(_dir.Root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = zip.CreateEntry(entryName);
            entry.LastWriteTime = time;
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
        return path;
    }

    private VfsPath Root(string archive) => _archives.GetRoot(VfsPath.Local(archive));

    private async Task<IReadOnlyList<VfsEntry>> Files(VfsPath dir) =>
        (await _registry.Resolve(dir).ListAsync(dir, CancellationToken.None)).Where(e => !e.IsDirectory).ToList();

    [Fact]
    public async Task Zip_entries_carry_the_crc_the_archive_stores()
    {
        var zip = MakeZip("a.zip", new DateTime(2024, 1, 2, 3, 4, 6), ("one.txt", "hello"), ("empty.txt", ""));
        var files = await Files(Root(zip));
        using var check = ZipFile.OpenRead(zip);
        Assert.Equal(check.GetEntry("one.txt")!.Crc32, files.Single(f => f.Name == "one.txt").Crc32);
        Assert.Equal(0u, files.Single(f => f.Name == "empty.txt").Crc32); // an empty file's CRC is 0
        Assert.Null((await _registry.Resolve(Root(zip)).GetEntryAsync(Root(zip), CancellationToken.None))!.Crc32);
        Assert.Null((await Files(VfsPath.Local(_dir.Root))).Single(f => f.Name == "a.zip").Crc32); // local files store none
    }

    [Fact]
    public async Task Rar_entries_carry_the_crc_of_their_contents()
    {
        var copy = Path.Combine(_dir.Root, "Rar5.rar");
        File.Copy(Path.Combine(s_rars, "Rar5.rar"), copy);
        var files = await Files(Root(copy));
        Assert.NotEmpty(files);
        foreach (var file in files.Where(f => f.Crc32 is not null))
        {
            await using var stream = await _registry.Resolve(file.Path).OpenReadAsync(file.Path, CancellationToken.None);
            var crc = await Checksums.ComputeAsync(stream, ChecksumKind.Crc32, null, CancellationToken.None);
            Assert.Equal(file.Crc32!.Value.ToString("x8"), crc, ignoreCase: true);
        }
        Assert.Contains(files, f => f.Crc32 is not null);
    }

    [Fact]
    public async Task Stored_crcs_decide_without_reading_the_files()
    {
        var root = VfsPath.Local(_dir.Root);
        VfsEntry Entry(string name, long size, uint? crc) => new() { Name = name, Path = root.Combine(name), Size = size, Crc32 = crc };
        // no provider at all: any read would throw
        var comparer = new DirectoryComparer(new ProviderRegistry([]), new SyncOptions { Method = SyncCompareMethod.Content });
        Assert.True(await comparer.SameContentAsync(Entry("a", 5, 0x1234), Entry("b", 5, 0x1234), CancellationToken.None));
        Assert.False(await comparer.SameContentAsync(Entry("a", 5, 0x1234), Entry("b", 5, 0x9999), CancellationToken.None));
        Assert.True(await comparer.SameTextAsync(Entry("a", 5, 0x1234), Entry("b", 5, 0x1234), CancellationToken.None));
        Assert.Null(DirectoryComparer.SameByStoredCrc(Entry("a", 5, 0x1234), Entry("b", 5, null)));
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            comparer.SameContentAsync(Entry("a", 5, 0x1234), Entry("b", 5, null), CancellationToken.None)); // must read: one has no CRC
    }

    [Fact]
    public async Task An_archive_entry_against_a_local_file_reads_only_the_local_file()
    {
        var path = Path.Combine(_dir.Root, "local.txt");
        File.WriteAllText(path, "hello");
        var crc = new NextCommander.Core.Tools.Checksums.Crc32Hasher();
        crc.Append("hello"u8);
        var local = new VfsEntry { Name = "local.txt", Path = VfsPath.Local(path), Size = 5 };
        VfsEntry Packed(uint value) => new() { Name = "local.txt", Path = VfsPath.Parse("archive://" + path + ".zip/local.txt"), Size = 5, Crc32 = value };
        // no provider at all: reading the archive entry would throw
        var comparer = new DirectoryComparer(new ProviderRegistry([]), new SyncOptions { Method = SyncCompareMethod.Content });
        Assert.True(await comparer.SameContentAsync(Packed(crc.Value), local, CancellationToken.None));
        Assert.True(await comparer.SameContentAsync(local, Packed(crc.Value), CancellationToken.None));
        Assert.False(await comparer.SameContentAsync(Packed(crc.Value ^ 1), local, CancellationToken.None));
        Assert.True(await comparer.SameTextAsync(Packed(crc.Value), local, CancellationToken.None));
    }

    [Fact]
    public async Task Two_zips_compare_by_content_through_their_crcs()
    {
        var left = MakeZip("left.zip", new DateTime(2020, 1, 1, 10, 0, 0), ("same.txt", "same"), ("changed.txt", "aaaa"), ("only-left.txt", "L"), ("sub/deep.txt", "deep"));
        var right = MakeZip("right.zip", new DateTime(2024, 6, 1, 10, 0, 0), ("same.txt", "same"), ("changed.txt", "bbbb"), ("only-right.txt", "R"), ("sub/deep.txt", "deep"));
        var items = await new DirectoryComparer(_registry, new SyncOptions { Method = SyncCompareMethod.Content })
            .CompareAsync(Root(left), Root(right));
        var status = items.Where(i => !i.IsDirectory).ToDictionary(i => i.RelativePath, i => i.Status);
        Assert.Equal(SyncStatus.Equal, status["same.txt"]);
        Assert.Equal(SyncStatus.Equal, status["sub/deep.txt"]);
        Assert.Equal(SyncStatus.RightNewer, status["changed.txt"]); // different bytes; the dates tell the newer one
        Assert.Equal(SyncStatus.LeftOnly, status["only-left.txt"]);
        Assert.Equal(SyncStatus.RightOnly, status["only-right.txt"]);

        // an archive against a folder: the folder's files have no CRC, so the bytes are read
        Directory.CreateDirectory(Path.Combine(_dir.Root, "folder"));
        File.WriteAllText(Path.Combine(_dir.Root, "folder", "same.txt"), "same");
        var mixed = await new DirectoryComparer(_registry, new SyncOptions { Method = SyncCompareMethod.Content, Subdirectories = false })
            .CompareAsync(Root(left), VfsPath.Local(Path.Combine(_dir.Root, "folder")));
        Assert.Equal(SyncStatus.Equal, mixed.Single(i => i.RelativePath == "same.txt").Status);
    }

    [Fact]
    public void Only_zip_archives_can_be_changed()
    {
        var zip = MakeZip("w.zip", DateTime.Now, ("a.txt", "a"));
        Assert.Null(ReadOnlyPlaces.ReasonFor(_registry, Root(zip)));
        Assert.Null(ReadOnlyPlaces.ReasonFor(_registry, VfsPath.Local(_dir.Root)));
        foreach (var name in new[] { "x.7z", "x.rar", "x.tar.gz", "x.iso", "x.zip.001" })
        {
            var reason = ReadOnlyPlaces.ReasonFor(_registry, _archives.GetRoot(VfsPath.Local(Path.Combine(_dir.Root, name))));
            Assert.NotNull(reason);
            Assert.Contains(name, reason, StringComparison.Ordinal);
        }
    }
}
