using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The gallery's compare, bursts and blur (user's request, 20 December 2026), with generated pictures.</summary>
public sealed class GalleryBurstsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public GalleryBurstsTests()
    {
        Scene(_fx.L("b1.png"), 1, 400, 300, blur: 0);
        Scene(_fx.L("b2.png"), 1, 400, 300, blur: 5); // the same shot out of focus
        Scene(_fx.L("b3.png"), 1, 300, 225, blur: 0); // the same shot smaller
        Scene(_fx.L("b4.png"), 2, 400, 300, blur: 0); // another scene
        Flat(_fx.L("c.png"));
    }

    public void Dispose() => _fx.Dispose();

    /// <summary>A recycle bin in a folder of the test that tells where it put an item.</summary>
    private sealed class FolderTrash(string folder) : ITrashService, ITrashPlacement
    {
        public bool IsAvailable => true;

        public async Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken) =>
            await MoveToTrashReturningPathAsync(nativePath, cancellationToken);

        public Task<string?> MoveToTrashReturningPathAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(nativePath));
            File.Move(nativePath, target);
            return Task.FromResult<string?>(target);
        }
    }

    /// <summary>
    /// A "photo": a horizontal gradient (left to right for odd seeds, the other way for even ones) with small blocks of
    /// random grays, drawn at any size, blurred by <paramref name="blur"/> (sigma; 0: sharp).
    /// </summary>
    private static void Scene(string path, int seed, int width, int height, float blur)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;
        canvas.Scale(width / 400f, height / 300f);
        var (from, to) = seed % 2 == 1 ? (new SKColor(40, 40, 40), new SKColor(220, 220, 220)) : (new SKColor(220, 220, 220), new SKColor(40, 40, 40));
        using (var gradient = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(400, 0), [from, to], SKShaderTileMode.Clamp) })
        {
            canvas.DrawRect(0, 0, 400, 300, gradient);
        }
        var random = new Random(seed);
        using var block = new SKPaint { IsAntialias = false };
        for (var i = 0; i < 150; i++)
        {
            var gray = (byte)random.Next(256);
            block.Color = new SKColor(gray, gray, gray);
            var size = random.Next(3, 12);
            canvas.DrawRect(random.Next(400 - size), random.Next(300 - size), size, size, block);
        }
        using var drawn = surface.Snapshot();
        using var final = SKSurface.Create(new SKImageInfo(width, height));
        using (var paint = new SKPaint())
        {
            if (blur > 0)
            {
                paint.ImageFilter = SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Clamp);
            }
            final.Canvas.DrawImage(drawn, 0, 0, paint);
        }
        using var image = final.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static void Flat(string path)
    {
        using var bitmap = new SKBitmap(200, 150);
        bitmap.Erase(SKColors.SkyBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private async Task<(Views.MainWindow Window, ViewModels.MainWindowViewModel Vm, GalleryView Gallery)> OpenAtAsync(string name, bool trash = false)
    {
        var (w, vm) = await _fx.OpenAsync();
        if (trash)
        {
            vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        }
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == name);
        await vm.ExecuteAsync("nc_Gallery");
        await SettleAsync();
        var gallery = Assert.IsType<GalleryView>(w.Gallery?.View);
        await WaitUntilAsync(() => gallery.ShownImage is not null);
        await WaitUntilAsync(() => gallery.Analysis.IsCompleted);
        await SettleAsync(4);
        return (w, vm, gallery);
    }

    private static async Task DoneAsync(GalleryView gallery)
    {
        for (var i = 0; i < 5; i++)
        {
            await gallery.Working;
            await SettleAsync(4);
        }
    }

    private static VfsEntry Item(GalleryView gallery, string name) => gallery.Items.Single(e => e.Name == name);

    [AvaloniaFact]
    public async Task Similar_neighbors_are_a_group_and_the_blurry_one_is_found()
    {
        var (_, vm, gallery) = await OpenAtAsync("b1.png");
        Assert.Equal(["b1.png", "b2.png", "b3.png", "b4.png", "c.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal([new PictureRun(0, 3)], gallery.Bursts);

        Assert.True(gallery.IsBlurry(Item(gallery, "b2.png")), $"b2: {gallery.SharpnessOf(Item(gallery, "b2.png"))}");
        foreach (var sharp in new[] { "b1.png", "b3.png", "b4.png" })
        {
            Assert.False(gallery.IsBlurry(Item(gallery, sharp)), $"{sharp}: {gallery.SharpnessOf(Item(gallery, sharp))}");
        }
        Assert.False(gallery.SharpnessOf(Item(gallery, "c.png"))!.Value.IsJudged); // flat: not judged
        Assert.False(gallery.IsBlurry(Item(gallery, "c.png")));

        gallery.HandleKey(Key.B, KeyModifiers.None);
        Assert.Equal("b2.png", gallery.Current!.Name);
        gallery.HandleKey(Key.B, KeyModifiers.None); // the only one
        Assert.Equal("b2.png", gallery.Current!.Name);
        Assert.Equal("There is no other blurry picture here.", gallery.LastNote);

        gallery.HandleKey(Key.I, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.Contains("Sharpness", gallery.InfoText, StringComparison.Ordinal);
        Assert.Contains("(blurry)", gallery.InfoText, StringComparison.Ordinal);
        Assert.Contains("3 similar pictures in a row", gallery.InfoText, StringComparison.Ordinal);

        gallery.HandleKey(Key.B, KeyModifiers.Shift);
        await DoneAsync(gallery);
        Assert.Equal(["b2.png"], vm.Left.Items.Where(i => i.IsMarked).Select(i => i.FullName));
        Assert.Equal("1 blurry pictures are marked in the panel.", gallery.LastNote);

        gallery.HandleKey(Key.End, KeyModifiers.None);
        gallery.HandleKey(Key.G, KeyModifiers.None); // c.png: no group
        Assert.Null(gallery.KeepChoice);
        Assert.Equal("This picture is not in a group of similar pictures.", gallery.LastNote);
        await DoneAsync(gallery);
    }

    [AvaloniaFact]
    public async Task G_keeps_the_sharpest_of_the_group_and_ctrl_z_brings_the_others_back_at_once()
    {
        var (_, vm, gallery) = await OpenAtAsync("b2.png", trash: true);

        gallery.HandleKey(Key.G, KeyModifiers.None);
        Assert.Equal("b1.png", gallery.KeepChoice?.Name); // b3 is as sharp but smaller, b2 blurred
        Assert.Equal("b1.png", gallery.Current!.Name);
        Assert.True(File.Exists(_fx.L("b2.png"))); // only asked

        gallery.HandleKey(Key.Escape, KeyModifiers.None); // no: the gallery stays open
        Assert.Null(gallery.KeepChoice);
        Assert.Equal(5, gallery.Items.Count);

        gallery.HandleKey(Key.G, KeyModifiers.None);
        gallery.HandleKey(Key.Enter, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.False(File.Exists(_fx.L("b2.png")));
        Assert.False(File.Exists(_fx.L("b3.png")));
        Assert.True(File.Exists(_fx.L("b1.png")));
        Assert.Equal(["b1.png", "b4.png", "c.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal("b1.png", gallery.Current!.Name);
        Assert.Equal(1, vm.Undo.Count); // one step in the main window too
        Assert.Empty(gallery.Bursts);

        gallery.HandleKey(Key.Z, KeyModifiers.Control);
        await DoneAsync(gallery);
        Assert.True(File.Exists(_fx.L("b2.png")));
        Assert.True(File.Exists(_fx.L("b3.png")));
        Assert.Equal(["b1.png", "b2.png", "b3.png", "b4.png", "c.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal(0, vm.Undo.Count);
        Assert.Equal([new PictureRun(0, 3)], gallery.Bursts);
    }

    [AvaloniaFact]
    public async Task C_compares_two_pictures_side_by_side()
    {
        var (w, _, gallery) = await OpenAtAsync("b1.png");

        gallery.HandleKey(Key.C, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.True(gallery.Comparing);
        Assert.Equal(("b1.png", "b2.png"), (gallery.CompareItems!.Value.Left.Name, gallery.CompareItems!.Value.Right.Name));
        Assert.All(gallery.CompareImages, Assert.NotNull);
        Assert.Contains("b1.png", gallery.CompareCaptions[0], StringComparison.Ordinal);
        Assert.Contains("400 × 300", gallery.CompareCaptions[0], StringComparison.Ordinal);

        gallery.HandleKey(Key.Right, KeyModifiers.None); // the right side moves
        await DoneAsync(gallery);
        Assert.Equal(("b1.png", "b3.png"), (gallery.CompareItems!.Value.Left.Name, gallery.CompareItems!.Value.Right.Name));
        Assert.Contains("300 × 225", gallery.CompareCaptions[1], StringComparison.Ordinal);

        gallery.HandleKey(Key.F, KeyModifiers.None); // both at their own pixels
        await DoneAsync(gallery);
        Assert.Equal(1, gallery.CompareZoom);
        gallery.ZoomCompare(2);
        Assert.Equal(2, gallery.CompareZoom);
        gallery.HandleKey(Key.F, KeyModifiers.None);
        Assert.Null(gallery.CompareZoom);

        gallery.HandleKey(Key.Delete, KeyModifiers.None); // not while comparing
        Assert.True(File.Exists(_fx.L("b1.png")));

        gallery.HandleKey(Key.Escape, KeyModifiers.None); // back to one picture, the gallery open
        await DoneAsync(gallery);
        Assert.False(gallery.Comparing);
        Assert.NotNull(w.Gallery);
        Assert.Equal("b1.png", gallery.Current!.Name);
        Assert.NotNull(gallery.ShownImage);

        // two marked: those two
        gallery.HandleKey(Key.M, KeyModifiers.None);
        gallery.HandleKey(Key.End, KeyModifiers.None);
        gallery.HandleKey(Key.Left, KeyModifiers.None);
        gallery.HandleKey(Key.M, KeyModifiers.None); // b4
        gallery.HandleKey(Key.Home, KeyModifiers.None);
        gallery.HandleKey(Key.C, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.Equal(("b1.png", "b4.png"), (gallery.CompareItems!.Value.Left.Name, gallery.CompareItems!.Value.Right.Name));
        gallery.HandleKey(Key.C, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.False(gallery.Comparing);
    }

    [AvaloniaFact]
    public async Task S_puts_similar_pictures_together_and_back_and_the_measurements_are_kept_on_the_disk()
    {
        Scene(_fx.L("b5.png"), 1, 400, 300, blur: 0); // the first scene again, after another one
        var (_, _, gallery) = await OpenAtAsync("b1.png");
        Assert.Equal(["b1.png", "b2.png", "b3.png", "b4.png", "b5.png", "c.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal([new PictureRun(0, 3)], gallery.Bursts);

        gallery.HandleKey(Key.S, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.True(gallery.GroupsAlike);
        Assert.Equal(["b1.png", "b2.png", "b3.png", "b5.png", "b4.png", "c.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal([new PictureRun(0, 4)], gallery.Bursts);
        Assert.Equal("b1.png", gallery.Current?.Name); // the shown picture stays

        gallery.HandleKey(Key.S, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.False(gallery.GroupsAlike);
        Assert.Equal(["b1.png", "b2.png", "b3.png", "b4.png", "b5.png", "c.png"], gallery.Items.Select(e => e.Name));

        // closing the gallery writes what was measured into the settings folder; the next run reads it
        gallery.HandleKey(Key.Escape, KeyModifiers.None);
        var file = Path.Combine(_fx.Root, "settings", PictureQualityCache.FileName);
        await WaitUntilAsync(() => File.Exists(file));
        var kept = PictureQualityCache.Load(file);
        var b1 = new FileInfo(_fx.L("b1.png"));
        Assert.NotNull(kept.Get(VfsPath.Local(b1.FullName).ToString(), b1.Length, b1.LastWriteTime));
    }
}
