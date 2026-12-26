using System.Diagnostics;
using NextCommander.Core.Imaging;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>Duplicate files' "Similar pictures": the perceptual hash, the hash index, grouping by likeness and the hash cache.</summary>
public sealed class SimilarPicturesTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    /// <summary>A gray "photo": soft blobs and a gradient chosen by <paramref name="seed"/>, drawn at any size.</summary>
    private static byte[] Scene(int seed, int width, int height)
    {
        var random = new Random(seed);
        var blobs = Enumerable.Range(0, 6).Select(_ => (X: random.NextDouble(), Y: random.NextDouble(), R: 0.08 + random.NextDouble() * 0.25, V: random.NextDouble() * 200 - 100)).ToList();
        var (gx, gy) = (random.NextDouble() * 120 - 60, random.NextDouble() * 120 - 60);
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                double u = (x + 0.5) / width, v = (y + 0.5) / height;
                var value = 128 + gx * (u - 0.5) + gy * (v - 0.5);
                foreach (var b in blobs)
                {
                    var d2 = ((u - b.X) * (u - b.X) + (v - b.Y) * (v - b.Y)) / (b.R * b.R);
                    value += b.V * Math.Exp(-d2);
                }
                pixels[y * width + x] = (byte)Math.Clamp(value, 0, 255);
            }
        }
        return pixels;
    }

    /// <summary>The picture with a little noise (as saving again with a lower quality does) and a brightness shift.</summary>
    private static byte[] Recompressed(byte[] pixels, int seed, int noise, int brighter)
    {
        var random = new Random(seed);
        return pixels.Select(p => (byte)Math.Clamp(p + brighter + random.Next(-noise, noise + 1), 0, 255)).ToArray();
    }

    [Fact]
    public void The_same_picture_resized_or_saved_again_has_a_near_hash_and_another_picture_a_far_one()
    {
        var original = PerceptualHash.DHash(Scene(1, 1200, 900), 1200, 900);
        var smaller = PerceptualHash.DHash(Scene(1, 300, 225), 300, 225);
        var tiny = PerceptualHash.DHash(Scene(1, 40, 30), 40, 30);
        var noisy = PerceptualHash.DHash(Recompressed(Scene(1, 600, 450), 7, noise: 6, brighter: 12), 600, 450);
        var other = PerceptualHash.DHash(Scene(2, 1200, 900), 1200, 900);
        var third = PerceptualHash.DHash(Scene(3, 800, 600), 800, 600);

        Assert.True(PerceptualHash.Distance(original, smaller) <= 4, $"resized: {PerceptualHash.Distance(original, smaller)}");
        Assert.True(PerceptualHash.Distance(original, tiny) <= 6, $"thumbnail: {PerceptualHash.Distance(original, tiny)}");
        Assert.True(PerceptualHash.Distance(original, noisy) <= 6, $"recompressed: {PerceptualHash.Distance(original, noisy)}");
        Assert.True(PerceptualHash.Distance(original, other) > 16, $"other: {PerceptualHash.Distance(original, other)}");
        Assert.True(PerceptualHash.Distance(other, third) > 16, $"third: {PerceptualHash.Distance(other, third)}");
        Assert.Equal(0, PerceptualHash.Distance(original, original));
    }

    [Fact]
    public void A_stride_wider_than_the_picture_and_a_picture_smaller_than_the_grid_are_read()
    {
        var pixels = Scene(4, 100, 80);
        var padded = new byte[120 * 80];
        for (var y = 0; y < 80; y++)
        {
            pixels.AsSpan(y * 100, 100).CopyTo(padded.AsSpan(y * 120));
        }
        Assert.Equal(PerceptualHash.DHash(pixels, 100, 80), PerceptualHash.DHash(padded, 100, 80, stride: 120));
        _ = PerceptualHash.DHash(Scene(4, 3, 2), 3, 2); // fewer pixels than cells: no exception
        Assert.Throws<ArgumentException>(() => PerceptualHash.DHash(new byte[10], 10, 2));
    }

    [Fact]
    public void The_index_finds_the_same_hashes_as_comparing_every_pair()
    {
        var random = new Random(11);
        var hashes = new List<ulong>();
        for (var i = 0; i < 3000; i++)
        {
            // clusters around a few centers, some exact repeats
            var hash = i % 5 == 0 ? (ulong)random.NextInt64() : hashes.Count > 0 ? Flip(hashes[random.Next(hashes.Count)], random, random.Next(0, 10)) : (ulong)random.NextInt64();
            hashes.Add(hash);
        }
        var tree = new HashIndex(hashes);
        Assert.Equal(3000, tree.Count);
        foreach (var threshold in new[] { 0, 3, 4, 8, 12, 15 })
        {
            for (var q = 0; q < 200; q++)
            {
                var query = hashes[random.Next(hashes.Count)];
                var expected = Enumerable.Range(0, hashes.Count).Where(i => PerceptualHash.Distance(query, hashes[i]) <= threshold).ToList();
                var found = tree.Within(query, threshold);
                found.Sort();
                Assert.Equal(expected, found);
            }
        }
    }

    private static ulong Flip(ulong hash, Random random, int bits)
    {
        for (var i = 0; i < bits; i++)
        {
            hash ^= 1UL << random.Next(64);
        }
        return hash;
    }

    [Fact]
    public void Groups_follow_the_threshold_and_do_not_drift()
    {
        const ulong a = 0;
        var b = a ^ 0b111UL; // 3 bits from a
        var c = a ^ 0b1111_1111UL; // 8 bits from a, 5 from b
        var d = a ^ (0xFFFFUL << 20); // 16 bits from all
        var items = new[] { ("a", a), ("b", b), ("c", c), ("d", d) };

        var veryAlike = SimilarPictureFinder.Group(items, i => i.Item2, (int)PictureLikeness.VerySimilar);
        Assert.Equal([["a", "b"]], veryAlike.Select(g => g.Select(i => i.Item1).ToArray()));

        var alike = SimilarPictureFinder.Group(items, i => i.Item2, (int)PictureLikeness.Similar);
        Assert.Equal([["a", "b", "c"]], alike.Select(g => g.Select(i => i.Item1).ToArray()));

        // b leads: a and c are within 5 of it; at 4 only a joins b, c (8 from a) is not pulled in through b
        var drift = SimilarPictureFinder.Group(new[] { ("b", b), ("a", a), ("c", c) }, i => i.Item2, 4);
        Assert.Equal([["b", "a"]], drift.Select(g => g.Select(i => i.Item1).ToArray()));

        Assert.Empty(SimilarPictureFinder.Group(new[] { ("d", d) }, i => i.Item2, 12));
    }

    [Fact]
    public void Fifty_thousand_pictures_are_grouped_quickly()
    {
        var random = new Random(5);
        var hashes = new ulong[50_000];
        for (var i = 0; i < hashes.Length; i++)
        {
            hashes[i] = i % 10 == 9 ? Flip(hashes[i - 1], random, 3) : (ulong)random.NextInt64();
        }
        var watch = Stopwatch.StartNew();
        var groups = SimilarPictureFinder.Group(hashes, h => h, (int)PictureLikeness.Loosely);
        watch.Stop();
        Assert.True(groups.Count >= 5_000 * 0.95, $"{groups.Count} groups");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
    }

    [Fact]
    public async Task The_finder_reads_each_picture_once_and_the_cache_keeps_them_between_searches()
    {
        VfsEntry File(string name, long size) => new() { Name = name, Path = VfsPath.Local(Path.Combine(_dir.Root, name)), Size = size, LastWriteTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) };
        var big = File("big.jpg", 900);
        var small = File("small.jpg", 300);
        var edit = File("edit.jpg", 800);
        var other = File("other.jpg", 500);
        var text = File("notes.jpg", 10);
        var prints = new Dictionary<string, PictureFingerprint?>
        {
            ["big.jpg"] = new(0x0F0F_0000_0000_0000, 4000, 3000),
            ["small.jpg"] = new(0x0F0F_0000_0000_0001, 1000, 750),
            ["edit.jpg"] = new(0x0F0F_0000_0000_00FF, 4000, 3000), // 8 bits from big
            ["other.jpg"] = new(0xFFFF_FFFF_0000_0000, 4000, 3000),
            ["notes.jpg"] = null, // not a picture
        };
        var reads = 0;
        Task<PictureFingerprint?> Read(VfsEntry entry, CancellationToken _)
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(prints[entry.Name]);
        }

        var cachePath = Path.Combine(_dir.Root, "settings", PictureHashCache.FileName);
        var cache = PictureHashCache.Load(cachePath);
        var progress = 0;
        var groups = await SimilarPictureFinder.FindAsync([small, edit, other, text, big, big], Read, cache, (int)PictureLikeness.VerySimilar,
            CancellationToken.None, () => Interlocked.Increment(ref progress));
        var group = Assert.Single(groups);
        Assert.Equal(["big.jpg", "small.jpg"], group.Select(p => p.Entry.Name)); // the largest leads
        Assert.Equal(5, reads); // a file listed twice is read once
        Assert.Equal(5, progress);
        Assert.True(cache.Changed);
        cache.Save(cachePath);

        // a second search reads nothing; a changed file is read again
        var again = PictureHashCache.Load(cachePath);
        Assert.Equal(5, again.Count); // the unreadable one too: not tried again
        reads = 0;
        groups = await SimilarPictureFinder.FindAsync([small, edit, other, text, big], Read, again, (int)PictureLikeness.Similar, CancellationToken.None);
        Assert.Equal(0, reads);
        Assert.Equal(["big.jpg", "edit.jpg", "small.jpg"], Assert.Single(groups).Select(p => p.Entry.Name).Order());
        var changed = File("edit.jpg", 801);
        _ = await SimilarPictureFinder.FindAsync([changed], Read, again, 8, CancellationToken.None);
        Assert.Equal(1, reads);

        // the keep candidate: most pixels, then the largest file, then the oldest
        var keep = DuplicateSelection.AllBut([group.Select(p => p.Entry).ToList()], DuplicateKeep.BestPicture, pixels: e => prints[e.Name]!.Value.Pixels);
        Assert.Equal(["small.jpg"], keep.Select(e => e.Name));
    }

    [Fact]
    public void The_cache_drops_the_least_recently_used_beyond_its_limit_and_survives_a_damaged_file()
    {
        var path = Path.Combine(_dir.Root, PictureHashCache.FileName);
        var cache = new PictureHashCache { MaxEntries = 3 };
        var time = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++)
        {
            cache.Set("/p/" + i, i, time, new PictureFingerprint((ulong)i, 10, 10));
            if (i == 2)
            {
                Assert.NotNull(cache.Get("/p/0", 0, time)); // used again: kept
            }
        }
        cache.Save(path);
        var loaded = PictureHashCache.Load(path, maxEntries: 3);
        Assert.Equal(3, loaded.Count);
        Assert.NotNull(loaded.Get("/p/0", 0, time));
        Assert.NotNull(loaded.Get("/p/4", 4, time));
        Assert.Null(loaded.Get("/p/1", 1, time));
        Assert.Null(loaded.Get("/p/4", 4, time.AddSeconds(1))); // changed since

        System.IO.File.WriteAllBytes(path, [5, 1, 2, 3]);
        Assert.Equal(0, PictureHashCache.Load(path).Count);
    }
}
