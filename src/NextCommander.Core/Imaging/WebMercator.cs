namespace NextCommander.Core.Imaging;

/// <summary>A place on the earth in degrees (north and east positive).</summary>
public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    /// <summary>Whether the numbers are a place (the GPS of some cameras writes 0, 0 when it had no fix).</summary>
    public bool IsValid => double.IsFinite(Latitude) && double.IsFinite(Longitude)
        && Math.Abs(Latitude) <= 90 && Math.Abs(Longitude) <= 180 && (Latitude != 0 || Longitude != 0);
}

/// <summary>
/// The Web Mercator projection of map tiles (OpenStreetMap and others): at zoom z the world is 256 · 2^z pixels wide,
/// x growing east from 180° W, y growing south from 85.05° N (user's request, 6 December 2026: photos on a map).
/// </summary>
public static class WebMercator
{
    public const int TileSize = 256;

    /// <summary>The latitude the square map ends at, north and south.</summary>
    public const double MaxLatitude = 85.05112878;

    public const int MinZoom = 1;

    /// <summary>The closest zoom OpenStreetMap's standard tiles have.</summary>
    public const int MaxZoom = 19;

    /// <summary>The width (and height) of the world in pixels at <paramref name="zoom"/>.</summary>
    public static double WorldSize(int zoom) => TileSize * Math.Pow(2, zoom);

    /// <summary>The world pixel of a place at <paramref name="zoom"/>.</summary>
    public static (double X, double Y) ToPixel(GeoPoint point, int zoom)
    {
        var size = WorldSize(zoom);
        var latitude = Math.Clamp(point.Latitude, -MaxLatitude, MaxLatitude) * Math.PI / 180;
        var x = (point.Longitude + 180) / 360 * size;
        var y = (1 - (Math.Log(Math.Tan(latitude) + (1 / Math.Cos(latitude))) / Math.PI)) / 2 * size;
        return (x, y);
    }

    /// <summary>The place at a world pixel at <paramref name="zoom"/>.</summary>
    public static GeoPoint FromPixel(double x, double y, int zoom)
    {
        var size = WorldSize(zoom);
        var longitude = (x / size * 360) - 180;
        var n = Math.PI - (2 * Math.PI * y / size);
        var latitude = 180 / Math.PI * Math.Atan(Math.Sinh(n));
        return new GeoPoint(latitude, longitude);
    }

    /// <summary>
    /// The middle and the closest zoom at which all <paramref name="points"/> fit into <paramref name="width"/> ×
    /// <paramref name="height"/> pixels with <paramref name="margin"/> around them (one place: <paramref name="singleZoom"/>).
    /// </summary>
    public static (GeoPoint Center, int Zoom) Fit(IReadOnlyList<GeoPoint> points, double width, double height, double margin = 40, int singleZoom = 15)
    {
        if (points.Count == 0)
        {
            return (new GeoPoint(20, 0), 2);
        }
        var usableWidth = Math.Max(1, width - (2 * margin));
        var usableHeight = Math.Max(1, height - (2 * margin));
        for (var zoom = MaxZoom; zoom >= MinZoom; zoom--)
        {
            var pixels = points.Select(p => ToPixel(p, zoom)).ToList();
            var (minX, maxX) = (pixels.Min(p => p.X), pixels.Max(p => p.X));
            var (minY, maxY) = (pixels.Min(p => p.Y), pixels.Max(p => p.Y));
            if (maxX - minX <= usableWidth && maxY - minY <= usableHeight)
            {
                var center = FromPixel((minX + maxX) / 2, (minY + maxY) / 2, zoom);
                return (center, maxX - minX < 1 && maxY - minY < 1 ? Math.Min(zoom, singleZoom) : zoom);
            }
        }
        var all = points.Select(p => ToPixel(p, MinZoom)).ToList();
        return (FromPixel((all.Min(p => p.X) + all.Max(p => p.X)) / 2, (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2, MinZoom), MinZoom);
    }
}

/// <summary>Pins near each other on the screen, drawn as one with their count.</summary>
public sealed record MapCluster<T>(double X, double Y, IReadOnlyList<T> Items);

/// <summary>Puts pins closer than a radius together (a grid of cells of the radius: each pin joins a group of its own or a neighboring cell).</summary>
public static class MapClusters
{
    public static IReadOnlyList<MapCluster<T>> Group<T>(IEnumerable<(T Item, double X, double Y)> pins, double radius)
    {
        var groups = new List<(double SumX, double SumY, List<T> Items, double X, double Y)>();
        var cells = new Dictionary<(long, long), List<int>>();
        (long, long) CellOf(double x, double y) => ((long)Math.Floor(x / radius), (long)Math.Floor(y / radius));
        foreach (var (item, x, y) in pins)
        {
            var (cx, cy) = CellOf(x, y);
            var joined = -1;
            var best = radius * radius;
            for (var dx = -1; dx <= 1 && radius > 0; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    if (!cells.TryGetValue((cx + dx, cy + dy), out var list))
                    {
                        continue;
                    }
                    foreach (var index in list)
                    {
                        var g = groups[index];
                        var distance = ((g.X - x) * (g.X - x)) + ((g.Y - y) * (g.Y - y));
                        if (distance <= best)
                        {
                            best = distance;
                            joined = index;
                        }
                    }
                }
            }
            if (joined < 0)
            {
                groups.Add((x, y, [item], x, y));
                var cell = CellOf(x, y);
                if (!cells.TryGetValue(cell, out var list))
                {
                    cells[cell] = list = [];
                }
                list.Add(groups.Count - 1);
                continue;
            }
            var group = groups[joined];
            group.Items.Add(item);
            // the group stays in the cell it started in; its middle follows its pins
            groups[joined] = (group.SumX + x, group.SumY + y, group.Items, (group.SumX + x) / group.Items.Count, (group.SumY + y) / group.Items.Count);
        }
        return [.. groups.Select(g => new MapCluster<T>(g.X, g.Y, g.Items))];
    }
}
