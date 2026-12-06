using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NextCommander.App.Services.Maps;
using NextCommander.Core.Imaging;

namespace NextCommander.App.Controls;

/// <summary>A pin of the map: a place and what it stands for.</summary>
public sealed record MapPin(GeoPoint Location, object Item);

/// <summary>
/// A map of OpenStreetMap tiles with pins (user's request, 6 December 2026: photos on a map): dragged with the mouse,
/// zoomed with the wheel around the pointer (or a double click, + / -), pins closer than a pin's size drawn as one with
/// their count; a click on a pin raises <see cref="PinsClicked"/> with what it stands for.
/// </summary>
public sealed class MapControl : Control
{
    private const double PinRadius = 9;
    private const double GroupRadius = 30;
    private readonly MapTiles _tiles;
    private readonly TextLayoutCache _texts = new();
    private IReadOnlyList<MapPin> _pins = [];
    private IReadOnlyList<MapCluster<MapPin>> _groups = [];
    private (double X, double Y) _center;
    private int _zoom = 2;
    private Point? _pressed;
    private (double X, double Y) _pressedCenter;
    private bool _dragged;
    private IReadOnlyList<MapPin>? _selected;

    public MapControl(MapTiles tiles)
    {
        _tiles = tiles;
        _tiles.TileArrived += (_, _) => InvalidateVisual();
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        _center = WebMercator.ToPixel(new GeoPoint(20, 0), _zoom);
    }

    /// <summary>Pins were clicked (one, or a group).</summary>
    public event EventHandler<IReadOnlyList<MapPin>>? PinsClicked;

    public int Zoom => _zoom;

    /// <summary>The place in the middle of the map.</summary>
    public GeoPoint Center => WebMercator.FromPixel(_center.X, _center.Y, _zoom);

    /// <summary>The pins, drawn at once.</summary>
    public IReadOnlyList<MapPin> Pins
    {
        get => _pins;
        set
        {
            _pins = value;
            _selected = null;
            Regroup();
        }
    }

    /// <summary>The pins drawn as selected (the group clicked last).</summary>
    public IReadOnlyList<MapPin>? Selected
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    /// <summary>The groups as drawn now, in control coordinates (tests).</summary>
    internal IReadOnlyList<(Point At, IReadOnlyList<MapPin> Pins)> DrawnGroups =>
        [.. _groups.Select(g => (ToControl(g.X, g.Y), g.Items))];

    public void SetView(GeoPoint center, int zoom)
    {
        _zoom = Math.Clamp(zoom, WebMercator.MinZoom, WebMercator.MaxZoom);
        _center = WebMercator.ToPixel(center, _zoom);
        Regroup();
    }

    /// <summary>Shows every pin (a few pixels of margin around them).</summary>
    public void FitAll()
    {
        var size = Bounds.Size.Width > 0 ? Bounds.Size : new Size(800, 500);
        var (center, zoom) = WebMercator.Fit([.. _pins.Select(p => p.Location)], size.Width, size.Height, margin: 50);
        SetView(center, zoom);
    }

    /// <summary>One step closer (<paramref name="steps"/> &gt; 0) or farther, keeping the place under <paramref name="at"/> where it is.</summary>
    public void ZoomBy(int steps, Point? at = null)
    {
        var zoom = Math.Clamp(_zoom + steps, WebMercator.MinZoom, WebMercator.MaxZoom);
        if (zoom == _zoom)
        {
            return;
        }
        var point = at ?? new Point(Bounds.Width / 2, Bounds.Height / 2);
        var anchor = WebMercator.FromPixel(_center.X - (Bounds.Width / 2) + point.X, _center.Y - (Bounds.Height / 2) + point.Y, _zoom);
        _zoom = zoom;
        var (ax, ay) = WebMercator.ToPixel(anchor, _zoom);
        _center = (ax + (Bounds.Width / 2) - point.X, ay + (Bounds.Height / 2) - point.Y);
        Regroup();
    }

    private Point ToControl(double worldX, double worldY) =>
        new(worldX - _center.X + (Bounds.Width / 2), worldY - _center.Y + (Bounds.Height / 2));

    private void Regroup()
    {
        _groups = MapClusters.Group(_pins.Select(p =>
        {
            var (x, y) = WebMercator.ToPixel(p.Location, _zoom);
            return (p, x, y);
        }), GroupRadius);
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        _texts.NextFrame();
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0xAA, 0xD3, 0xDF)), bounds); // the sea, while tiles come

        // the tiles in sight (the world repeats east and west)
        var count = 1 << _zoom;
        var left = _center.X - (bounds.Width / 2);
        var top = _center.Y - (bounds.Height / 2);
        var firstX = (int)Math.Floor(left / WebMercator.TileSize);
        var firstY = Math.Max(0, (int)Math.Floor(top / WebMercator.TileSize));
        var lastX = (int)Math.Floor((left + bounds.Width) / WebMercator.TileSize);
        var lastY = Math.Min(count - 1, (int)Math.Floor((top + bounds.Height) / WebMercator.TileSize));
        for (var ty = firstY; ty <= lastY; ty++)
        {
            for (var tx = firstX; tx <= lastX; tx++)
            {
                var wrapped = ((tx % count) + count) % count;
                var rect = new Rect((tx * WebMercator.TileSize) - left, (ty * WebMercator.TileSize) - top, WebMercator.TileSize, WebMercator.TileSize);
                if (_tiles.Get(_zoom, wrapped, ty) is { } tile)
                {
                    context.DrawImage(tile, new Rect(tile.Size), rect);
                }
            }
        }

        // the pins: a group with its count, the selected one in orange
        var accent = new SolidColorBrush(Color.FromRgb(0x1E, 0x6F, 0xD9));
        var chosen = new SolidColorBrush(Color.FromRgb(0xF0, 0x8A, 0x24));
        var white = new Pen(Brushes.White, 2);
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        foreach (var group in _groups)
        {
            var at = ToControl(group.X, group.Y);
            var radius = group.Items.Count == 1 ? PinRadius : Math.Min(22, PinRadius + 4 + (Math.Log10(group.Items.Count) * 5));
            if (at.X < -radius || at.Y < -radius || at.X > bounds.Width + radius || at.Y > bounds.Height + radius)
            {
                continue;
            }
            var selected = _selected is { } s && group.Items.Any(s.Contains);
            context.DrawEllipse(selected ? chosen : accent, white, at, radius, radius);
            if (group.Items.Count > 1)
            {
                var text = _texts.Get(group.Items.Count.ToString(System.Globalization.CultureInfo.CurrentCulture), face, 11, Brushes.White);
                text.Draw(context, new Point(at.X - (text.WidthIncludingTrailingWhitespace / 2), at.Y - (text.Height / 2)));
            }
        }

        // the tiles' license
        var attribution = _texts.Get(MapTiles.Attribution, Typeface.Default, 11, Brushes.Black);
        var box = new Rect(bounds.Width - attribution.WidthIncludingTrailingWhitespace - 10, bounds.Height - attribution.Height - 4,
            attribution.WidthIncludingTrailingWhitespace + 10, attribution.Height + 4);
        context.FillRectangle(new SolidColorBrush(Colors.White, 0.75), box);
        attribution.Draw(context, new Point(box.X + 5, box.Y + 2));
    }

    /// <summary>The group drawn at <paramref name="point"/> (null: none there).</summary>
    internal IReadOnlyList<MapPin>? GroupAt(Point point)
    {
        MapCluster<MapPin>? best = null;
        var bestDistance = double.MaxValue;
        foreach (var group in _groups)
        {
            var at = ToControl(group.X, group.Y);
            var radius = group.Items.Count == 1 ? PinRadius + 3 : 24;
            var distance = Point.Distance(at, point);
            if (distance <= radius && distance < bestDistance)
            {
                (best, bestDistance) = (group, distance);
            }
        }
        return best?.Items;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        if (e.ClickCount == 2)
        {
            ZoomBy(1, e.GetPosition(this));
            _pressed = null;
            e.Handled = true;
            return;
        }
        _pressed = e.GetPosition(this);
        _pressedCenter = _center;
        _dragged = false;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_pressed is not { } start)
        {
            return;
        }
        var now = e.GetPosition(this);
        if (!_dragged && Point.Distance(now, start) < 4)
        {
            return;
        }
        _dragged = true;
        var size = WebMercator.WorldSize(_zoom);
        _center = (_pressedCenter.X - (now.X - start.X), Math.Clamp(_pressedCenter.Y - (now.Y - start.Y), 0, size));
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_pressed is null)
        {
            return;
        }
        _pressed = null;
        e.Pointer.Capture(null);
        if (!_dragged && GroupAt(e.GetPosition(this)) is { } pins)
        {
            Selected = pins;
            PinsClicked?.Invoke(this, pins);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        ZoomBy(e.Delta.Y > 0 ? 1 : -1, e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Add or Key.OemPlus:
                ZoomBy(1);
                e.Handled = true;
                break;
            case Key.Subtract or Key.OemMinus:
                ZoomBy(-1);
                e.Handled = true;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                const double step = 100;
                _center = e.Key switch
                {
                    Key.Left => (_center.X - step, _center.Y),
                    Key.Right => (_center.X + step, _center.Y),
                    Key.Up => (_center.X, Math.Max(0, _center.Y - step)),
                    _ => (_center.X, Math.Min(WebMercator.WorldSize(_zoom), _center.Y + step)),
                };
                InvalidateVisual();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Lets go of the text layouts (the window is closed).</summary>
    public void Release() => _texts.Dispose();
}
