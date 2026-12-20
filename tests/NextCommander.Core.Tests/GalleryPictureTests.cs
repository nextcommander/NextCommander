using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The gallery's blur detection and bursts (user's request, 20 December 2026).</summary>
public sealed class GalleryPictureTests
{
    /// <summary>A gray "photo" with detail: a gradient, random blocks of 2-12 pixels and thin lines.</summary>
    private static byte[] Detailed(int seed, int width, int height)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                pixels[(y * width) + x] = (byte)(60 + (120 * x / width));
            }
        }
        for (var i = 0; i < 400; i++)
        {
            var size = random.Next(2, 12);
            var (bx, by) = (random.Next(width - size), random.Next(height - size));
            var value = (byte)random.Next(256);
            for (var y = by; y < by + size; y++)
            {
                for (var x = bx; x < bx + size; x++)
                {
                    pixels[(y * width) + x] = value;
                }
            }
        }
        return pixels;
    }

    /// <summary>A box blur of the radius, run three times (close to a gaussian).</summary>
    private static byte[] Blurred(byte[] pixels, int width, int height, int radius)
    {
        var current = pixels;
        for (var pass = 0; pass < 3; pass++)
        {
            var horizontal = new byte[current.Length];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    int sum = 0, count = 0;
                    for (var dx = -radius; dx <= radius; dx++)
                    {
                        var xx = Math.Clamp(x + dx, 0, width - 1);
                        sum += current[(y * width) + xx];
                        count++;
                    }
                    horizontal[(y * width) + x] = (byte)(sum / count);
                }
            }
            var vertical = new byte[current.Length];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    int sum = 0, count = 0;
                    for (var dy = -radius; dy <= radius; dy++)
                    {
                        var yy = Math.Clamp(y + dy, 0, height - 1);
                        sum += horizontal[(yy * width) + x];
                        count++;
                    }
                    vertical[(y * width) + x] = (byte)(sum / count);
                }
            }
            current = vertical;
        }
        return current;
    }

    [Fact]
    public void A_sharp_picture_scores_high_and_its_blurred_copy_low()
    {
        const int width = 320, height = 240;
        var sharp = Detailed(1, width, height);
        var score = Sharpness.Measure(sharp, width, height);
        Assert.True(score.IsJudged);
        Assert.False(score.IsBlurry, $"sharp: {score.Laplacian}");
        Assert.True(score.Laplacian > Sharpness.BlurThreshold * 5, $"sharp: {score.Laplacian}");

        foreach (var radius in new[] { 2, 4 })
        {
            var blurred = Sharpness.Measure(Blurred(sharp, width, height, radius), width, height);
            Assert.True(blurred.IsJudged);
            Assert.True(blurred.IsBlurry, $"radius {radius}: {blurred.Laplacian}");
            Assert.True(blurred.Laplacian < score.Laplacian);
        }
        var slightly = Sharpness.Measure(Blurred(sharp, width, height, 1), width, height);
        var more = Sharpness.Measure(Blurred(sharp, width, height, 3), width, height);
        Assert.True(slightly.Laplacian > more.Laplacian); // the more blur, the lower
    }

    [Fact]
    public void A_flat_picture_is_not_judged()
    {
        var flat = Enumerable.Repeat((byte)128, 100 * 80).ToArray();
        var score = Sharpness.Measure(flat, 100, 80);
        Assert.Equal(0, score.Laplacian);
        Assert.False(score.IsJudged);
        Assert.False(score.IsBlurry);
        Assert.Equal(new SharpnessScore(0, 0), Sharpness.Measure([], 0, 0));
        Assert.Throws<ArgumentException>(() => Sharpness.Measure(new byte[10], 10, 5));
    }

    [Fact]
    public void A_stride_wider_than_the_picture_is_skipped()
    {
        const int width = 60, height = 40, stride = 64;
        var pixels = Detailed(3, width, height);
        var padded = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            pixels.AsSpan(y * width, width).CopyTo(padded.AsSpan(y * stride));
            padded.AsSpan((y * stride) + width, stride - width).Fill(255);
        }
        Assert.Equal(Sharpness.Measure(pixels, width, height), Sharpness.Measure(padded, width, height, stride));
    }

    [Fact]
    public void Runs_are_neighbors_near_the_first_one()
    {
        const ulong a = 0;
        const ulong near = 0b111; // 3 bits from a
        const ulong further = 0b111_1111_1111; // 11 bits from a, 8 from near
        const ulong far = ulong.MaxValue;
        Assert.Equal([new PictureRun(0, 3)], PictureBursts.Find([a, near, a, far]));
        Assert.Equal([new PictureRun(0, 2), new PictureRun(3, 2)], PictureBursts.Find([a, near, null, far, far]));
        Assert.Equal([new PictureRun(0, 2)], PictureBursts.Find([a, near, further])); // no drift: further is 11 bits from a
        Assert.Equal([new PictureRun(1, 2)], PictureBursts.Find([far, near, further])); // starting at near, it is close
        Assert.Empty(PictureBursts.Find([a, far, a]));
        Assert.Empty(PictureBursts.Find([]));
        Assert.True(new PictureRun(2, 3).Contains(4));
        Assert.False(new PictureRun(2, 3).Contains(5));
        Assert.Equal(4, new PictureRun(2, 3).End);
    }

    private static VfsEntry Entry(string name, long size, int day) => new()
    {
        Name = name,
        Path = VfsPath.Local(Path.Combine(Path.GetTempPath(), name)),
        Size = size,
        LastWriteTime = new DateTime(2026, 12, day),
    };

    [Fact]
    public void The_sharpest_full_size_picture_is_kept()
    {
        var small = Entry("small.jpg", 100, 1);
        var soft = Entry("soft.jpg", 900, 2);
        var crisp = Entry("crisp.jpg", 800, 3);
        long Pixels(VfsEntry e) => e == small ? 1000 : 4000;
        var sharp = new Dictionary<VfsEntry, double> { [small] = 900, [soft] = 50, [crisp] = 400 };
        Assert.Same(crisp, PictureBursts.Keep([small, soft, crisp], Pixels, e => sharp[e])); // small is sharper but smaller

        // a full-size picture not measured: the largest one, then the larger file
        Assert.Same(soft, PictureBursts.Keep([small, soft, crisp], Pixels, e => e == crisp ? null : sharp[e]));
        Assert.Same(small, PictureBursts.Keep([small], Pixels, _ => null));
    }

    [Fact]
    public void The_cache_keeps_by_size_and_time_and_drops_the_least_used()
    {
        var cache = new PictureQualityCache { MaxEntries = 10 };
        var time = new DateTime(2026, 12, 20);
        var quality = new PictureQuality(new PictureFingerprint(7, 10, 20), new SharpnessScore(150, 40));
        cache.Set("a", 5, time, quality);
        Assert.Equal(quality, cache.Get("a", 5, time));
        Assert.Null(cache.Get("a", 6, time));
        Assert.Null(cache.Get("a", 5, time.AddSeconds(1)));
        for (var i = 0; i < 10; i++)
        {
            cache.Get("a", 5, time); // used: stays
            cache.Set("n" + i, 1, time, PictureQuality.Unreadable);
        }
        Assert.True(cache.Count <= 10);
        Assert.Equal(quality, cache.Get("a", 5, time));
        Assert.Null(cache.Get("n0", 1, time));
    }

    [Fact]
    public void Similar_pictures_are_gathered_wherever_they_are()
    {
        // a, x, b (like a), y (like x), - (not a picture), c (like a)
        ulong a = 0b1111_0000, x = ulong.MaxValue, b = a | 1, y = x ^ 2, c = a | 4;
        Assert.Equal([0, 2, 5, 1, 3, 4], PictureBursts.GatherAlike([a, x, b, y, null, c]));
        Assert.Equal([0, 1, 2], PictureBursts.GatherAlike([a, null, x])); // nothing alike: the order stays
        Assert.Empty(PictureBursts.GatherAlike([]));
        // anchored on the first: a chain a ~ m ~ z does not pull z to a when it is far from it
        ulong m = a ^ 0b1111_1111_0000_0000, z = m ^ 0b1111_1111_0000_0000_0000_0000;
        var threshold = PerceptualHash.Distance(a, m);
        Assert.Equal([0, 1, 2], PictureBursts.GatherAlike([a, m, z], threshold));
        Assert.True(PerceptualHash.Distance(a, z) > threshold);
    }

    [Fact]
    public void The_cache_is_kept_in_a_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "nc-quality-" + Guid.NewGuid().ToString("N"));
        try
        {
            var file = Path.Combine(folder, PictureQualityCache.FileName);
            var time = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Local);
            var quality = new PictureQuality(new PictureFingerprint(0xABCDEF, 4000, 3000), new SharpnessScore(321.5, 48.25));
            var cache = new PictureQualityCache();
            Assert.False(cache.Changed);
            cache.Set("/photos/a.jpg", 1234, time, quality);
            cache.Set("/photos/broken.jpg", 9, time, PictureQuality.Unreadable);
            Assert.True(cache.Changed);
            cache.Save(file);
            Assert.False(cache.Changed);

            var read = PictureQualityCache.Load(file);
            Assert.Equal(2, read.Count);
            Assert.Equal(quality, read.Get("/photos/a.jpg", 1234, time));
            Assert.Equal(quality, read.Get("/photos/a.jpg", 1234, time.ToUniversalTime())); // the same moment in UTC
            Assert.Equal(PictureQuality.Unreadable, read.Get("/photos/broken.jpg", 9, time));
            Assert.Null(read.Get("/photos/a.jpg", 1235, time)); // changed since

            File.WriteAllText(file, "damaged");
            Assert.Equal(0, PictureQualityCache.Load(file).Count);
            Assert.Equal(0, PictureQualityCache.Load(Path.Combine(folder, "missing.bin")).Count);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
