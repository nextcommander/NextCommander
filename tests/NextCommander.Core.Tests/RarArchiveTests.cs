using System.IO.Compression;
using System.Security.Cryptography;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Archive;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>
/// RAR archives in a panel, in one file and as multi-volume sets (user's request, 7 December 2026), with
/// SharpCompress's own test archives (tests/TestArchives/Rar; password "test").
/// </summary>
public sealed class RarArchiveTests : IAsyncLifetime
{
    private static readonly string s_archives = Path.Combine(AppContext.BaseDirectory, "TestArchives", "Rar");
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

    /// <summary>The test archives named, copied into the test's own folder (so a set can be cut short there).</summary>
    private string[] Copy(params string[] names)
    {
        foreach (var name in names)
        {
            File.Copy(Path.Combine(s_archives, name), Path.Combine(_dir.Root, name), overwrite: true);
        }
        return [.. names.Select(n => Path.Combine(_dir.Root, n))];
    }

    private static string[] Set(string baseName, string first, params string[] rest) => [baseName + first, .. rest.Select(r => baseName + r)];

    private VfsPath Root(string file) => _archives.GetRoot(VfsPath.Local(file));

    /// <summary>Every file of an archive with its size and the SHA-256 of its bytes (reading checks the CRCs too).</summary>
    private async Task<SortedDictionary<string, (long Size, string Hash)>> Contents(VfsPath root)
    {
        var result = new SortedDictionary<string, (long, string)>(StringComparer.Ordinal);
        async Task Walk(VfsPath folder, string prefix)
        {
            foreach (var entry in await _registry.Resolve(folder).ListAsync(folder, CancellationToken.None))
            {
                if (entry.IsDirectory)
                {
                    await Walk(entry.Path, prefix + entry.Name + "/");
                    continue;
                }
                await using var stream = await _registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(stream));
                result[prefix + entry.Name] = (entry.Size, hash);
            }
        }
        await Walk(root, string.Empty);
        return result;
    }

    [Fact]
    public void Volume_names_are_found_in_both_namings()
    {
        Assert.Equal("a.part1.rar", RarVolumes.FirstName("a.part3.rar"));
        Assert.Equal("a.part01.rar", RarVolumes.FirstName("a.part07.rar"));
        Assert.Equal("a.rar", RarVolumes.FirstName("a.r04"));
        Assert.Equal("A.RAR", RarVolumes.FirstName("A.R04"));
        Assert.Equal("a.rar", RarVolumes.FirstName("a.rar"));
        Assert.True(RarVolumes.IsOldVolume("x.r00"));
        Assert.False(RarVolumes.IsOldVolume("x.rar"));

        var present = new HashSet<string>(["a.part01.rar", "a.part02.rar", "a.part03.rar", "a.part05.rar"]);
        Assert.Equal(["a.part01.rar", "a.part02.rar", "a.part03.rar"], RarVolumes.Names("a.part01.rar", present.Contains)); // a gap ends it
        Assert.Equal(["b.part2.rar"], RarVolumes.Names("b.part2.rar", _ => true)); // not the first: no set from it
        var old = new HashSet<string>(["c.r00", "c.r01", "c.r02"]);
        Assert.Equal(["c.rar", "c.r00", "c.r01", "c.r02"], RarVolumes.Names("c.rar", old.Contains));
        Assert.Equal(["d.rar"], RarVolumes.Names("d.rar", _ => false)); // one file

        // the old naming goes on with s00 after r99
        var many = Enumerable.Range(0, 100).Select(i => $"e.r{i:D2}").Append("e.s00").ToHashSet();
        Assert.Equal("e.s00", RarVolumes.Names("e.rar", many.Contains)[^1]);

        Assert.Equal(ArchiveKind.Rar, ArchiveFormats.Detect("set.r00"));
        Assert.Equal(ArchiveKind.Rar, ArchiveFormats.Detect("set.part2.rar"));
        Assert.Null(ArchiveFormats.Detect("notes.r0"));
    }

    [Theory]
    [InlineData("Rar4.rar")]
    [InlineData("Rar5.rar")]
    [InlineData("Rar5.solid.rar")]
    public async Task One_file_archives_are_listed_and_read(string name)
    {
        var contents = await Contents(Root(Copy(name)[0]));
        Assert.True(contents.Count >= 2, string.Join(", ", contents.Keys));
        Assert.All(contents.Values, c => Assert.True(c.Size > 0 || c.Hash == Convert.ToHexString(SHA256.HashData([]))));
    }

    [Fact]
    public async Task A_solid_archive_reads_a_later_file_first()
    {
        var root = Root(Copy("Rar5.solid.rar")[0]);
        var all = await Contents(root);
        await _archives.DisposeAsync();
        var fresh = new ArchiveFileSystemProvider();
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), fresh]);
        fresh.Registry = registry;
        await using (fresh)
        {
            // the last file first, then the first: decoded front to back, kept for the next read
            var last = all.Keys.Last();
            var file = fresh.GetRoot(VfsPath.Local(Path.Combine(_dir.Root, "Rar5.solid.rar")));
            foreach (var part in last.Split('/'))
            {
                file = file.Combine(part);
            }
            await using var stream = await registry.Resolve(file).OpenReadAsync(file, CancellationToken.None);
            Assert.Equal(all[last].Hash, Convert.ToHexString(await SHA256.HashDataAsync(stream)));
        }
    }

    [Fact]
    public async Task A_multi_volume_set_opens_from_any_part_as_one_archive()
    {
        var parts = Copy(Set("Rar5.multi.", "part01.rar", "part02.rar", "part03.rar", "part04.rar", "part05.rar", "part06.rar"));
        var fromFirst = await Contents(Root(parts[0]));
        Assert.True(fromFirst.Count >= 2);
        var fromThird = await Contents(Root(parts[2]));
        Assert.Equal(fromFirst, fromThird);

        // the same files as the one-file archive of the same version
        var single = await Contents(Root(Copy("Rar5.rar")[0]));
        Assert.Equal(single, fromFirst);
    }

    [Fact]
    public async Task The_old_naming_and_a_solid_set_open_too()
    {
        var old = Copy(Set("Rar2.multi.", "rar", "r00", "r01", "r02", "r03", "r04", "r05"));
        var fromRar = await Contents(Root(old[0]));
        Assert.True(fromRar.Count >= 2);
        Assert.Equal(fromRar, await Contents(Root(old[3]))); // Enter on name.r02

        var solid = Copy(Set("Rar.multi.solid.", "part01.rar", "part02.rar", "part03.rar", "part04.rar", "part05.rar", "part06.rar"));
        Assert.True((await Contents(Root(solid[0]))).Count >= 2);
    }

    [Fact]
    public async Task A_set_with_a_missing_part_says_so()
    {
        var parts = Copy(Set("Rar5.multi.", "part01.rar", "part02.rar", "part03.rar"));
        var root = Root(parts[0]);
        var error = await Record.ExceptionAsync(() => Contents(root));
        Assert.NotNull(error); // the files go on into a part that is not there
        Assert.IsAssignableFrom<IOException>(error is AggregateException a ? a.InnerException : error);
    }

    [Fact]
    public async Task A_set_elsewhere_is_copied_part_by_part()
    {
        // the parts inside a zip: not local, so each is copied to a temp file of its own name
        var names = Set("Rar5.multi.", "part01.rar", "part02.rar", "part03.rar", "part04.rar", "part05.rar", "part06.rar");
        var zip = Path.Combine(_dir.Root, "parts.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (var name in names)
            {
                archive.CreateEntryFromFile(Path.Combine(s_archives, name), name, CompressionLevel.NoCompression);
            }
        }
        var inside = _archives.GetRoot(Root(zip).Combine("Rar5.multi.part01.rar"));
        var contents = await Contents(inside);
        Assert.Equal(await Contents(Root(Copy("Rar5.rar")[0])), contents);
    }

    [Fact]
    public async Task Encrypted_archives_ask_for_the_password()
    {
        var asked = new List<bool>();
        _archives.PasswordPrompt = (_, retry) =>
        {
            asked.Add(retry);
            return Task.FromResult<string?>(asked.Count == 1 ? "wrong" : "test");
        };

        // the names readable, the files encrypted: listed at once, the password asked when a file is read (again when wrong)
        var filesOnly = Root(Copy("Rar.encrypted_filesOnly.rar")[0]);
        Assert.NotEmpty(await _registry.Resolve(filesOnly).ListAsync(filesOnly, CancellationToken.None));
        Assert.Empty(asked);
        var contents = await Contents(filesOnly);
        Assert.True(contents.Count >= 2);
        Assert.Equal([false, true], asked);

        // the names encrypted too: the listing asks
        asked.Clear();
        var both = Root(Copy("Rar5.encrypted_filesAndHeader.rar")[0]);
        Assert.True((await Contents(both)).Count >= 2);
        Assert.NotEmpty(asked);
    }
}
