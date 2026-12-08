using System.Buffers.Binary;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Controls;
using NextCommander.App.Services.Maps;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Columns;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using SkiaSharp;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The map of photos (user's request, 6 December 2026): GPS places, tiles, pins, the window.</summary>
public sealed class PhotoMapTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public PhotoMapTests()
    {
        // never the network in tests: a plain tile for every place
        MapTiles.FetchOverride = (z, x, y, ct) => Task.FromResult(Tile(SKColors.Beige));
    }

    public void Dispose()
    {
        MapTiles.FetchOverride = null;
        _fx.Dispose();
    }

    private static byte[] Tile(SKColor color)
    {
        using var bitmap = new SKBitmap(256, 256);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    /// <summary>A JPEG with an EXIF GPS place (degrees, minutes, seconds as rationals; S / W by their references).</summary>
    internal static byte[] PhotoAt(double latitude, double longitude)
    {
        var tiff = new byte[128];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        void Entry(int at, ushort tag, ushort type, uint count, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 4), count);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 8), value);
        }
        void Rationals(int at, double degrees)
        {
            degrees = Math.Abs(degrees);
            var d = Math.Floor(degrees);
            var m = Math.Floor((degrees - d) * 60);
            var s = Math.Round((((degrees - d) * 60) - m) * 60 * 1000);
            uint[] values = [(uint)d, 1, (uint)m, 1, (uint)s, 1000];
            for (var i = 0; i < values.Length; i++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + (i * 4)), values[i]);
            }
        }
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 1);
        Entry(10, 0x8825, 4, 1, 26); // the GPS IFD
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(26), 4);
        Entry(28, 0x0001, 2, 2, latitude < 0 ? 'S' : 'N');
        Entry(40, 0x0002, 5, 3, 80);
        Entry(52, 0x0003, 2, 2, longitude < 0 ? 'W' : 'E');
        Entry(64, 0x0004, 5, 3, 104);
        Rationals(80, latitude);
        Rationals(104, longitude);
        var segment = new byte[10 + tiff.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(8 + tiff.Length));
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.CopyTo(segment, 10);
        var jpeg = PictureToolTests.Photo();
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }

    [AvaloniaFact]
    public void The_gps_place_is_read_from_the_exif()
    {
        using (var stream = new MemoryStream(PhotoAt(41.0082, 28.9784)))
        {
            var place = PhotoLocations.Read(stream);
            Assert.NotNull(place?.Location);
            Assert.Equal(41.0082, place.Location.Value.Latitude, 4);
            Assert.Equal(28.9784, place.Location.Value.Longitude, 4);
        }
        using (var stream = new MemoryStream(PhotoAt(-33.8568, -70.6483)))
        {
            var place = PhotoLocations.Read(stream)!.Location!.Value;
            Assert.True(place.Latitude < 0 && place.Longitude < 0); // south and west
        }
        using (var stream = new MemoryStream(PictureToolTests.Photo()))
        {
            Assert.Null(PhotoLocations.Read(stream)?.Location);
        }
    }

    [AvaloniaFact]
    public async Task Tiles_come_once_and_are_kept_on_disk()
    {
        var folder = Path.Combine(_fx.Root, "tiles");
        var fetched = 0;
        MapTiles.FetchOverride = (z, x, y, ct) =>
        {
            Interlocked.Increment(ref fetched);
            return Task.FromResult(Tile(SKColors.Green));
        };
        using (var tiles = new MapTiles(folder))
        {
            var arrived = new TaskCompletionSource();
            tiles.TileArrived += (_, _) => arrived.TrySetResult();
            Assert.Null(tiles.Get(3, 4, 2)); // asked for: not at hand yet
            Assert.Null(tiles.Get(3, 4, 2)); // asked again while it comes: no second download
            await WaitUntilAsync(() => arrived.Task.IsCompleted);
            Assert.NotNull(tiles.Get(3, 4, 2));
            Assert.Equal(1, fetched);
        }
        Assert.True(File.Exists(Path.Combine(folder, "3", "4", "2.png")));

        // the next map: from the disk, no download
        MapTiles.FetchOverride = (z, x, y, ct) => throw new HttpRequestException("offline");
        using var again = new MapTiles(folder);
        var came = new TaskCompletionSource();
        again.TileArrived += (_, _) => came.TrySetResult();
        Assert.Null(again.Get(3, 4, 2));
        await WaitUntilAsync(() => came.Task.IsCompleted);
        Assert.NotNull(again.Get(3, 4, 2));

        // offline: no tile, not asked again at once
        Assert.Null(again.Get(5, 1, 1));
        await Task.Delay(100);
        Dispatcher();
        Assert.Null(again.Get(5, 1, 1));
    }

    private static void Dispatcher() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    [AvaloniaFact]
    public async Task The_window_pins_the_photos_and_lists_a_pins_photos()
    {
        var folder = Path.Combine(_fx.Root, "trip");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "galata.jpg"), PhotoAt(41.0256, 28.9741));
        File.WriteAllBytes(Path.Combine(folder, "karakoy.jpg"), PhotoAt(41.0240, 28.9770));
        File.WriteAllBytes(Path.Combine(folder, "anitkabir.jpg"), PhotoAt(39.9250, 32.8369));
        File.WriteAllBytes(Path.Combine(folder, "nogps.jpg"), PictureToolTests.Photo());
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var entries = await registry.Resolve(VfsPath.Local(folder)).ListAsync(VfsPath.Local(folder), CancellationToken.None);
        VfsEntry? shown = null;
        var window = new PhotoMapView(new PhotoMapRequest(entries, registry, entry =>
        {
            shown = entry;
            return Task.CompletedTask;
        }, Path.Combine(_fx.Root, "tiles")));
        var host = _fx.Track(new Avalonia.Controls.Window { Content = window, Width = 1100, Height = 760 });
        host.Closed += (_, _) => window.Release();
        host.Show();
        await window.PlacesRead;
        await SettleAsync();

        Assert.Equal("3 photos on the map; 1 without a GPS place.", window.StatusText);
        Assert.Equal(3, window.Map.Pins.Count);
        Assert.InRange(window.Map.Zoom, 5, 9);
        // the two in Istanbul are one pin at this zoom, Ankara another
        var groups = window.Map.DrawnGroups;
        Assert.Equal(2, groups.Count);
        var istanbul = groups.Single(g => g.Pins.Count == 2);
        Assert.Equal(istanbul.Pins, window.Map.GroupAt(istanbul.At));

        window.Map.Selected = istanbul.Pins;
        window.ShowPhotos(istanbul.Pins);
        await WaitUntilAsync(() => window.Photos.All(p => p.Thumbnail is not null));
        await SettleAsync();
        Assert.Equal(["galata.jpg", "karakoy.jpg"], window.Photos.Select(p => p.Name).Order());
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            host.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "photo-map.png"));
        }

        // closer: the two come apart
        window.Map.SetView(new GeoPoint(41.0248, 28.9755), 17);
        await SettleAsync();
        Assert.Equal(2, window.Map.DrawnGroups.Count(g => g.Pins.Count == 1 && g.At.X > 0 && g.At.X < window.Map.Bounds.Width));

        // Show in the panel
        var button = Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(window).OfType<Avalonia.Controls.Button>()
            .Single(b => b.Content is string text && text == "Show in the panel");
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        await SettleAsync();
        Assert.NotNull(shown);
        Assert.Contains(shown!.Name, new[] { "galata.jpg", "karakoy.jpg" });
    }

    [AvaloniaFact]
    public async Task The_command_maps_only_the_selected_photos_in_the_other_panel()
    {
        var (w, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("galata.jpg"), PhotoAt(41.0256, 28.9741));
        File.WriteAllBytes(_fx.L("other.jpg"), PhotoAt(39.9250, 32.8369));
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "galata.jpg");
        await vm.ExecuteAsync("nc_PhotoMap");
        var request = vm.PanelTool as PhotoMapRequest;
        Assert.NotNull(request);
        Assert.Equal(["galata.jpg"], request.Photos.Select(p => p.Name));
        Assert.EndsWith("tiles", request.TileFolder, StringComparison.Ordinal);
        Assert.Same(vm.RightSide, vm.PanelToolSide); // in place of the other panel, like the picture tool
        var map = Assert.IsType<PhotoMapView>(w.PanelTool);
        Assert.True(w.PanelToolHost.IsVisible);
        await map.PlacesRead;
        Assert.Single(map.Located);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            await SettleAsync();
            Directory.CreateDirectory(shots);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "photo-map-panel.png"));
        }

        // Maximize: the same map on a page with a tab; Back into the panel; Esc closes it
        w.MaximizeTool();
        Assert.Null(w.PanelTool);
        Assert.Same(map, w.ToolPage);
        Assert.Equal(WorkspacePage.Tool, w.CurrentPage);

        // Show in the panel from the page: the files page again, the cursor on the photo, the panel marked for a moment
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        map.ShowPhotos(map.Map.Pins);
        await SettleAsync();
        Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(map).OfType<Avalonia.Controls.Button>()
            .Single(b => b.Content is string text && text == "Show in the panel")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        await WaitUntilAsync(() => w.ActiveView.IsFlashing);
        Assert.Equal(WorkspacePage.Files, w.CurrentPage);
        Assert.Equal("galata.jpg", vm.Left.CursorItem?.FullName);
        Assert.Same(map, w.ToolPage); // the map stays on its page
        await WaitUntilAsync(() => !w.ActiveView.IsFlashing, 5000);
        w.RestoreTool();
        Assert.Null(w.ToolPage);
        Assert.Same(map, w.PanelTool);
        Assert.Single(map.Located); // not read again

        // the picture tool takes its place: one tool over the panel at a time
        await vm.ExecuteAsync("nc_PictureTool");
        Assert.IsType<PictureToolView>(w.PanelTool);
        await vm.ExecuteAsync("nc_PhotoMap");
        map = Assert.IsType<PhotoMapView>(w.PanelTool);
        map.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape, Source = map });
        Assert.Null(vm.PanelTool);
        Assert.False(w.PanelToolHost.IsVisible);

        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_PhotoMap");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Select photos first", StringComparison.Ordinal));
    }
}
