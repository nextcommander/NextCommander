using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Imaging;
using NextCommander.Core.Search;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Duplicate files' "Similar pictures": one photo at two sizes and two JPEG qualities is one group, another photo is not.</summary>
public sealed class SimilarPicturesUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A "photo" drawn by <paramref name="seed"/>: a gradient sky, colored circles and a band.</summary>
    private static SKBitmap Scene(int seed, int width, int height)
    {
        var random = new Random(seed);
        var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(width / 1200f, height / 900f);
        using (var sky = new SKPaint())
        {
            sky.Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(random.Next(0, 1200), 900),
                [new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256)), new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256))],
                SKShaderTileMode.Clamp);
            canvas.DrawRect(0, 0, 1200, 900, sky);
        }
        using var paint = new SKPaint { IsAntialias = true };
        for (var i = 0; i < 7; i++)
        {
            paint.Color = new SKColor((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            canvas.DrawCircle(random.Next(0, 1200), random.Next(0, 900), random.Next(60, 260), paint);
        }
        paint.Color = new SKColor(20, 20, 20, 160);
        canvas.DrawRect(0, random.Next(300, 700), 1200, 80, paint);
        return bitmap;
    }

    private static void Save(SKBitmap source, int width, int height, SKEncodedImageFormat format, int quality, string path)
    {
        using var resized = source.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var data = resized.Encode(format, quality);
        File.WriteAllBytes(path, data.ToArray());
    }

    [AvaloniaFact]
    public async Task One_photo_saved_four_ways_is_one_group_and_the_largest_is_kept()
    {
        var (_, vm) = await _fx.OpenAsync();
        using (var photo = Scene(1, 1200, 900))
        {
            Save(photo, 1200, 900, SKEncodedImageFormat.Png, 100, _fx.L("photo.png"));
            Save(photo, 400, 300, SKEncodedImageFormat.Png, 100, _fx.L("sub", "photo small.png"));
            Save(photo, 1000, 750, SKEncodedImageFormat.Jpeg, 92, _fx.R("photo.jpg"));
            Save(photo, 1000, 750, SKEncodedImageFormat.Jpeg, 35, _fx.R("photo low.jpg"));
        }
        using (var other = Scene(2, 1200, 900))
        {
            Save(other, 1200, 900, SKEncodedImageFormat.Jpeg, 85, _fx.R("other.jpg"));
        }
        File.WriteAllText(_fx.R("notes.txt"), "not a picture");
        File.WriteAllText(_fx.R("broken.jpg"), "not a picture either");

        var hashes = new[] { _fx.L("photo.png"), _fx.L("sub", "photo small.png"), _fx.R("photo.jpg"), _fx.R("photo low.jpg"), _fx.R("other.jpg") }
            .Select(p => PictureFingerprints.FromBytes(File.ReadAllBytes(p))!.Value.Hash).ToList();
        Assert.All(hashes.Take(4), h => Assert.True(PerceptualHash.Distance(hashes[0], h) <= (int)PictureLikeness.VerySimilar, $"{PerceptualHash.Distance(hashes[0], h)}"));
        Assert.True(PerceptualHash.Distance(hashes[0], hashes[4]) > (int)PictureLikeness.Loosely, $"{PerceptualHash.Distance(hashes[0], hashes[4])}");

        var settings = Path.Combine(_fx.Root, "settings");
        var request = new DuplicatesRequest(vm.Tools, [_fx.L(), _fx.R()], (_, _) => Task.CompletedTask, _ => Task.CompletedTask) { CacheFolder = settings };
        var view = new DuplicatesView(request) { Confirm = false, Mode = 3, Likeness = PictureLikeness.VerySimilar };
        var host = _fx.Track(new Avalonia.Controls.Window { Content = view, Width = 1060, Height = 820 });
        host.Show();
        await view.StartAsync();

        var group = Assert.Single(view.Groups);
        Assert.Equal(["photo low.jpg", "photo small.png", "photo.jpg", "photo.png"], group.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal("photo.png", group[0].Name); // the largest leads
        Assert.Equal((1200, 900), (view.Pictures[group[0].Path].Width, view.Pictures[group[0].Path].Height));
        Assert.Contains("1 groups of similar pictures, 4 pictures", view.StatusText, StringComparison.Ordinal);
        Assert.Contains("6 pictures compared", view.StatusText, StringComparison.Ordinal); // broken.jpg too (unreadable); notes.txt is not a picture
        Assert.True(File.Exists(Path.Combine(settings, PictureHashCache.FileName)));
        Assert.Contains(view.Rows, r => r.IsFile && r.Detail.StartsWith("1200 × 900", StringComparison.Ordinal));

        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            view.MarkAllBut(DuplicateKeep.BestPicture);
            await SettleAsync();
            Directory.CreateDirectory(dir);
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "similar-pictures.png"));
        }

        // Smart mark: the largest picture stays
        view.MarkAllBut(DuplicateKeep.BestPicture);
        Assert.Equal(3, view.Marked.Count);
        Assert.DoesNotContain(view.Marked, e => e.Name == "photo.png");

        // a second search reads the hashes from the cache, and finds the same
        await view.StartAsync();
        Assert.Equal(4, Assert.Single(view.Groups).Count);

        // the marked copies go like duplicates
        view.MarkAllBut(DuplicateKeep.BestPicture);
        await view.DeleteMarkedAsync(useTrash: false);
        Assert.True(File.Exists(_fx.L("photo.png")));
        Assert.False(File.Exists(_fx.R("photo low.jpg")));
        Assert.False(File.Exists(_fx.L("sub", "photo small.png")));
        Assert.True(File.Exists(_fx.R("other.jpg")));
        Assert.Empty(view.Groups);
    }

    [AvaloniaFact]
    public async Task Identical_pictures_are_similar_and_another_picture_is_not()
    {
        var (_, vm) = await _fx.OpenAsync();
        using var photo = Scene(3, 1200, 900);
        Save(photo, 800, 600, SKEncodedImageFormat.Png, 100, _fx.L("a.png"));
        Save(photo, 800, 600, SKEncodedImageFormat.Png, 100, _fx.L("b.png"));
        using var other = Scene(4, 1200, 900);
        Save(other, 800, 600, SKEncodedImageFormat.Png, 100, _fx.L("c.png"));
        var view = new DuplicatesView(new DuplicatesRequest(vm.Tools, [_fx.L()], (_, _) => Task.CompletedTask, _ => Task.CompletedTask)) { Confirm = false, Mode = 3 };
        Assert.Equal(PictureLikeness.Similar, view.Likeness); // the default
        _fx.Track(new Avalonia.Controls.Window { Content = view, Width = 1060, Height = 820 }).Show();
        await view.StartAsync();
        Assert.Equal(["a.png", "b.png"], Assert.Single(view.Groups).Select(e => e.Name).Order(StringComparer.Ordinal));

        // the content mode still finds only identical files
        view.Mode = 0;
        await view.StartAsync();
        Assert.Equal(2, Assert.Single(view.Groups).Count);
    }
}
