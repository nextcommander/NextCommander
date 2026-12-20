using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Vfs;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The gallery (nc_Gallery, user's request, 20 December 2026): sorting photos with keys.</summary>
public sealed class GalleryTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public GalleryTests()
    {
        Picture(_fx.L("p1.png"), 40, 30, SKColors.Red);
        Picture(_fx.L("p2.png"), 30, 40, SKColors.Green);
        Picture(_fx.L("p3.png"), 50, 20, SKColors.Blue);
        Picture(_fx.L("p4.png"), 20, 20, SKColors.Yellow);
    }

    public void Dispose() => _fx.Dispose();

    /// <summary>A recycle bin in a folder of the test that tells where it put an item (as macOS' ~/.Trash does).</summary>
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

    private static void Picture(string path, int width, int height, SKColor color, bool jpegWithOrientation = false)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(jpegWithOrientation ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png, 90);
        var bytes = data.ToArray();
        if (jpegWithOrientation)
        {
            bytes = JpegMetadata.Insert(bytes, [ExifWithOrientation(1)]);
        }
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>An EXIF APP1 segment holding only the orientation (little endian TIFF, one IFD entry).</summary>
    private static byte[] ExifWithOrientation(ushort orientation) =>
    [
        0xFF, 0xE1, 0x00, 0x22, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0,
        (byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,
        0x01, 0x00,
        0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00,
        0x00, 0x00, 0x00, 0x00,
    ];

    private static int OrientationOf(string path) =>
        JpegMetadata.App1Segments(File.ReadAllBytes(path)).Select(JpegMetadata.OrientationOf).FirstOrDefault(o => o > 0);

    [AvaloniaFact]
    public async Task A_protected_pdf_asks_its_password_once_while_the_gallery_is_open()
    {
        // user's request, 20 December 2026: the gallery refused protected PDFs
        File.WriteAllBytes(_fx.L("p5.pdf"), NextCommander.Tests.Shared.TestDocuments.Pdf(2, password: "s3cret", text: i => $"S {i + 1}"));
        _fx.Dialogs.Passwords.Enqueue("wrong");
        _fx.Dialogs.Passwords.Enqueue("s3cret");
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == "p5.pdf");
        await vm.ExecuteAsync("nc_Gallery");
        await SettleAsync();
        var gallery = Assert.IsType<GalleryView>(w.Gallery?.View);
        await WaitUntilAsync(() => gallery.ShownImage is not null);
        Assert.NotNull(gallery.ShownImage);
        Assert.Empty(_fx.Dialogs.Passwords);

        // away and back: not asked again
        gallery.HandleKey(Key.Left, KeyModifiers.None);
        await gallery.Working;
        await WaitUntilAsync(() => gallery.Current?.Name == "p4.png" && gallery.ShownImage is not null);
        gallery.HandleKey(Key.Right, KeyModifiers.None);
        await WaitUntilAsync(() => gallery.Current?.Name == "p5.pdf" && gallery.ShownImage is not null && gallery.PlaceholderText is null);
        Assert.Equal("p5.pdf", gallery.Current?.Name);
        Assert.Null(gallery.PlaceholderText);
        w.Gallery?.Close();
    }

    [AvaloniaFact]
    public async Task A_protected_pdf_without_its_password_shows_a_lock()
    {
        File.WriteAllBytes(_fx.L("p5.pdf"), NextCommander.Tests.Shared.TestDocuments.Pdf(1, password: "s3cret"));
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == "p5.pdf");
        await vm.ExecuteAsync("nc_Gallery");
        await SettleAsync();
        var gallery = Assert.IsType<GalleryView>(w.Gallery?.View);
        await WaitUntilAsync(() => gallery.PlaceholderText?.Contains("password", StringComparison.Ordinal) == true);
        Assert.Contains("protected by a password", gallery.PlaceholderText, StringComparison.Ordinal);
        w.Gallery?.Close();
    }

    private async Task<(Views.MainWindow Window, ViewModels.MainWindowViewModel Vm, GalleryView Gallery)> OpenAtAsync(string name)
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == name);
        await vm.ExecuteAsync("nc_Gallery");
        await SettleAsync();
        var gallery = Assert.IsType<GalleryView>(w.Gallery?.View);
        await WaitUntilAsync(() => gallery.ShownImage is not null);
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

    [AvaloniaFact]
    public async Task Keys_move_through_the_pictures_and_esc_puts_the_cursor_on_the_last_one()
    {
        var (w, vm, gallery) = await OpenAtAsync("p2.png");
        Assert.Equal(["p1.png", "p2.png", "p3.png", "p4.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal(1, gallery.Index);
        var shown = Assert.IsAssignableFrom<Bitmap>(gallery.ShownImage);
        Assert.Equal(new Avalonia.PixelSize(30, 40), shown.PixelSize);

        Press(w.Gallery!, Key.Right); // through the window's keys
        Assert.Equal("p3.png", gallery.Current!.Name);
        gallery.HandleKey(Key.End, KeyModifiers.None);
        Assert.Equal(3, gallery.Index);
        gallery.HandleKey(Key.Right, KeyModifiers.None); // the last stays
        Assert.Equal(3, gallery.Index);
        gallery.HandleKey(Key.Home, KeyModifiers.None);
        Assert.Equal(0, gallery.Index);
        gallery.HandleKey(Key.Right, KeyModifiers.None);
        gallery.HandleKey(Key.Right, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.True(gallery.KeptPictures <= (2 * GalleryView.Preloaded) + 1);
        Assert.Equal(new Avalonia.PixelSize(50, 20), Assert.IsAssignableFrom<Bitmap>(gallery.ShownImage).PixelSize);

        gallery.HandleKey(Key.I, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.True(gallery.InfoShown);
        Assert.Contains("p3.png", gallery.InfoText, StringComparison.Ordinal);
        Assert.Contains("50 × 20", gallery.InfoText, StringComparison.Ordinal);
        gallery.HandleKey(Key.F, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.True(gallery.ActualSize);
        Assert.NotNull(gallery.ShownImage);

        w.Gallery!.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null); // closed: no release
        await SettleAsync();
        Assert.Null(w.Gallery);
        Assert.Equal("p3.png", vm.Left.CursorItem!.FullName);
    }

    [AvaloniaFact]
    public async Task Only_the_marked_items_are_shown_when_more_than_one_is_marked()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.RefreshAsync();
        foreach (var name in new[] { "p2.png", "p4.png", "a.txt" })
        {
            vm.Left.ToggleMark(vm.Left.Items.Single(i => i.FullName == name));
        }
        string[]? shown = null;
        vm.GalleryRequested += (_, request) => shown = [.. request.Items.Select(e => e.Name)];
        await vm.ExecuteAsync("nc_Gallery");
        Assert.Equal(["p2.png", "p4.png"], Assert.IsType<string[]>(shown));
    }

    [AvaloniaFact]
    public async Task Delete_moves_to_the_trash_and_ctrl_z_brings_it_back()
    {
        var (w, vm) = await _fx.OpenAsync();
        var trash = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        vm.TrashOverride = trash;
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == "p2.png");
        await vm.ExecuteAsync("nc_Gallery");
        await SettleAsync();
        var gallery = w.Gallery!.View;

        gallery.HandleKey(Key.Delete, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.False(File.Exists(_fx.L("p2.png")));
        Assert.Equal(["p1.png", "p3.png", "p4.png"], gallery.Items.Select(e => e.Name));
        Assert.Equal("p3.png", gallery.Current!.Name);
        Assert.Equal(1, vm.Undo.Count); // Ctrl+Z of the main window could undo it too

        gallery.HandleKey(Key.Z, KeyModifiers.Control);
        await DoneAsync(gallery);
        Assert.True(File.Exists(_fx.L("p2.png")));
        Assert.Equal("p2.png", gallery.Current!.Name);
        Assert.Equal(4, gallery.Items.Count);
        Assert.Equal(0, vm.Undo.Count);

        gallery.HandleKey(Key.Delete, KeyModifiers.None);
        await DoneAsync(gallery);
        gallery.HandleKey(Key.Escape, KeyModifiers.None);
        await WaitUntilAsync(() => vm.Left.CursorItem?.FullName == "p3.png");
        Assert.DoesNotContain(vm.Left.Items, i => i.FullName == "p2.png"); // the panel read again
        Assert.Equal("p3.png", vm.Left.CursorItem!.FullName);
    }

    [AvaloniaFact]
    public async Task Number_keys_toggle_tags_and_m_marks_the_item_in_the_panel()
    {
        var (_, vm, gallery) = await OpenAtAsync("p1.png");
        var path = VfsPath.Local(_fx.L("p1.png"));
        var first = vm.Settings.Tags[0].Name;
        var second = vm.Settings.Tags[1].Name;

        gallery.HandleKey(Key.D1, KeyModifiers.None);
        Assert.Equal([first], vm.Tags.TagsOf(path));
        Assert.Equal([first], gallery.ShownTags);
        gallery.HandleKey(Key.D2, KeyModifiers.None);
        Assert.Equal([first, second], vm.Tags.TagsOf(path).OrderBy(t => vm.Settings.Tags.FindIndex(d => d.Name == t)));
        gallery.HandleKey(Key.D1, KeyModifiers.None); // again: off
        Assert.Equal([second], vm.Tags.TagsOf(path));
        gallery.HandleKey(Key.D0, KeyModifiers.None);
        Assert.Empty(vm.Tags.TagsOf(path));
        Assert.Empty(gallery.ShownTags);

        gallery.HandleKey(Key.M, KeyModifiers.None);
        Assert.True(vm.Left.Items.Single(i => i.FullName == "p1.png").IsMarked);
        gallery.HandleKey(Key.Right, KeyModifiers.None);
        gallery.HandleKey(Key.M, KeyModifiers.None);
        Assert.True(vm.Left.Items.Single(i => i.FullName == "p2.png").IsMarked);
        gallery.HandleKey(Key.M, KeyModifiers.None);
        Assert.False(vm.Left.Items.Single(i => i.FullName == "p2.png").IsMarked);
        await DoneAsync(gallery);
    }

    [AvaloniaFact]
    public async Task R_turns_a_jpeg_without_loss_through_its_orientation()
    {
        Picture(_fx.L("photo.jpg"), 40, 20, SKColors.Purple, jpegWithOrientation: true);
        var before = File.ReadAllBytes(_fx.L("photo.jpg"));
        var (_, _, gallery) = await OpenAtAsync("photo.jpg");
        Assert.Equal(new Avalonia.PixelSize(40, 20), Assert.IsAssignableFrom<Bitmap>(gallery.ShownImage).PixelSize);

        gallery.HandleKey(Key.R, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.Equal(6, OrientationOf(_fx.L("photo.jpg")));
        Assert.Equal(before.Length, new FileInfo(_fx.L("photo.jpg")).Length); // only the value changed
        await WaitUntilAsync(() => gallery.ShownImage is Bitmap { PixelSize.Width: 20 });
        Assert.Equal(new Avalonia.PixelSize(20, 40), Assert.IsAssignableFrom<Bitmap>(gallery.ShownImage).PixelSize);
        await gallery.MeasuredAgain; // the turned picture measured again (its hash and sharpness follow the turn)
        Assert.NotNull(gallery.SharpnessOf(gallery.Current!));

        gallery.HandleKey(Key.R, KeyModifiers.Shift);
        await DoneAsync(gallery);
        Assert.Equal(1, OrientationOf(_fx.L("photo.jpg")));
        Assert.Equal(before, File.ReadAllBytes(_fx.L("photo.jpg")));

        gallery.HandleKey(Key.Home, KeyModifiers.None); // a PNG: not turned
        var png = File.ReadAllBytes(_fx.L("p1.png"));
        gallery.HandleKey(Key.R, KeyModifiers.None);
        await DoneAsync(gallery);
        Assert.Equal(png, File.ReadAllBytes(_fx.L("p1.png")));
        Assert.Contains("JPEG", gallery.LastNote, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_jpeg_without_exif_gets_an_orientation_value()
    {
        Picture(_fx.L("plain.jpg"), 40, 20, SKColors.Teal);
        using (var bitmap = SKBitmap.Decode(_fx.L("plain.jpg")))
        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(SKEncodedImageFormat.Jpeg, 90))
        {
            File.WriteAllBytes(_fx.L("plain.jpg"), data.ToArray());
        }
        var before = File.ReadAllBytes(_fx.L("plain.jpg"));

        JpegOrientation.Turn(_fx.L("plain.jpg"), clockwise: true);
        Assert.Equal(6, OrientationOf(_fx.L("plain.jpg")));
        Assert.Equal(before.Length + 36, new FileInfo(_fx.L("plain.jpg")).Length); // one small APP1 segment added
        Assert.False(File.Exists(_fx.L("plain.jpg") + ".nc-turn"));
        using (var codec = SKCodec.Create(_fx.L("plain.jpg")))
        {
            Assert.Equal(SKEncodedOrigin.RightTop, codec.EncodedOrigin);
        }

        JpegOrientation.Turn(_fx.L("plain.jpg"), clockwise: false); // now changed in place
        Assert.Equal(1, OrientationOf(_fx.L("plain.jpg")));
        Assert.Equal(before.Length + 36, new FileInfo(_fx.L("plain.jpg")).Length);

        Picture(_fx.L("not.jpg"), 4, 4, SKColors.Red); // a PNG under a .jpg name
        Assert.Throws<IOException>(() => JpegOrientation.Turn(_fx.L("not.jpg"), clockwise: true));
    }

    [AvaloniaFact]
    public void Orientations_turn_round_in_both_directions()
    {
        for (var orientation = 1; orientation <= 8; orientation++)
        {
            var turned = orientation;
            for (var i = 0; i < 4; i++)
            {
                turned = JpegOrientation.Turned(turned, clockwise: true);
            }
            Assert.Equal(orientation, turned);
            Assert.Equal(orientation, JpegOrientation.Turned(JpegOrientation.Turned(orientation, clockwise: true), clockwise: false));
        }
        Assert.Equal(6, JpegOrientation.Turned(1, clockwise: true));
        Assert.Equal(8, JpegOrientation.Turned(1, clockwise: false));
    }
}
