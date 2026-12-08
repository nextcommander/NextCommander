using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NextCommander.App.Controls;
using NextCommander.App.Services.Design;
using NextCommander.App.Services.Maps;
using NextCommander.Columns;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>What the map of photos shows and what it can do in the main window.</summary>
public sealed record PhotoMapRequest(IReadOnlyList<VfsEntry> Photos, ProviderRegistry Registry, Func<VfsEntry, Task> GoToFile, string? TileFolder);

/// <summary>A photo in the strip below the map.</summary>
public sealed class MapPhoto(VfsEntry entry, PhotoPlace place)
{
    public VfsEntry Entry { get; } = entry;

    public PhotoPlace Place { get; } = place;

    public string Name => Entry.Name;

    public string Taken => Place.Taken is { } taken ? taken.ToString("g", System.Globalization.CultureInfo.CurrentCulture) : string.Empty;

    /// <summary>The small picture (null until it is read, or when it cannot be).</summary>
    public Bitmap? Thumbnail { get; set; }
}

/// <summary>
/// Tools > Map of photos (user's request, 6 December 2026): the selected photos with a GPS place as pins on an
/// OpenStreetMap map; a click on a pin lists its photos below with small pictures, a double click (or Show in the
/// panel) puts the panel's cursor on one.
/// </summary>
public sealed class PhotoMapView : UserControl, IPanelTool
{
    private readonly PhotoMapRequest _request;
    private readonly MapTiles _tiles;
    private readonly MapControl _map;
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _stripTitle = new() { Classes = { "nc-section" } };
    private readonly ListBox _strip = new() { Height = 150, Background = Brushes.Transparent };
    private readonly Button _show = Nc.Button("Show in the panel", "primary");
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Bitmap> _thumbnails = [];

    public PhotoMapView(PhotoMapRequest request)
    {
        _request = request;
        Focusable = true;
        this[!BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        this[!ForegroundProperty] = new DynamicResourceExtension("NcTextBrush");

        _tiles = new MapTiles(request.TileFolder);
        _map = new MapControl(_tiles);
        _map.PinsClicked += (_, pins) => ShowPhotos(pins);

        _strip.ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 });
        _strip.ItemsSource = Photos;
        _strip.ItemTemplate = new FuncDataTemplate<MapPhoto>((photo, _) => PhotoCell(photo));
        ScrollViewer.SetHorizontalScrollBarVisibility(_strip, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        _strip.SelectionChanged += (_, _) => _show.IsEnabled = _strip.SelectedItem is MapPhoto;
        _strip.DoubleTapped += async (_, _) => await ShowSelectedAsync();
        _show.IsEnabled = false;
        _show.Click += async (_, _) => await ShowSelectedAsync();
        _stripTitle.Text = "Click a pin to see its photos.";

        var zoomIn = Nc.Button("+", "ghost");
        zoomIn.Click += (_, _) => _map.ZoomBy(1);
        ToolTip.SetTip(zoomIn, "Zoom in");
        var zoomOut = Nc.Button("−", "ghost");
        zoomOut.Click += (_, _) => _map.ZoomBy(-1);
        ToolTip.SetTip(zoomOut, "Zoom out");
        var fit = Nc.Button("Show all", "ghost");
        fit.Click += (_, _) => _map.FitAll();

        var top = new DockPanel { Margin = new Thickness(14, 10) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { zoomIn, zoomOut, fit } };
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(_status);

        var stripHead = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(_show, Dock.Right);
        stripHead.Children.Add(_show);
        stripHead.Children.Add(_stripTitle);
        var bottom = new Border { Padding = new Thickness(14, 10), BorderThickness = new Thickness(0, 1, 0, 0), Child = new DockPanel { Children = { stripHead, _strip } } };
        DockPanel.SetDock(stripHead, Dock.Top);
        bottom[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");
        bottom[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.AddRange([top, bottom, _map]);
        Content = root;

        AttachedToVisualTree += async (_, _) =>
        {
            if (!_started)
            {
                _started = true; // once: moving between the panel and its page attaches it again
                await LoadAsync();
            }
        };
    }

    private bool _started;
    private bool _released;

    public string ToolName => "Map of photos";

    public string ToolCommand => "nc_PhotoMap";

    /// <summary>The tip of its page's tab: the folder of the photos.</summary>
    public string PageText => _request.Photos.Count > 0 && _request.Photos[0].Path.Parent is { } parent ? parent.ToDisplayString() : string.Empty;

    public object Request => _request;

    public event EventHandler? CloseRequested;

    /// <summary>Done with the map: reading stops, the tiles and small pictures go.</summary>
    public void Release()
    {
        if (_released)
        {
            return;
        }
        _released = true;
        _cts.Cancel();
        _tiles.Dispose();
        _map.Release();
        foreach (var thumbnail in _thumbnails)
        {
            thumbnail.Dispose();
        }
        _thumbnails.Clear();
    }

    /// <summary>The photos of the pin clicked last.</summary>
    public ObservableCollection<MapPhoto> Photos { get; } = [];

    /// <summary>The photos with a place (after loading).</summary>
    public IReadOnlyList<MapPhoto> Located { get; private set; } = [];

    public MapControl Map => _map;

    public string StatusText => _status.Text ?? string.Empty;

    /// <summary>Done reading the places (tests).</summary>
    public Task PlacesRead => _loaded.Task;

    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _placesDone;

    /// <summary>Reads the places of the photos, four at a time, then shows every one with a place.</summary>
    private async Task LoadAsync()
    {
        try
        {
            var photos = _request.Photos;
            var read = 0;
            _status.Text = $"Reading the places of the photos... {read} / {photos.Count}";
            using var gate = new SemaphoreSlim(4);
            var results = await Task.WhenAll(photos.Select(async entry =>
            {
                await gate.WaitAsync(_cts.Token);
                try
                {
                    var place = await PhotoLocations.ReadAsync(entry, _request.Registry, _cts.Token);
                    var done = Interlocked.Increment(ref read);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (!_placesDone)
                        {
                            _status.Text = $"Reading the places of the photos... {done} / {photos.Count}";
                        }
                    });
                    return new MapPhoto(entry, place ?? new PhotoPlace(null, null));
                }
                finally
                {
                    gate.Release();
                }
            }));
            _placesDone = true; // a progress line still on its way does not cover the result
            Located = [.. results.Where(r => r.Place.Location is not null)];
            var without = results.Length - Located.Count;
            _status.Text = Located.Count == 0
                ? "None of these photos has a GPS place."
                : without > 0
                    ? $"{Located.Count} photos on the map; {without} without a GPS place."
                    : Located.Count == 1 ? "1 photo on the map." : $"{Located.Count} photos on the map.";
            _map.Pins = [.. Located.Select(p => new MapPin(p.Place.Location!.Value, p))];
            _map.FitAll();
        }
        catch (OperationCanceledException)
        {
            // the window was closed
        }
        finally
        {
            _loaded.TrySetResult();
        }
    }

    /// <summary>The photos of a pin in the strip (by the date taken), their small pictures read in the background.</summary>
    public void ShowPhotos(IReadOnlyList<MapPin> pins)
    {
        Photos.Clear();
        foreach (var photo in pins.Select(p => (MapPhoto)p.Item).OrderBy(p => p.Place.Taken ?? DateTime.MaxValue).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Photos.Add(photo);
        }
        _stripTitle.Text = Photos.Count == 1 ? "1 photo here" : $"{Photos.Count} photos here";
        _strip.SelectedIndex = Photos.Count > 0 ? 0 : -1;
        _ = LoadThumbnailsAsync([.. Photos]);
    }

    private async Task LoadThumbnailsAsync(IReadOnlyList<MapPhoto> photos)
    {
        foreach (var photo in photos.Where(p => p.Thumbnail is null).Take(60))
        {
            try
            {
                var bitmap = await Task.Run(async () =>
                {
                    await using var stream = await _request.Registry.Resolve(photo.Entry.Path).OpenReadAsync(photo.Entry.Path, _cts.Token);
                    await using var seekable = stream.CanSeek ? stream : await Core.Text.SpooledCopy.CopyAsync(stream, _cts.Token);
                    return Pictures.Decode(seekable, out _, maxPixels: 160 * 120);
                }, _cts.Token);
                _thumbnails.Add(bitmap);
                photo.Thumbnail = bitmap;
                RefreshCell(photo);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException
                or InvalidOperationException or OperationCanceledException)
            {
                if (_cts.IsCancellationRequested)
                {
                    return;
                }
                // no small picture (HEIC, RAW): the cell shows the name only
            }
        }
    }

    /// <summary>A photo's cell is made again once its small picture came.</summary>
    private void RefreshCell(MapPhoto photo)
    {
        var index = Photos.IndexOf(photo);
        if (index >= 0)
        {
            var selected = _strip.SelectedIndex;
            Photos[index] = photo;
            _strip.SelectedIndex = selected;
        }
    }

    private static Control PhotoCell(MapPhoto? photo)
    {
        if (photo is null)
        {
            return new Panel();
        }
        var picture = new Border
        {
            Width = 140,
            Height = 96,
            CornerRadius = new CornerRadius(6),
            ClipToBounds = true,
            Child = photo.Thumbnail is { } bitmap
                ? new Image { Source = bitmap, Stretch = Stretch.UniformToFill }
                : new TextBlock { Text = photo.Entry.Extension.ToUpperInvariant(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } },
        };
        picture[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface2Brush");
        var name = new TextBlock { Text = photo.Name, Width = 140, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        ToolTip.SetTip(name, photo.Name);
        var taken = new TextBlock { Text = photo.Taken, FontSize = 11, Classes = { "noloc" } };
        taken[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        return new StackPanel { Spacing = 3, Children = { picture, name, taken } };
    }

    private async Task ShowSelectedAsync()
    {
        if (_strip.SelectedItem is MapPhoto photo)
        {
            await _request.GoToFile(photo.Entry);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}
