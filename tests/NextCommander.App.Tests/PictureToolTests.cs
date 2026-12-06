using System.Buffers.Binary;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views.Dialogs;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Imaging;
using NextCommander.Core.Operations;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The picture tool and renaming by the date taken (user's request, 6 December 2026).</summary>
public sealed class PictureToolTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A JPEG of <paramref name="width"/> × <paramref name="height"/>: blue with a red 10 × 10 block at the top left; EXIF with the orientation and the date taken when given.</summary>
    internal static byte[] Photo(int width = 40, int height = 20, int orientation = 0, DateTime? taken = null, SKEncodedImageFormat format = SKEncodedImageFormat.Jpeg)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Blue);
            using var red = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, 10, 10, red);
        }
        using var image = SKImage.FromBitmap(bitmap);
        var data = image.Encode(format, 95).ToArray();
        if (format != SKEncodedImageFormat.Jpeg || (orientation == 0 && taken is null))
        {
            return data;
        }
        var segment = ExifSegment(orientation == 0 ? 1 : orientation, taken ?? new DateTime(2000, 1, 1));
        return [.. data[..2], .. segment, .. data[2..]];
    }

    /// <summary>An EXIF APP1 segment (little-endian TIFF): IFD0 with the orientation and the Exif IFD with DateTimeOriginal.</summary>
    private static byte[] ExifSegment(int orientation, DateTime taken)
    {
        var tiff = new byte[76];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 2);
        void Entry(int at, ushort tag, ushort type, uint count, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 4), count);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 8), value);
        }
        Entry(10, 0x0112, 3, 1, (uint)orientation);
        Entry(22, 0x8769, 4, 1, 38);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(38), 1);
        Entry(40, 0x9003, 2, 20, 56);
        System.Text.Encoding.ASCII.GetBytes(taken.ToString("yyyy:MM:dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(tiff, 56);
        var segment = new byte[4 + 6 + tiff.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(2 + 6 + tiff.Length));
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.CopyTo(segment, 10);
        return segment;
    }

    private static SKBitmap Decode(byte[] data) => SKBitmap.Decode(data);

    private static bool IsRed(SKColor c) => c.Red > 180 && c.Blue < 90;

    private static bool IsBlue(SKColor c) => c.Blue > 180 && c.Red < 90;

    [AvaloniaFact]
    public void Pictures_are_turned_by_the_camera_resized_and_converted()
    {
        // EXIF 6: the camera was turned; shown upright the picture is 20 × 40 and the red block at the top right
        var photo = Photo(orientation: 6);
        var upright = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Png });
        Assert.Equal((20, 40), (upright.Width, upright.Height));
        using (var bitmap = Decode(upright.Data))
        {
            Assert.True(IsRed(bitmap.GetPixel(15, 5)));
            Assert.True(IsBlue(bitmap.GetPixel(5, 5)));
            Assert.True(IsBlue(bitmap.GetPixel(15, 35)));
        }

        // without straightening: as stored
        var asStored = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, AutoOrient = false, Format = PictureFormat.Png });
        Assert.Equal((40, 20), (asStored.Width, asStored.Height));

        // turned and mirrored as asked
        var plain = Photo();
        using (var left = Decode(PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.None, Rotation = PictureRotation.Left, Format = PictureFormat.Png }).Data))
        {
            Assert.Equal((20, 40), (left.Width, left.Height));
            Assert.True(IsRed(left.GetPixel(5, 35))); // 90° counterclockwise: the top left goes to the bottom left
        }
        using (var mirrored = Decode(PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.None, Rotation = PictureRotation.FlipHorizontal, Format = PictureFormat.Png }).Data))
        {
            Assert.True(IsRed(mirrored.GetPixel(35, 5)));
            Assert.True(IsBlue(mirrored.GetPixel(5, 5)));
        }
        using (var flipped = Decode(PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.None, Rotation = PictureRotation.FlipVertical, Format = PictureFormat.Png }).Data))
        {
            Assert.True(IsRed(flipped.GetPixel(5, 15)));
        }

        // resized and written as WebP
        var small = PictureProcessor.Process(plain, "jpg", new PictureOptions { Resize = PictureResize.Percent, Percent = 50, Format = PictureFormat.Webp });
        Assert.Equal((20, 10), (small.Width, small.Height));
        using (var codec = SKCodec.Create(new SKMemoryStream(small.Data)))
        {
            Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        }

        // a PNG with transparency as JPEG: on white
        using var clear = new SKBitmap(new SKImageInfo(8, 8, SKColorType.Rgba8888, SKAlphaType.Premul));
        clear.Erase(SKColors.Transparent);
        var png = SKImage.FromBitmap(clear).Encode(SKEncodedImageFormat.Png, 100).ToArray();
        using var white = Decode(PictureProcessor.Process(png, "png", new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Jpeg }).Data);
        Assert.True(white.GetPixel(4, 4).Red > 240 && white.GetPixel(4, 4).Blue > 240);

        Assert.Throws<InvalidDataException>(() => PictureProcessor.Process("not a picture"u8.ToArray(), "jpg", new PictureOptions()));
    }

    [AvaloniaFact]
    public void A_jpeg_keeps_its_exif_with_the_orientation_set_upright()
    {
        var taken = new DateTime(2021, 8, 15, 10, 20, 30);
        var photo = Photo(orientation: 6, taken: taken);
        var result = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.LongestSide, LongestSide = 20 });
        var segment = Assert.Single(JpegMetadata.App1Segments(result.Data));
        Assert.Equal(1, JpegMetadata.OrientationOf(segment)); // the pixels were turned: upright now
        using (var stream = new MemoryStream(result.Data))
        {
            Assert.Equal(taken, NextCommander.Columns.PhotoDates.Read(stream));
        }
        using (var codec = SKCodec.Create(new SKMemoryStream(result.Data)))
        {
            Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
            Assert.Equal((10, 20), (codec.Info.Width, codec.Info.Height));
        }

        // not straightened: the orientation stays for the viewer to apply
        var kept = PictureProcessor.Process(photo, "jpg", new PictureOptions { Resize = PictureResize.None, AutoOrient = false });
        Assert.Equal(6, JpegMetadata.OrientationOf(Assert.Single(JpegMetadata.App1Segments(kept.Data))));

        // without keeping it: none
        var none = PictureProcessor.Process(photo, "jpg", new PictureOptions { KeepMetadata = false });
        Assert.Empty(JpegMetadata.App1Segments(none.Data));
    }

    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Path.GetFileName(nativePath)));
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task The_job_writes_next_to_the_original_asks_about_taken_names_and_replaces_in_place()
    {
        var folder = Path.Combine(_fx.Root, "pictures");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "a.jpg"), Photo());
        File.WriteAllBytes(Path.Combine(folder, "b.png"), Photo(format: SKEncodedImageFormat.Png));
        File.WriteAllBytes(Path.Combine(folder, "broken.jpg"), "no picture"u8.ToArray());
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        async Task<IReadOnlyList<VfsEntry>> Entries(params string[] names)
        {
            var all = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
            return [.. names.Select(n => all.Single(e => e.Name == n))];
        }

        // next to the original with a suffix, as WebP; a picture that cannot be read is an error of its own
        var options = new PictureOptions { Resize = PictureResize.Percent, Percent = 50, Format = PictureFormat.Webp, Output = PictureOutput.SameFolder, Suffix = "_small" };
        var job = new PictureJob(registry, await Entries("a.jpg", "b.png", "broken.jpg"), options, null, null);
        await job.RunAsync();
        Assert.True(File.Exists(Path.Combine(folder, "a_small.webp")));
        Assert.True(File.Exists(Path.Combine(folder, "b_small.webp")));
        Assert.Equal(2, job.Created.Count);
        Assert.Contains(job.Errors, e => e.Item.EndsWith("broken.jpg", StringComparison.Ordinal));

        // again: the names are taken; a new name is chosen
        var again = new PictureJob(registry, await Entries("a.jpg"), options, null, null) { Interaction = new AutoInteraction(ConflictAction.AutoRename) };
        await again.RunAsync();
        Assert.True(File.Exists(Path.Combine(folder, "a_small (2).webp")));
        var skip = new PictureJob(registry, await Entries("a.jpg"), options, null, null) { Interaction = new AutoInteraction(ConflictAction.Skip) };
        await skip.RunAsync();
        Assert.Empty(skip.Created);

        // in place, as JPEG: the PNG original goes to the trash, the new file has the JPEG name
        var trash = Path.Combine(_fx.Root, "trash");
        var replace = new PictureJob(registry, await Entries("b.png"), new PictureOptions { Resize = PictureResize.None, Format = PictureFormat.Jpeg, Output = PictureOutput.Replace }, null, new FolderTrash(trash));
        await replace.RunAsync();
        Assert.Empty(replace.Errors);
        Assert.False(File.Exists(Path.Combine(folder, "b.png")));
        Assert.True(File.Exists(Path.Combine(trash, "b.png")));
        Assert.True(File.Exists(Path.Combine(folder, "b.jpg")));
        Assert.Equal([VfsPath.Local(Path.Combine(folder, "b.png"))], replace.Trashed);
        Assert.Empty(Directory.GetFiles(folder, "*.nc~*")); // no temporary file left

        // undone: the new picture removed (no store here to bring the original back: said in the plan)
        var undo = NextCommander.App.Services.FileUndo.ForPictures(registry, replace, null, null);
        Assert.NotNull(undo);
        await undo.RunAsync(CancellationToken.None);
        Assert.False(File.Exists(Path.Combine(folder, "b.jpg")));
    }

    [AvaloniaFact]
    public async Task The_command_writes_into_the_other_panel_and_ctrl_z_takes_it_back()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("photo.jpg"), Photo());
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "photo.jpg");

        _fx.Dialogs.PictureToolHandler = request =>
        {
            Assert.Single(request.Pictures);
            Assert.Equal(_fx.R(), request.OtherFolder?.TrimEnd(Path.DirectorySeparatorChar));
            var o = request.Options.Clone();
            o.Resize = PictureResize.LongestSide;
            o.LongestSide = 20;
            o.Output = PictureOutput.OtherPanel;
            return o;
        };
        await vm.ExecuteAsync("nc_PictureTool");
        Assert.True(File.Exists(_fx.R("photo.jpg")));
        using (var codec = SKCodec.Create(_fx.R("photo.jpg")))
        {
            Assert.Equal((20, 10), (codec.Info.Width, codec.Info.Height));
        }
        Assert.Equal(20, vm.Settings.PictureTool.LongestSide); // kept for the next time
        Assert.Contains(vm.Right.Items, i => i.FullName == "photo.jpg");

        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("The picture made is", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.False(File.Exists(_fx.R("photo.jpg")));
        Assert.True(File.Exists(_fx.L("photo.jpg")));

        // nothing but other files: said, no window
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        _fx.Dialogs.PictureToolHandler = _ => throw new InvalidOperationException("not to be asked");
        await vm.ExecuteAsync("nc_PictureTool");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Select pictures first", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task The_window_shows_the_settings_and_refuses_a_name_that_would_replace_the_original()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("photo.jpg"), Photo());
        await vm.Left.RefreshAsync();
        var entry = vm.Left.Items.First(i => i.FullName == "photo.jpg").Entry!;
        var dialog = _fx.Track(new PictureToolDialog(new PictureToolRequest([entry], 2, new PictureOptions { Format = PictureFormat.Webp, Output = PictureOutput.SameFolder }, _fx.R())));
        dialog.Show();
        await SettleAsync();
        string[] Texts() => [.. dialog.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];
        Button Start() => dialog.GetLogicalDescendants().OfType<Button>().Single(b => b.Content as string == "Start");
        Assert.Contains("1 picture", Texts());
        Assert.Contains(Texts(), t => t.StartsWith("2 other files are left out", StringComparison.Ordinal));
        Assert.Contains("photo.jpg → photo_edited.webp", Texts());
        Assert.True(Start().IsEnabled);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            dialog.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "picture-tool.png"));
        }

        // the same format without a suffix would write over the original: Start waits
        var formats = dialog.GetLogicalDescendants().OfType<ComboBox>().ToList();
        formats[1].SelectedIndex = 0; // Keep the format
        dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = string.Empty;
        await SettleAsync();
        Assert.False(Start().IsEnabled);
        Assert.Contains(Texts(), t => t.StartsWith("Without a suffix", StringComparison.Ordinal));

        dialog.GetLogicalDescendants().OfType<TextBox>().Single().Text = "-1k";
        await SettleAsync();
        Assert.True(Start().IsEnabled);
        Start().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("-1k", dialog.Result?.Suffix);
        Assert.Equal(PictureFormat.Keep, dialog.Result?.Format);
    }

    [AvaloniaFact]
    public async Task Multi_rename_names_photos_by_the_date_taken()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("IMG_1.jpg"), Photo(taken: new DateTime(2019, 7, 1, 9, 8, 7)));
        await vm.Left.RefreshAsync();
        var entries = vm.Left.Items.Where(i => i.FullName is "IMG_1.jpg" or "a.txt").Select(i => i.Entry!).ToList();
        var window = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        window.Show();
        await SettleAsync();
        window.Apply(new MultiRenameOptions { NameMask = "[YMD]_[hms]", DateSource = RenameDateSource.Taken });
        await window.DatesRead;
        await SettleAsync();
        var a = File.GetLastWriteTime(_fx.L("a.txt"));
        Assert.Equal("20190701_090807.jpg", window.Plan.Single(p => p.Source.Name == "IMG_1.jpg").NewName);
        Assert.Equal(a.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".txt", window.Plan.Single(p => p.Source.Name == "a.txt").NewName);
        Assert.Contains(window.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "1 of 2 files have a date taken; the others use their last change.");
        Assert.Equal(RenameDateSource.Taken, window.Options.DateSource);
    }
}
