using System.Security.Cryptography;
using System.Text;
using NextCommander.Core.Vault;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests.Vault;

public sealed class CryptomatorProviderTests : IDisposable
{
    /// <summary>A low scrypt cost so the tests stay quick (real vaults use 32768).</summary>
    private const int TestCost = 1024;

    private readonly TempDir _tmp = new();
    private readonly ProviderRegistry _registry;
    private readonly CryptomatorFileSystemProvider _vaults;
    private readonly CancellationToken _ct = CancellationToken.None;

    public CryptomatorProviderTests()
    {
        _registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        _vaults = new CryptomatorFileSystemProvider(_registry);
        _registry.Register(_vaults);
    }

    public void Dispose()
    {
        _vaults.Dispose();
        _tmp.Dispose();
    }

    private async Task<VfsPath> NewVaultAsync(string password = "pass word")
    {
        var folder = _tmp.VPath("vault");
        return await _vaults.CreateVaultAsync(folder, password, _ct, TestCost);
    }

    private async Task WriteAsync(VfsPath path, byte[] data, bool overwrite = false)
    {
        await using var stream = await _vaults.OpenWriteAsync(path, overwrite, _ct);
        await stream.WriteAsync(data, _ct);
    }

    private async Task<byte[]> ReadAsync(VfsPath path)
    {
        await using var stream = await _vaults.OpenReadAsync(path, _ct);
        var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, _ct);
        return buffer.ToArray();
    }

    private async Task<string[]> NamesAsync(VfsPath folder) =>
        [.. (await _vaults.ListAsync(folder, _ct)).Select(e => e.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task A_new_vault_has_cryptomator_s_layout()
    {
        await NewVaultAsync();
        Assert.True(_tmp.Exists("vault/masterkey.cryptomator"));
        Assert.True(_tmp.Exists("vault/vault.cryptomator"));
        var data = Path.Combine(_tmp.Root, "vault", "d");
        var groups = Directory.GetDirectories(data);
        var root = Assert.Single(groups);
        Assert.Equal(2, Path.GetFileName(root).Length);
        var rootFolder = Assert.Single(Directory.GetDirectories(root));
        Assert.Equal(30, Path.GetFileName(rootFolder).Length);
        Assert.True(File.Exists(Path.Combine(rootFolder, "dirid.c9r")));
        Assert.True(await CryptomatorVault.IsVaultAsync(_registry, _tmp.VPath("vault"), _ct));
    }

    [Fact]
    public async Task Files_and_folders_round_trip()
    {
        var root = await NewVaultAsync();
        var docs = root.Combine("Belgeler");
        await _vaults.CreateDirectoryAsync(docs.Combine("İç içe"), _ct);
        var data = RandomNumberGenerator.GetBytes(150_000);
        var file = docs.Combine("büyük.bin");
        await WriteAsync(file, data);

        Assert.Equal(["Belgeler"], await NamesAsync(root));
        Assert.Equal(["büyük.bin", "İç içe"], await NamesAsync(docs));
        var entry = await _vaults.GetEntryAsync(file, _ct);
        Assert.NotNull(entry);
        Assert.Equal(data.Length, entry.Size);
        Assert.True((await _vaults.GetEntryAsync(docs, _ct))!.IsDirectory);
        Assert.Null(await _vaults.GetEntryAsync(docs.Combine("yok"), _ct));
        Assert.Equal(data, await ReadAsync(file));

        await using (var stream = await _vaults.OpenReadAsync(file, _ct))
        {
            Assert.True(stream.CanSeek);
            stream.Position = 70_000;
            var middle = new byte[40_000];
            await stream.ReadExactlyAsync(middle, _ct);
            Assert.Equal(data.AsSpan(70_000, 40_000).ToArray(), middle);
        }

        // nothing of the cleartext names is stored
        var stored = Directory.GetFileSystemEntries(Path.Combine(_tmp.Root, "vault"), "*", SearchOption.AllDirectories);
        Assert.DoesNotContain(stored, p => p.Contains("Belgeler", StringComparison.Ordinal) || p.Contains("büyük", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Writing_follows_the_overwrite_flag()
    {
        var root = await NewVaultAsync();
        var file = root.Combine("a.txt");
        await WriteAsync(file, Encoding.UTF8.GetBytes("first"));
        await Assert.ThrowsAnyAsync<IOException>(() => WriteAsync(file, Encoding.UTF8.GetBytes("second")));
        await WriteAsync(file, Encoding.UTF8.GetBytes("second!"), overwrite: true);
        Assert.Equal("second!", Encoding.UTF8.GetString(await ReadAsync(file)));
        await WriteAsync(root.Combine("empty"), []);
        Assert.Empty(await ReadAsync(root.Combine("empty")));
    }

    [Fact]
    public async Task Long_names_are_shortened()
    {
        var root = await NewVaultAsync();
        var longName = new string('n', 160) + ".txt";
        await WriteAsync(root.Combine(longName), Encoding.UTF8.GetBytes("long"));
        var longFolder = new string('f', 170);
        await _vaults.CreateDirectoryAsync(root.Combine(longFolder), _ct);
        await WriteAsync(root.Combine(longFolder).Combine("inside.txt"), Encoding.UTF8.GetBytes("in"));

        var rootStore = Directory.GetDirectories(Directory.GetDirectories(Path.Combine(_tmp.Root, "vault", "d"))
            .SelectMany(Directory.GetDirectories)
            .First(d => File.Exists(Path.Combine(d, "dirid.c9r")) && Directory.GetFileSystemEntries(d).Length == 3));
        Assert.Equal(2, rootStore.Count(d => d.EndsWith(".c9s", StringComparison.Ordinal)));

        Assert.Equal([longFolder, longName], await NamesAsync(root));
        Assert.Equal("long", Encoding.UTF8.GetString(await ReadAsync(root.Combine(longName))));
        Assert.Equal(["inside.txt"], await NamesAsync(root.Combine(longFolder)));

        // a long name renamed short and back
        await _vaults.MoveAsync(root.Combine(longName), root.Combine("short.txt"), false, _ct);
        Assert.Equal("long", Encoding.UTF8.GetString(await ReadAsync(root.Combine("short.txt"))));
        await _vaults.MoveAsync(root.Combine("short.txt"), root.Combine(longName + "2"), false, _ct);
        Assert.Equal("long", Encoding.UTF8.GetString(await ReadAsync(root.Combine(longName + "2"))));
        await _vaults.MoveAsync(root.Combine(longFolder), root.Combine("dir"), false, _ct);
        Assert.Equal(["inside.txt"], await NamesAsync(root.Combine("dir")));
    }

    [Fact]
    public async Task Rename_move_and_delete()
    {
        var root = await NewVaultAsync();
        await _vaults.CreateDirectoryAsync(root.Combine("a").Combine("b"), _ct);
        await WriteAsync(root.Combine("a").Combine("b").Combine("f.txt"), Encoding.UTF8.GetBytes("x"));
        await WriteAsync(root.Combine("top.txt"), Encoding.UTF8.GetBytes("t"));

        await _vaults.MoveAsync(root.Combine("top.txt"), root.Combine("a").Combine("moved.txt"), false, _ct);
        Assert.Equal(["a"], await NamesAsync(root));
        await _vaults.MoveAsync(root.Combine("a"), root.Combine("renamed"), false, _ct);
        Assert.Equal(["b", "moved.txt"], await NamesAsync(root.Combine("renamed")));
        Assert.Equal("x", Encoding.UTF8.GetString(await ReadAsync(root.Combine("renamed").Combine("b").Combine("f.txt"))));
        await Assert.ThrowsAnyAsync<IOException>(() => _vaults.MoveAsync(root.Combine("renamed"), root.Combine("renamed").Combine("b").Combine("in"), false, _ct));

        await Assert.ThrowsAnyAsync<IOException>(() => _vaults.DeleteAsync(root.Combine("renamed"), recursive: false, _ct));
        await _vaults.DeleteAsync(root.Combine("renamed").Combine("moved.txt"), recursive: false, _ct);
        var foldersBefore = Directory.GetDirectories(Path.Combine(_tmp.Root, "vault", "d"), "*", SearchOption.AllDirectories).Length;
        await _vaults.DeleteAsync(root.Combine("renamed"), recursive: true, _ct);
        Assert.Empty(await NamesAsync(root));
        // the storage folders of "renamed" and "b" are gone too
        var leftFiles = Directory.GetFiles(Path.Combine(_tmp.Root, "vault", "d"), "*", SearchOption.AllDirectories);
        Assert.Single(leftFiles); // the root's dirid.c9r
        Assert.True(Directory.GetDirectories(Path.Combine(_tmp.Root, "vault", "d"), "*", SearchOption.AllDirectories).Length < foldersBefore);
    }

    [Fact]
    public async Task A_locked_vault_asks_for_its_password_again()
    {
        var root = await NewVaultAsync("right");
        await WriteAsync(root.Combine("f.txt"), Encoding.UTF8.GetBytes("data"));
        var folder = CryptomatorFileSystemProvider.VaultFolderOf(root);
        Assert.Equal(_tmp.VPath("vault"), folder);
        _vaults.Lock(folder);
        Assert.False(_vaults.IsUnlocked(folder));

        await Assert.ThrowsAsync<VaultLockedException>(() => _vaults.ListAsync(root, _ct));

        var answers = new Queue<string?>(["wrong", "right"]);
        var retries = new List<bool>();
        _vaults.AskPassword = (f, retry, _) =>
        {
            retries.Add(retry);
            return Task.FromResult(answers.Dequeue());
        };
        Assert.Equal(["f.txt"], await NamesAsync(root));
        Assert.Equal([false, true], retries);

        _vaults.LockAll();
        _vaults.AskPassword = (_, _, _) => Task.FromResult<string?>(null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _vaults.ListAsync(root, _ct));

        await Assert.ThrowsAsync<VaultPasswordException>(() => _vaults.UnlockAsync(folder, "nope", _ct));
        await _vaults.UnlockAsync(folder, "right", _ct);
        Assert.Equal("data", Encoding.UTF8.GetString(await ReadAsync(root.Combine("f.txt"))));
    }

    [Fact]
    public async Task The_vault_file_opens_the_vault_and_its_root_goes_back()
    {
        var root = await NewVaultAsync();
        var vaultFile = _tmp.VPath("vault", "vault.cryptomator");
        var entry = new VfsEntry { Name = "vault.cryptomator", Path = vaultFile };
        Assert.True(_vaults.CanOpen(entry, force: false));
        Assert.Equal(root, _registry.FindContainerRoot(entry));
        Assert.Equal((_tmp.VPath("vault"), "vault.cryptomator"), _registry.OriginOf(root));
        Assert.Equal(root, VfsPath.Parse(root.Combine("x").ToString()).Parent);
    }

    [Fact]
    public async Task A_vault_is_made_only_in_an_empty_folder()
    {
        _tmp.Write("full/a.txt", "a");
        await Assert.ThrowsAnyAsync<IOException>(() => CryptomatorVault.CreateAsync(_registry, _tmp.VPath("full"), "p", _ct, TestCost));
    }

    [Fact]
    public async Task A_vault_of_another_format_is_refused()
    {
        _tmp.Write("old/vault.cryptomator", "eyJhbGciOiJIUzI1NiJ9.eyJmb3JtYXQiOjcsImNpcGhlckNvbWJvIjoiU0lWX0NUUk1BQyJ9.AAAA");
        var root = CryptomatorFileSystemProvider.RootOf(_tmp.VPath("old"));
        _vaults.AskPassword = (_, _, _) => Task.FromResult<string?>("x");
        await Assert.ThrowsAsync<NotSupportedException>(() => _vaults.ListAsync(root, _ct));
    }

    [Fact]
    public async Task The_real_scrypt_cost_unlocks()
    {
        var folder = _tmp.VPath("real");
        using (await CryptomatorVault.CreateAsync(_registry, folder, "pässword", _ct))
        {
        }
        var json = File.ReadAllText(Path.Combine(_tmp.Root, "real", "masterkey.cryptomator"));
        Assert.Contains("32768", json, StringComparison.Ordinal);
        using var vault = await CryptomatorVault.UnlockAsync(_registry, folder, "pässword", _ct);
        Assert.False(vault.IsLocked);
    }
}
