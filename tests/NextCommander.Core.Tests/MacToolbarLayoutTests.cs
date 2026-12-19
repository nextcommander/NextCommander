using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The macOS look's toolbar items (user's request, 20 December 2026).</summary>
public sealed class MacToolbarLayoutTests
{
    [Fact]
    public void Unknown_and_repeated_items_are_dropped_and_the_default_set_is_kept_as_none()
    {
        var settings = new AppSettings();
        Assert.Equal(MacToolbarLayout.Default, MacToolbarLayout.Of(settings));

        MacToolbarLayout.Set(settings, ["nc_Share", "nc_Bogus", "nc_Share", MacToolbarLayout.Space, MacToolbarLayout.Space, MacToolbarLayout.Search]);
        Assert.Equal(["nc_Share", MacToolbarLayout.Space, MacToolbarLayout.Space, MacToolbarLayout.Search], settings.MacToolbarItems);
        Assert.Equal(settings.MacToolbarItems, MacToolbarLayout.Of(settings));

        var available = MacToolbarLayout.Available(settings.MacToolbarItems);
        Assert.DoesNotContain("nc_Share", available);
        Assert.Contains(MacToolbarLayout.Space, available);
        Assert.Contains(MacToolbarLayout.Views, available);

        MacToolbarLayout.Set(settings, MacToolbarLayout.Default);
        Assert.Empty(settings.MacToolbarItems);
        Assert.All(MacToolbarLayout.Default, i => Assert.Contains(i, MacToolbarLayout.All));
    }
}
