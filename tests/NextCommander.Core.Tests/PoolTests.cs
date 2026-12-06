using NextCommander.Core.Pools;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Selection pools: the store kept in pools.json and the pool:// place a panel shows.</summary>
public sealed class PoolTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-pools-" + Guid.NewGuid().ToString("N")[..8]);

    public PoolTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "one"));
        Directory.CreateDirectory(Path.Combine(_root, "two", "folder"));
        File.WriteAllText(Path.Combine(_root, "one", "a.txt"), "1");
        File.WriteAllText(Path.Combine(_root, "two", "a.txt"), "2");
        File.WriteAllText(Path.Combine(_root, "two", "folder", "inner.txt"), "3");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private VfsPath P(params string[] parts) => VfsPath.Local(Path.Combine([_root, .. parts]));

    [Fact]
    public void The_last_used_pool_is_kept_follows_a_rename_and_goes_with_its_pool()
    {
        // user's request, 5 December 2026: Add to pool offers the last used pool first, also after a restart
        var file = Path.Combine(_root, "settings", "pools.json");
        var store = new PoolStore(file);
        Assert.Null(store.Last);
        store.Create("Photos");
        store.Last = "photos"; // any case: the pool's own spelling
        Assert.Equal("Photos", store.Last);
        Assert.Equal("Photos", new PoolStore(file).Last);

        store.Rename("Photos", "Pictures");
        Assert.Equal("Pictures", new PoolStore(file).Last);
        store.Last = "Unknown"; // no such pool: nothing changes
        Assert.Equal("Pictures", store.Last);

        store.Delete("Pictures");
        Assert.Null(store.Last);
        Assert.Null(new PoolStore(file).Last);
        Assert.Contains("\"Items\"", File.ReadAllText(file), StringComparison.Ordinal);
        Assert.DoesNotContain("\"Last\"", File.ReadAllText(file), StringComparison.Ordinal); // written only on the last used pool
    }

    [Fact]
    public void Pools_keep_their_items_in_order_and_are_read_back()
    {
        var file = Path.Combine(_root, "settings", "pools.json");
        var store = new PoolStore(file);
        Assert.Equal([PoolStore.DefaultName], store.Names); // one pool is always there
        Assert.Equal(2, store.Add("Default Pool", [P("one", "a.txt"), P("two", "a.txt")]));
        Assert.Equal(0, store.Add("default pool", [P("one", "a.txt")])); // no item twice, the name case-insensitive
        Assert.True(store.Create("Reports, 2025"));
        Assert.False(store.Create("reports, 2025"));
        Assert.False(store.Create("a/b"));
        store.Add("Reports, 2025", [P("two", "folder")]);

        var again = new PoolStore(file);
        Assert.Equal(["Default Pool", "Reports, 2025"], again.Names);
        Assert.Equal([P("one", "a.txt"), P("two", "a.txt")], again.ItemsOf("Default Pool"));

        // moved by the program: the item and what is inside a folder go along
        again.Moved(P("two", "folder"), P("two", "renamed"));
        Assert.Equal([P("two", "renamed")], again.ItemsOf("Reports, 2025"));
        again.Add("Default Pool", [P("two", "renamed", "inner.txt")]);
        again.Moved(P("two", "renamed"), P("moved"));
        Assert.Contains(P("moved", "inner.txt"), again.ItemsOf("Default Pool"));

        Assert.Equal(1, again.Remove("Default Pool", [P("one", "a.txt")]));
        Assert.True(again.Rename("Default Pool", "Work"));
        Assert.False(again.Rename("Work", "Reports, 2025"));
        Assert.True(again.Delete("Work"));
        Assert.True(again.Delete("Reports, 2025"));
        Assert.Equal([PoolStore.DefaultName], again.Names); // the last one gone: an empty pool again
        Assert.Empty(again.ItemsOf(PoolStore.DefaultName));
    }

    [Fact]
    public void The_old_default_pool_is_read_as_the_default_pool()
    {
        var file = Path.Combine(_root, "settings", "pools.json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $$"""[{"Name":"Pool","Items":[{{System.Text.Json.JsonSerializer.Serialize(P("one", "a.txt").ToString())}}],"Last":true},{"Name":"Work","Items":[]}]""");

        var store = new PoolStore(file);
        Assert.Equal(["Default Pool", "Work"], store.Names);
        Assert.Equal([P("one", "a.txt")], store.ItemsOf("Default Pool"));
        Assert.Equal("Default Pool", store.Last);

        // a pool of the new name there already: the old one keeps its name
        File.WriteAllText(file, """[{"Name":"Pool","Items":[]},{"Name":"Default Pool","Items":[]}]""");
        Assert.Equal(["Pool", "Default Pool"], new PoolStore(file).Names);
    }

    [Fact]
    public async Task A_pool_lists_the_real_files_and_drops_the_missing_ones()
    {
        var store = new PoolStore(null);
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var provider = new PoolFileSystemProvider(store, registry);
        registry.Register(provider);
        store.Add("Default Pool", [P("one", "a.txt"), P("two", "a.txt"), P("two", "folder"), P("gone.txt")]);

        var pools = await provider.ListAsync(PoolFileSystemProvider.Root, CancellationToken.None);
        Assert.Equal("Default Pool", Assert.Single(pools).Name);
        Assert.True(pools[0].IsDirectory);

        var items = await registry.Resolve(PoolFileSystemProvider.PathOf("Default Pool")).ListAsync(PoolFileSystemProvider.PathOf("Default Pool"), CancellationToken.None);
        Assert.Equal([P("one", "a.txt"), P("two", "a.txt"), P("two", "folder")], items.Select(i => i.Path));
        Assert.True(items[2].IsDirectory);
        Assert.Equal(3, store.CountOf("Default Pool")); // the missing one dropped
        Assert.Equal(Path.Combine(_root, "two"), PoolColumns.LocationOf(items[1].Path));

        // F7, Shift+F6, F8 in the list of pools: a new pool, renamed, deleted (its files stay)
        await provider.CreateDirectoryAsync(PoolFileSystemProvider.PathOf("New"), CancellationToken.None);
        await provider.MoveAsync(PoolFileSystemProvider.PathOf("New"), PoolFileSystemProvider.PathOf("Later"), false, CancellationToken.None);
        Assert.Equal(["Default Pool", "Later"], store.Names);
        await provider.DeleteAsync(PoolFileSystemProvider.PathOf("Default Pool"), true, CancellationToken.None);
        Assert.True(File.Exists(Path.Combine(_root, "one", "a.txt")));
        Assert.Equal(["Later"], store.Names);
        Assert.Null(await provider.GetEntryAsync(PoolFileSystemProvider.PathOf("Default Pool"), CancellationToken.None));
        Assert.Equal("Later", PoolFileSystemProvider.PoolOf(PoolFileSystemProvider.PathOf("Later")));
        Assert.Null(PoolFileSystemProvider.PoolOf(PoolFileSystemProvider.Root));
        await Assert.ThrowsAsync<IOException>(() => provider.OpenWriteAsync(PoolFileSystemProvider.PathOf("Later").Combine("x.txt"), true, CancellationToken.None));
    }
}
