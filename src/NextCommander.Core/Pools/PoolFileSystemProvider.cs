using NextCommander.Core.Columns;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Pools;

/// <summary>
/// The selection pools as a place in a panel (user's request, 5 December 2026): <c>pool:///</c> lists the pools as
/// folders (F7 makes one, Shift+F6 renames, deleting one leaves its files alone), <c>pool:///name</c> lists the pool's
/// items. The items keep their real paths, so every operation (view, edit, copy, move, pack, rename, checksums ...)
/// works on the real files. An item found missing is dropped from the pool; one whose place cannot be reached now (a
/// server offline) stays in it and is left out of the list until it can be reached again.
/// </summary>
public sealed class PoolFileSystemProvider(PoolStore store, ProviderRegistry registry) : IFileSystemProvider
{
    public const string PoolScheme = "pool";

    /// <summary>At most this many items are looked up at a time (a pool on a server: one round trip each).</summary>
    private const int Lookups = 8;

    public string Scheme => PoolScheme;

    public ProviderCapabilities Capabilities => ProviderCapabilities.Read | ProviderCapabilities.Write | ProviderCapabilities.Rename;

    public PoolStore Store => store;

    /// <summary>The place of all pools.</summary>
    public static VfsPath Root { get; } = VfsPath.Parse("pool:///");

    /// <summary>The place of one pool.</summary>
    public static VfsPath PathOf(string name) => Root.Combine(name);

    /// <summary>The pool a path shows (null: the list of pools, or not a pool path).</summary>
    public static string? PoolOf(VfsPath? path) =>
        path is { Scheme: PoolScheme } && path.Path.Trim('/') is { Length: > 0 } name && !name.Contains('/', StringComparison.Ordinal) ? name : null;

    /// <summary>How many items of each pool could not be reached at its last listing (a server offline).</summary>
    public IReadOnlyDictionary<string, int> Unreachable => _unreachable;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _unreachable = new(StringComparer.OrdinalIgnoreCase);

    public async Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken)
    {
        if (directory.Path.Trim('/').Length == 0)
        {
            return [.. store.Names.Select(PoolEntry)];
        }
        if (PoolOf(directory) is not { } pool || store.NameOf(pool) is not { } name)
        {
            throw new DirectoryNotFoundException($"There is no pool named {directory.Path.Trim('/')}.");
        }
        var items = store.ItemsOf(name);
        var found = new VfsEntry?[items.Count];
        var missing = new List<VfsPath>();
        var unreachable = 0;
        using var gate = new SemaphoreSlim(Lookups);
        await Task.WhenAll(items.Select(async (path, i) =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var entry = await registry.Resolve(path).GetEntryAsync(path, cancellationToken).ConfigureAwait(false);
                if (entry is null)
                {
                    lock (missing)
                    {
                        missing.Add(path);
                    }
                }
                else
                {
                    found[i] = entry;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or TimeoutException
                or System.Net.Http.HttpRequestException or InvalidOperationException)
            {
                Interlocked.Increment(ref unreachable); // kept: it may be there when the place answers again
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);
        if (missing.Count > 0)
        {
            store.Remove(name, missing); // deleted or moved by another program
        }
        _unreachable[name] = unreachable;
        return [.. found.OfType<VfsEntry>()];
    }

    private static VfsEntry PoolEntry(string name) => new()
    {
        Name = name,
        Path = PathOf(name),
        IsDirectory = true,
        LastWriteTime = DateTime.Now,
    };

    public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (path.Path.Trim('/').Length == 0)
        {
            return Task.FromResult<VfsEntry?>(new VfsEntry { Name = string.Empty, Path = Root, IsDirectory = true, LastWriteTime = DateTime.Now });
        }
        return Task.FromResult(PoolOf(path) is { } pool && store.NameOf(pool) is { } name ? PoolEntry(name) : null);
    }

    public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        throw new IOException("A pool holds no files of its own: its items are where they were added from.");

    public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) =>
        throw new IOException("Files are not copied into a pool: they are added to it (drag them there, or Add to pool).");

    /// <summary>F7 in the list of pools: a new pool.</summary>
    public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var name = path.Path.Trim('/');
        if (name.Contains('/', StringComparison.Ordinal))
        {
            throw new IOException("A pool has no folders of its own: make the folder where its files are, then add it to the pool.");
        }
        if (name.Length > 0 && !store.Exists(name) && !store.Create(name))
        {
            throw new IOException(PoolStore.NameProblem(name) ?? $"A pool named {name} cannot be made.");
        }
        return Task.CompletedTask;
    }

    /// <summary>Deleting a pool: the pool goes, its files stay where they are.</summary>
    public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken)
    {
        if (PoolOf(path) is not { } name || !store.Delete(name))
        {
            throw new IOException($"There is no pool named {path.Path.Trim('/')}.");
        }
        return Task.CompletedTask;
    }

    /// <summary>Renaming a pool (Shift+F6 in the list of pools).</summary>
    public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken)
    {
        if (PoolOf(source) is not { } name || PoolOf(destination) is not { } newName || !store.Rename(name, newName))
        {
            throw new IOException(PoolStore.NameProblem(PoolOf(destination)) ?? $"The pool cannot be renamed to {destination.Path.Trim('/')}.");
        }
        return Task.CompletedTask;
    }

    public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>The "Location" column of a pool: the folder each item came from (any place), and the pool's view mode.</summary>
public sealed class PoolColumns : IColumnProvider
{
    public const string LocationField = "pool.location";

    public string Id => "pool";

    public string DisplayName => "Pool";

    public IReadOnlyList<ColumnField> Fields { get; } = [new(LocationField, "Location")];

    /// <summary>The view mode of a pool: the standard columns and the location, chosen by itself in a pool.</summary>
    public static ColumnSet ViewMode { get; } = new()
    {
        Name = "Pool",
        KeepStandardColumns = true,
        Columns = [new ColumnSpec { Field = LocationField, Width = 260 }],
    };

    public bool Supports(VfsEntry entry) => entry.Path.Scheme != PoolFileSystemProvider.PoolScheme;

    public Task<IReadOnlyDictionary<string, object?>> GetValuesAsync(VfsEntry entry, IReadOnlyCollection<string> fieldIds, ProviderRegistry registry,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            [LocationField] = LocationOf(entry.Path),
        });

    /// <summary>The folder of an item as the user reads it (an archive's inner folder with the archive's path).</summary>
    public static string? LocationOf(VfsPath path) => path.Parent?.ToDisplayString() ?? path.Container?.Parent?.ToDisplayString();
}
