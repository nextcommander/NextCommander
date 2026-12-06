using NextCommander.Core.Imaging;

namespace NextCommander.Core.Tests;

/// <summary>The map of photos' projection, fitting and grouping (user's request, 6 December 2026).</summary>
public sealed class WebMercatorTests
{
    [Fact]
    public void Places_and_pixels_go_both_ways()
    {
        Assert.Equal((256.0, 256.0), WebMercator.ToPixel(new GeoPoint(0, 0), 1));
        var (x, y) = WebMercator.ToPixel(new GeoPoint(41.0082, 28.9784), 12); // Istanbul
        Assert.Equal(2377, (int)(x / WebMercator.TileSize)); // the tile OpenStreetMap has there
        Assert.Equal(1535, (int)(y / WebMercator.TileSize));
        var back = WebMercator.FromPixel(x, y, 12);
        Assert.Equal(41.0082, back.Latitude, 6);
        Assert.Equal(28.9784, back.Longitude, 6);

        // the poles are cut where the square map ends
        Assert.Equal(0, WebMercator.ToPixel(new GeoPoint(89.9, 0), 3).Y, 3);
        Assert.False(new GeoPoint(0, 0).IsValid);
        Assert.False(new GeoPoint(91, 10).IsValid);
        Assert.True(new GeoPoint(-33.86, 151.21).IsValid);
    }

    [Fact]
    public void Fitting_shows_every_place()
    {
        var istanbul = new GeoPoint(41.0082, 28.9784);
        var ankara = new GeoPoint(39.9334, 32.8597);
        var (center, zoom) = WebMercator.Fit([istanbul, ankara], 800, 500);
        Assert.InRange(zoom, 6, 8);
        Assert.InRange(center.Longitude, 28.9784, 32.8597);
        foreach (var place in new[] { istanbul, ankara })
        {
            var (px, py) = WebMercator.ToPixel(place, zoom);
            var (cx, cy) = WebMercator.ToPixel(center, zoom);
            Assert.InRange(px - cx, -400, 400);
            Assert.InRange(py - cy, -250, 250);
        }
        Assert.Equal(15, WebMercator.Fit([istanbul], 800, 500).Zoom); // one place: a street's view
        Assert.Equal(2, WebMercator.Fit([], 800, 500).Zoom);
    }

    [Fact]
    public void Pins_close_together_become_one_group()
    {
        var groups = MapClusters.Group([("a", 100.0, 100.0), ("b", 110.0, 105.0), ("c", 400.0, 100.0), ("d", 125.0, 100.0)], 30);
        Assert.Equal(2, groups.Count);
        var near = groups.Single(g => g.Items.Count == 3);
        Assert.Equal(["a", "b", "d"], near.Items);
        Assert.Equal(335.0 / 3, near.X, 3); // their middle
        Assert.Equal(305.0 / 3, near.Y, 3);
        Assert.Equal(["c"], groups.Single(g => g.Items.Count == 1).Items);
        Assert.Empty(MapClusters.Group(Array.Empty<(string, double, double)>(), 30));
    }
}
