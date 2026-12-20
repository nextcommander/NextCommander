using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Vault;

/// <summary>
/// An unlocked Cryptomator vault (format 8, SIV_GCM) in a folder of any file system of the registry. Works on the
/// cleartext paths of <see cref="CryptomatorFileSystemProvider"/> (only their <see cref="VfsPath.Path"/> is used) and
/// keeps the vault's layout: the folder ids under <c>d/</c>, a ".c9r" item per name (a file, or a folder holding
/// <c>dir.c9r</c> / <c>symlink.c9r</c>), names longer than the shortening threshold as a ".c9s" folder with
/// <c>name.c9s</c>, and a <c>dirid.c9r</c> backup in every folder's storage folder.
/// </summary>
public sealed class CryptomatorVault : IDisposable
{
    public const string DataFolder = "d";

    internal const string DirFile = "dir.c9r";
    internal const string SymlinkFile = "symlink.c9r";
    internal const string ContentsFile = "contents.c9r";
    internal const string NameFile = "name.c9s";
    internal const string DirIdBackupFile = "dirid.c9r";
    internal const string ItemExtension = ".c9r";
    internal const string ShortenedExtension = ".c9s";

    /// <summary>The largest small file of the layout read (a folder id, a long name, a link's target).</summary>
    private const int MaxSmallFile = 64 * 1024;

    /// <summary>Items classified at the same time while listing (each may need a request to the storage).</summary>
    private const int ListingParallelism = 8;

    private readonly ProviderRegistry _registry;
    private readonly VaultCryptor _cryptor;

    /// <summary>The folder ids read, by the storage item (".c9r" / ".c9s" folder) holding them.</summary>
    private readonly ConcurrentDictionary<VfsPath, string> _dirIds = new();

    private CryptomatorVault(ProviderRegistry registry, VfsPath folder, VaultConfig config, VaultCryptor cryptor)
    {
        _registry = registry;
        Folder = folder;
        Config = config;
        _cryptor = cryptor;
    }

    /// <summary>The folder holding vault.cryptomator, masterkey.cryptomator and d/.</summary>
    public VfsPath Folder { get; }

    public VaultConfig Config { get; }

    public bool IsLocked => _cryptor.IsDisposed;

    private IFileSystemProvider Storage => _registry.Resolve(Folder);

    /// <summary>Zeroes the keys; the vault cannot be used afterwards.</summary>
    public void Lock()
    {
        _cryptor.Dispose();
        _dirIds.Clear();
    }

    public void Dispose() => Lock();

    // ---------------------------------------------------------------- opening and creating

    /// <summary>Whether <paramref name="folder"/> holds a vault.cryptomator file.</summary>
    public static async Task<bool> IsVaultAsync(ProviderRegistry registry, VfsPath folder, CancellationToken cancellationToken)
    {
        try
        {
            var entry = await registry.Resolve(folder).GetEntryAsync(folder.Combine(VaultConfig.FileName), cancellationToken).ConfigureAwait(false);
            return entry is { IsDirectory: false };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Reads vault.cryptomator and refuses a vault this program cannot open (before the password is asked).</summary>
    public static async Task<VaultConfig> ReadConfigAsync(ProviderRegistry registry, VfsPath folder, CancellationToken cancellationToken)
    {
        var bytes = await ReadSmallAsync(registry.Resolve(folder), folder.Combine(VaultConfig.FileName), cancellationToken).ConfigureAwait(false);
        var config = VaultConfig.Parse(Encoding.ASCII.GetString(bytes));
        config.CheckSupported();
        return config;
    }

    /// <summary>
    /// Unlocks the vault in <paramref name="folder"/>: <see cref="VaultPasswordException"/> for a wrong password,
    /// <see cref="NotSupportedException"/> for a format this program cannot read.
    /// </summary>
    public static async Task<CryptomatorVault> UnlockAsync(ProviderRegistry registry, VfsPath folder, string password, CancellationToken cancellationToken)
    {
        var config = await ReadConfigAsync(registry, folder, cancellationToken).ConfigureAwait(false);
        var file = await ReadSmallAsync(registry.Resolve(folder), folder.Combine(config.MasterkeyFileName), cancellationToken).ConfigureAwait(false);
        // scrypt takes a moment: not on the caller's (UI) thread
        var key = await Task.Run(() => Masterkey.FromFile(file, password), cancellationToken).ConfigureAwait(false);
        try
        {
            config.Verify(key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
        return new CryptomatorVault(registry, folder, config, new VaultCryptor(key));
    }

    /// <summary>
    /// Makes a new vault in the empty folder <paramref name="folder"/> (made when missing): masterkey.cryptomator,
    /// vault.cryptomator and the root folder's storage folder. Returns it unlocked.
    /// </summary>
    public static async Task<CryptomatorVault> CreateAsync(ProviderRegistry registry, VfsPath folder, string password, CancellationToken cancellationToken, int scryptCost = Masterkey.DefaultScryptCost)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        var storage = registry.Resolve(folder);
        var existing = await storage.GetEntryAsync(folder, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await storage.CreateDirectoryAsync(folder, cancellationToken).ConfigureAwait(false);
        }
        else if (!existing.IsDirectory)
        {
            throw new IOException("A vault can only be made in a folder.");
        }
        else if ((await storage.ListAsync(folder, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            throw new IOException("A vault can only be made in an empty folder.");
        }

        var key = Masterkey.Generate();
        try
        {
            var masterkeyFile = await Task.Run(() => key.ToFile(password, scryptCost), cancellationToken).ConfigureAwait(false);
            await WriteBytesAsync(storage, folder.Combine(Masterkey.FileName), masterkeyFile, cancellationToken).ConfigureAwait(false);
            var token = VaultConfig.Create(key);
            await WriteBytesAsync(storage, folder.Combine(VaultConfig.FileName), Encoding.ASCII.GetBytes(token), cancellationToken).ConfigureAwait(false);
            var vault = new CryptomatorVault(registry, folder, VaultConfig.Parse(token), new VaultCryptor(key));
            await vault.CreateStorageFolderAsync(string.Empty, cancellationToken).ConfigureAwait(false);
            return vault;
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    // ---------------------------------------------------------------- the layout

    internal enum NodeKind
    {
        File,
        Directory,
        Symlink,
    }

    /// <summary>A cleartext item and where it is stored.</summary>
    internal sealed record Node(string Name, NodeKind Kind, VfsPath Item, bool Shortened, VfsEntry ItemEntry, VfsEntry ContentEntry, string? DirId);

    /// <summary>The storage folder of a folder id.</summary>
    private VfsPath DirPath(string dirId)
    {
        var (group, rest) = _cryptor.DirectoryPath(dirId);
        return Folder.Combine(DataFolder).Combine(group).Combine(rest);
    }

    /// <summary>The storage item of <paramref name="name"/> in the folder <paramref name="parentDirId"/>: its path, its encrypted name and whether it is shortened.</summary>
    private (VfsPath Item, string Encrypted, bool Shortened) ItemOf(string parentDirId, string name)
    {
        var encrypted = _cryptor.EncryptName(name, parentDirId);
        var shortened = encrypted.Length > Config.ShorteningThreshold;
        return (DirPath(parentDirId).Combine(shortened ? VaultCryptor.ShortenedName(encrypted) : encrypted), encrypted, shortened);
    }

    private static string[] Segments(VfsPath path) => path.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private async Task<Node?> ResolveAsync(string parentDirId, string name, CancellationToken cancellationToken)
    {
        var (item, _, shortened) = ItemOf(parentDirId, name);
        var entry = await Storage.GetEntryAsync(item, cancellationToken).ConfigureAwait(false);
        return entry is null ? null : await ClassifyAsync(name, item, entry, shortened, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What a storage item is; null when it is none of the layout's.</summary>
    private async Task<Node?> ClassifyAsync(string name, VfsPath item, VfsEntry entry, bool shortened, CancellationToken cancellationToken)
    {
        if (!entry.IsDirectory)
        {
            return shortened ? null : new Node(name, NodeKind.File, item, false, entry, entry, null);
        }
        if (_dirIds.TryGetValue(item, out var known))
        {
            return new Node(name, NodeKind.Directory, item, shortened, entry, entry, known);
        }
        var children = await Storage.ListAsync(item, cancellationToken).ConfigureAwait(false);
        if (children.FirstOrDefault(c => !c.IsDirectory && c.Name == DirFile) is { } dirFile)
        {
            var id = Encoding.UTF8.GetString(await ReadSmallAsync(Storage, dirFile.Path, cancellationToken).ConfigureAwait(false)).Trim();
            if (id.Length == 0 || id.Length > 1024 || id.Contains('/', StringComparison.Ordinal))
            {
                return null;
            }
            _dirIds[item] = id;
            return new Node(name, NodeKind.Directory, item, shortened, entry, entry, id);
        }
        if (children.FirstOrDefault(c => !c.IsDirectory && c.Name == SymlinkFile) is { } link)
        {
            return new Node(name, NodeKind.Symlink, item, shortened, entry, link, null);
        }
        if (shortened && children.FirstOrDefault(c => !c.IsDirectory && c.Name == ContentsFile) is { } contents)
        {
            return new Node(name, NodeKind.File, item, true, entry, contents, null);
        }
        return null;
    }

    /// <summary>The folder id of the parent of <paramref name="segments"/> and the node of its last segment (null: not there).</summary>
    private async Task<(string ParentDirId, Node? Node)> LocateAsync(string[] segments, CancellationToken cancellationToken)
    {
        var dirId = string.Empty;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var node = await ResolveAsync(dirId, segments[i], cancellationToken).ConfigureAwait(false);
            if (node is not { Kind: NodeKind.Directory, DirId: { } id })
            {
                throw new DirectoryNotFoundException("The folder " + string.Join('/', segments[..(i + 1)]) + " is not in the vault.");
            }
            dirId = id;
        }
        return (dirId, await ResolveAsync(dirId, segments[^1], cancellationToken).ConfigureAwait(false));
    }

    /// <summary>The folder id of a cleartext folder.</summary>
    private async Task<string> DirIdOfAsync(VfsPath directory, CancellationToken cancellationToken)
    {
        var segments = Segments(directory);
        if (segments.Length == 0)
        {
            return string.Empty;
        }
        var (_, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
        return node is { Kind: NodeKind.Directory, DirId: { } id } ? id : throw new DirectoryNotFoundException(directory.ToString());
    }

    private static bool IsValidName(string name) =>
        name.Length > 0 && name is not "." and not ".." && !name.Contains('/', StringComparison.Ordinal) && !name.Contains('\0', StringComparison.Ordinal);

    private async Task<VfsEntry> ToEntryAsync(Node node, VfsPath path, CancellationToken cancellationToken)
    {
        switch (node.Kind)
        {
            case NodeKind.Directory:
                return new VfsEntry { Name = node.Name, Path = path, IsDirectory = true, LastWriteTime = node.ItemEntry.LastWriteTime, CreationTime = node.ItemEntry.CreationTime };
            case NodeKind.Symlink:
                string? target = null;
                try
                {
                    target = Encoding.UTF8.GetString(await ReadDecryptedSmallAsync(node.ContentEntry, cancellationToken).ConfigureAwait(false));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    // a damaged link is still listed
                }
                return new VfsEntry { Name = node.Name, Path = path, IsLink = true, LinkTarget = target, LastWriteTime = node.ItemEntry.LastWriteTime, CreationTime = node.ItemEntry.CreationTime };
            default:
                var content = node.ContentEntry;
                return new VfsEntry
                {
                    Name = node.Name,
                    Path = path,
                    Size = VaultCryptor.CleartextSize(content.Size),
                    LastWriteTime = content.LastWriteTime,
                    CreationTime = content.CreationTime,
                    LastAccessTime = content.LastAccessTime,
                };
        }
    }

    // ---------------------------------------------------------------- the file system

    public async Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken)
    {
        var dirId = await DirIdOfAsync(directory, cancellationToken).ConfigureAwait(false);
        var children = await Storage.ListAsync(DirPath(dirId), cancellationToken).ConfigureAwait(false);
        var results = new VfsEntry?[children.Count];
        using var gate = new SemaphoreSlim(ListingParallelism);
        var tasks = children.Select(async (child, index) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                results[index] = await ListedEntryAsync(directory, dirId, child, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        });
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return [.. results.OfType<VfsEntry>()];
    }

    /// <summary>The cleartext entry of one stored item of a folder; null for the layout's own files and items that cannot be read.</summary>
    private async Task<VfsEntry?> ListedEntryAsync(VfsPath directory, string dirId, VfsEntry child, CancellationToken cancellationToken)
    {
        try
        {
            string name;
            bool shortened;
            if (child.Name == DirIdBackupFile)
            {
                return null;
            }
            if (child.Name.EndsWith(ItemExtension, StringComparison.Ordinal))
            {
                name = _cryptor.DecryptName(child.Name[..^ItemExtension.Length], dirId);
                shortened = false;
            }
            else if (child.IsDirectory && child.Name.EndsWith(ShortenedExtension, StringComparison.Ordinal))
            {
                var full = Encoding.UTF8.GetString(await ReadSmallAsync(Storage, child.Path.Combine(NameFile), cancellationToken).ConfigureAwait(false)).Trim();
                if (!full.EndsWith(ItemExtension, StringComparison.Ordinal))
                {
                    return null;
                }
                name = _cryptor.DecryptName(full[..^ItemExtension.Length], dirId);
                shortened = true;
            }
            else
            {
                return null;
            }
            if (!IsValidName(name))
            {
                return null;
            }
            var node = await ClassifyAsync(name, child.Path, child, shortened, cancellationToken).ConfigureAwait(false);
            return node is null ? null : await ToEntryAsync(node, directory.Combine(name), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or FileNotFoundException or DirectoryNotFoundException)
        {
            // not an item of this folder (another key, a damaged name, gone meanwhile)
            return null;
        }
    }

    public async Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var segments = Segments(path);
        if (segments.Length == 0)
        {
            var root = await Storage.GetEntryAsync(DirPath(string.Empty), cancellationToken).ConfigureAwait(false);
            return new VfsEntry { Name = string.Empty, Path = path, IsDirectory = true, LastWriteTime = root?.LastWriteTime ?? default, CreationTime = root?.CreationTime };
        }
        try
        {
            var (_, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
            return node is null ? null : await ToEntryAsync(node, path, cancellationToken).ConfigureAwait(false);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public async Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var segments = Segments(path);
        if (segments.Length == 0)
        {
            throw new UnauthorizedAccessException("The vault's root is a folder.");
        }
        var (_, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
        return node switch
        {
            null => throw new FileNotFoundException("The file is not in the vault.", path.ToString()),
            { Kind: NodeKind.Directory } => throw new UnauthorizedAccessException(path + " is a folder."),
            _ => await OpenDecryptingAsync(node.ContentEntry, cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<DecryptingStream> OpenDecryptingAsync(VfsEntry stored, CancellationToken cancellationToken)
    {
        var inner = await Storage.OpenReadAsync(stored.Path, cancellationToken).ConfigureAwait(false);
        return await DecryptingStream.OpenAsync(_cryptor, inner, stored.Size, cancellationToken).ConfigureAwait(false);
    }

    public async Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken)
    {
        var segments = Segments(path);
        if (segments.Length == 0)
        {
            throw new UnauthorizedAccessException("The vault's root is a folder.");
        }
        var (parentDirId, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
        if (node is not null)
        {
            if (node.Kind == NodeKind.Directory)
            {
                throw new IOException(path + " is a folder.");
            }
            if (!overwrite)
            {
                throw new IOException("The file " + path + " already exists.");
            }
            if (node.Kind == NodeKind.Symlink)
            {
                await Storage.DeleteAsync(node.Item, recursive: true, cancellationToken).ConfigureAwait(false);
                node = null;
            }
        }
        var (item, encrypted, shortened) = ItemOf(parentDirId, segments[^1]);
        var content = item;
        if (shortened)
        {
            if (node is null)
            {
                await Storage.CreateDirectoryAsync(item, cancellationToken).ConfigureAwait(false);
                await WriteBytesAsync(Storage, item.Combine(NameFile), Encoding.UTF8.GetBytes(encrypted), cancellationToken).ConfigureAwait(false);
            }
            content = item.Combine(ContentsFile);
        }
        var inner = await Storage.OpenWriteAsync(content, overwrite: node is not null, cancellationToken).ConfigureAwait(false);
        return new EncryptingStream(_cryptor, inner);
    }

    public async Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var dirId = string.Empty;
        foreach (var name in Segments(path))
        {
            var node = await ResolveAsync(dirId, name, cancellationToken).ConfigureAwait(false);
            if (node is null)
            {
                dirId = await NewDirectoryAsync(dirId, name, cancellationToken).ConfigureAwait(false);
            }
            else if (node is { Kind: NodeKind.Directory, DirId: { } id })
            {
                dirId = id;
            }
            else
            {
                throw new IOException("A file named " + name + " is in the way of the folder " + path + ".");
            }
        }
    }

    /// <summary>Makes the folder <paramref name="name"/> in <paramref name="parentDirId"/>; returns its new id.</summary>
    private async Task<string> NewDirectoryAsync(string parentDirId, string name, CancellationToken cancellationToken)
    {
        if (!IsValidName(name))
        {
            throw new IOException("The name " + name + " cannot be used.");
        }
        var id = Guid.NewGuid().ToString();
        var (item, encrypted, shortened) = ItemOf(parentDirId, name);
        await Storage.CreateDirectoryAsync(item, cancellationToken).ConfigureAwait(false);
        if (shortened)
        {
            await WriteBytesAsync(Storage, item.Combine(NameFile), Encoding.UTF8.GetBytes(encrypted), cancellationToken).ConfigureAwait(false);
        }
        await WriteBytesAsync(Storage, item.Combine(DirFile), Encoding.UTF8.GetBytes(id), cancellationToken).ConfigureAwait(false);
        await CreateStorageFolderAsync(id, cancellationToken).ConfigureAwait(false);
        _dirIds[item] = id;
        return id;
    }

    /// <summary>The storage folder of a folder id with its dirid.c9r backup (Cryptomator 1.7+).</summary>
    private async Task CreateStorageFolderAsync(string dirId, CancellationToken cancellationToken)
    {
        var folder = DirPath(dirId);
        await Storage.CreateDirectoryAsync(folder, cancellationToken).ConfigureAwait(false);
        var inner = await Storage.OpenWriteAsync(folder.Combine(DirIdBackupFile), overwrite: true, cancellationToken).ConfigureAwait(false);
        await using var stream = new EncryptingStream(_cryptor, inner);
        await stream.WriteAsync(Encoding.UTF8.GetBytes(dirId), cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken)
    {
        var segments = Segments(path);
        if (segments.Length == 0)
        {
            throw new IOException("The vault's root cannot be deleted from inside the vault.");
        }
        var (_, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            throw new FileNotFoundException("The item is not in the vault.", path.ToString());
        }
        if (node is { Kind: NodeKind.Directory, DirId: { } id })
        {
            var folder = DirPath(id);
            if (!recursive)
            {
                var stored = await ListOrEmptyAsync(folder, cancellationToken).ConfigureAwait(false);
                if (stored.Any(c => c.Name != DirIdBackupFile))
                {
                    throw new IOException("The folder " + path + " is not empty.");
                }
            }
            else
            {
                await DeleteDescendantsAsync(id, [], cancellationToken).ConfigureAwait(false);
            }
            if (await Storage.GetEntryAsync(folder, cancellationToken).ConfigureAwait(false) is not null)
            {
                await Storage.DeleteAsync(folder, recursive: true, cancellationToken).ConfigureAwait(false);
            }
            await Storage.DeleteAsync(node.Item, recursive: true, cancellationToken).ConfigureAwait(false);
            _dirIds.TryRemove(node.Item, out _);
            return;
        }
        await Storage.DeleteAsync(node.Item, recursive: node.ItemEntry.IsDirectory, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes the storage folders of every folder below the folder <paramref name="dirId"/>.</summary>
    private async Task DeleteDescendantsAsync(string dirId, HashSet<string> seen, CancellationToken cancellationToken)
    {
        if (!seen.Add(dirId))
        {
            return;
        }
        foreach (var child in await ListOrEmptyAsync(DirPath(dirId), cancellationToken).ConfigureAwait(false))
        {
            if (!child.IsDirectory)
            {
                continue;
            }
            var dirFile = await Storage.GetEntryAsync(child.Path.Combine(DirFile), cancellationToken).ConfigureAwait(false);
            if (dirFile is not { IsDirectory: false })
            {
                continue;
            }
            var childId = Encoding.UTF8.GetString(await ReadSmallAsync(Storage, dirFile.Path, cancellationToken).ConfigureAwait(false)).Trim();
            if (childId.Length == 0 || childId.Contains('/', StringComparison.Ordinal))
            {
                continue;
            }
            await DeleteDescendantsAsync(childId, seen, cancellationToken).ConfigureAwait(false);
            var folder = DirPath(childId);
            if (await Storage.GetEntryAsync(folder, cancellationToken).ConfigureAwait(false) is not null)
            {
                await Storage.DeleteAsync(folder, recursive: true, cancellationToken).ConfigureAwait(false);
            }
            _dirIds.TryRemove(child.Path, out _);
        }
    }

    private async Task<IReadOnlyList<VfsEntry>> ListOrEmptyAsync(VfsPath folder, CancellationToken cancellationToken)
    {
        try
        {
            return await Storage.ListAsync(folder, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DirectoryNotFoundException or FileNotFoundException)
        {
            return [];
        }
    }

    /// <summary>Renames / moves inside the vault: the name is encrypted again; a folder keeps its id (only its item moves).</summary>
    public async Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken)
    {
        var from = Segments(source);
        var to = Segments(destination);
        if (from.Length == 0 || to.Length == 0)
        {
            throw new IOException("The vault's root cannot be moved.");
        }
        if (from.SequenceEqual(to, StringComparer.Ordinal))
        {
            return;
        }
        var (_, node) = await LocateAsync(from, cancellationToken).ConfigureAwait(false);
        if (node is null)
        {
            throw new FileNotFoundException("The item is not in the vault.", source.ToString());
        }
        if (node.Kind == NodeKind.Directory && to.Length > from.Length && to.Take(from.Length).SequenceEqual(from, StringComparer.Ordinal))
        {
            throw new IOException("A folder cannot be moved into itself.");
        }
        var (targetDirId, existing) = await LocateAsync(to, cancellationToken).ConfigureAwait(false);
        if (existing is not null)
        {
            if (!overwrite)
            {
                throw new IOException("The item " + destination + " already exists.");
            }
            if (existing.Kind == NodeKind.Directory || node.Kind == NodeKind.Directory)
            {
                throw new IOException("A folder cannot replace or be replaced by moving: " + destination + ".");
            }
            await Storage.DeleteAsync(existing.Item, recursive: existing.ItemEntry.IsDirectory, cancellationToken).ConfigureAwait(false);
        }
        if (!IsValidName(to[^1]))
        {
            throw new IOException("The name " + to[^1] + " cannot be used.");
        }

        var (item, encrypted, shortened) = ItemOf(targetDirId, to[^1]);
        var storage = Storage;
        if (node.Kind == NodeKind.File && !node.Shortened && shortened)
        {
            await storage.CreateDirectoryAsync(item, cancellationToken).ConfigureAwait(false);
            await WriteBytesAsync(storage, item.Combine(NameFile), Encoding.UTF8.GetBytes(encrypted), cancellationToken).ConfigureAwait(false);
            await storage.MoveAsync(node.Item, item.Combine(ContentsFile), false, cancellationToken).ConfigureAwait(false);
        }
        else if (node.Kind == NodeKind.File && node.Shortened && !shortened)
        {
            await storage.MoveAsync(node.ContentEntry.Path, item, false, cancellationToken).ConfigureAwait(false);
            await storage.DeleteAsync(node.Item, recursive: true, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // the same form: the item (a file or a folder) moves whole
            await storage.MoveAsync(node.Item, item, false, cancellationToken).ConfigureAwait(false);
            if (shortened)
            {
                await WriteBytesAsync(storage, item.Combine(NameFile), Encoding.UTF8.GetBytes(encrypted), cancellationToken).ConfigureAwait(false);
            }
            else if (node.Shortened)
            {
                await storage.DeleteAsync(item.Combine(NameFile), recursive: false, cancellationToken).ConfigureAwait(false);
            }
        }
        if (node.DirId is { } dirId)
        {
            _dirIds.TryRemove(node.Item, out _);
            _dirIds[item] = dirId;
        }
    }

    public async Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken)
    {
        var segments = Segments(path);
        VfsPath target;
        if (segments.Length == 0)
        {
            target = DirPath(string.Empty);
        }
        else
        {
            var (_, node) = await LocateAsync(segments, cancellationToken).ConfigureAwait(false);
            target = node is null
                ? throw new FileNotFoundException("The item is not in the vault.", path.ToString())
                : node.Kind == NodeKind.File ? node.ContentEntry.Path : node.Item;
        }
        await Storage.SetTimesAsync(target, creationTime, lastWriteTime, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- small files

    private static async Task<byte[]> ReadSmallAsync(IFileSystemProvider storage, VfsPath path, CancellationToken cancellationToken)
    {
        var stream = await storage.OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await ReadBoundedAsync(stream, path, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<byte[]> ReadDecryptedSmallAsync(VfsEntry stored, CancellationToken cancellationToken)
    {
        var stream = await OpenDecryptingAsync(stored, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await ReadBoundedAsync(stream, stored.Path, cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, VfsPath path, CancellationToken cancellationToken)
    {
        var buffer = new byte[MaxSmallFile + 1];
        var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        return read > MaxSmallFile ? throw new InvalidDataException("The file " + path + " is too large for the vault's layout.") : buffer[..read];
    }

    private static async Task WriteBytesAsync(IFileSystemProvider storage, VfsPath path, byte[] data, CancellationToken cancellationToken)
    {
        var stream = await storage.OpenWriteAsync(path, overwrite: true, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await stream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        }
    }
}
