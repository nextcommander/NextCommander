using System.Diagnostics;
using NextCommander.Core.Search;

namespace NextCommander.Core.Tests;

/// <summary>The index's folder totals: subtree sums kept per generation, the subfolders of a folder at once.</summary>
[Collection("FileIndex")]
public sealed class LocalFileIndexTotalsTests(ITestOutputHelper output) : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private string Root => Path.Combine(_dir.Root, "kök");

    private LocalFileIndex Create() => new([Root], Path.Combine(_dir.Root, "index", "files.idx")) { WatchDelay = TimeSpan.FromMilliseconds(50) };

    private void MakeTree()
    {
        _dir.Write(Path.Combine("kök", "a.txt"), new string('a', 10));
        _dir.Write(Path.Combine("kök", "Bir", "b.txt"), new string('b', 100));
        _dir.Write(Path.Combine("kök", "Bir", "Alt", "c.txt"), new string('c', 1000));
        _dir.Write(Path.Combine("kök", "Bir", "Alt", "Derin", "d.txt"), new string('d', 10000));
        _dir.Write(Path.Combine("kök", "İki", "e.txt"), new string('e', 7));
        Directory.CreateDirectory(Path.Combine(Root, "Boş"));
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition() && DateTime.UtcNow < until)
        {
            await Task.Delay(50);
        }
        Assert.True(condition());
    }

    [Fact]
    public async Task Folder_totals_sum_the_whole_subtree()
    {
        MakeTree();
        using var index = Create();
        await index.StartAsync();
        var sizes = index.FolderSizes([Root, Path.Combine(Root, "Bir"), Path.Combine(Root, "Bir", "Alt"), Path.Combine(Root, "Boş"), _dir.Root]);
        Assert.Equal([11117L, 11100L, 11000L, 0L, null], sizes);
        Assert.Equal(11100, index.FolderSize(Path.Combine(Root, "Bir")));
        Assert.True(index.KeptTotals >= 5); // every folder of the walk kept: Root, Bir, Alt, Derin, İki, Boş
    }

    [Fact]
    public async Task Subfolder_sizes_come_by_name_in_one_look()
    {
        MakeTree();
        using var index = Create();
        await index.StartAsync();
        var sizes = index.SubfolderSizes(Root)!;
        Assert.Equal(3, sizes.Count);
        Assert.Equal(11100, sizes["Bir"]);
        Assert.Equal(7, sizes["İki"]);
        Assert.Equal(0, sizes["Boş"]);
        Assert.Null(index.SubfolderSizes(_dir.Root)); // not covered
    }

    [Fact]
    public async Task A_change_of_the_index_drops_the_kept_totals()
    {
        MakeTree();
        using var index = Create();
        await index.StartAsync();
        Assert.Equal(11100, index.FolderSize(Path.Combine(Root, "Bir")));
        var generation = index.Generation;

        _dir.Write(Path.Combine("kök", "Bir", "Alt", "Derin", "yeni.txt"), new string('y', 5));
        await WaitAsync(() => index.Generation != generation && index.FolderSize(Path.Combine(Root, "Bir")) == 11105);
        Assert.Equal(11105 + 17, index.FolderSize(Root));
    }

    [Fact]
    public async Task Two_thousand_subfolders_are_summed_quickly()
    {
        for (var i = 0; i < 2000; i++)
        {
            _dir.Write(Path.Combine("kök", $"k{i:D4}", "iç", "f.txt"), new string('x', i % 50));
        }
        using var index = Create();
        await index.StartAsync();
        var watch = Stopwatch.StartNew();
        var sizes = index.SubfolderSizes(Root)!;
        var first = watch.Elapsed;
        watch.Restart();
        var again = index.SubfolderSizes(Root)!;
        var second = watch.Elapsed;
        Assert.Equal(2000, sizes.Count);
        Assert.Equal(49, sizes["k0049"]);
        Assert.Equal(sizes.Count, again.Count);
        Assert.True(first < TimeSpan.FromSeconds(1), $"first {first.TotalMilliseconds} ms");
        Assert.True(second < TimeSpan.FromSeconds(1), $"kept {second.TotalMilliseconds} ms");
        output.WriteLine($"2,000 subfolders: {first.TotalMilliseconds:F1} ms, kept {second.TotalMilliseconds:F1} ms");
    }
}
