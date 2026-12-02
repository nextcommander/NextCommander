using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The path row of the user's template (2 December 2026): the favorite star, "\", "..", the Locations list (favorites,
/// recent, frequent) and the disk chip of the status line.
/// </summary>
[Collection("Appearance")]
public sealed class PathLocationsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static FilePanelView View(MainWindow w, PanelViewModel panel) =>
        w.GetVisualDescendants().OfType<FilePanelView>().Single(v => ReferenceEquals(v.DataContext, panel));

    [AvaloniaFact]
    public async Task The_star_adds_the_folder_to_the_favorites_and_takes_it_out()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await SettleAsync(2);
        var left = View(w, vm.Left);
        Assert.DoesNotContain("on", left.FavoriteButton.Classes);
        Assert.Equal("Add this folder to favorites", ToolTip.GetTip(left.FavoriteButton));

        left.FavoriteButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var entry = Assert.Single(vm.Settings.Hotlist);
        Assert.Equal(("sub", _fx.L("sub")), (entry.Name, entry.Path));
        Assert.Contains("on", left.FavoriteButton.Classes);
        Assert.True(vm.IsFavorite(VfsPath.Local(_fx.L("sub") + Path.DirectorySeparatorChar)));

        // another folder: an empty star; back: filled again
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        await SettleAsync();
        Assert.DoesNotContain("on", left.FavoriteButton.Classes);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await SettleAsync();
        Assert.Contains("on", left.FavoriteButton.Classes);

        left.FavoriteButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(vm.Settings.Hotlist);
        Assert.DoesNotContain("on", left.FavoriteButton.Classes);
    }

    [AvaloniaFact]
    public async Task Locations_list_the_favorites_recent_and_frequent_folders()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.Hotlist.Add(new Core.Config.HotlistEntry { Name = "&Right side", Path = _fx.R() });
        vm.Settings.Hotlist.Add(new Core.Config.HotlistEntry { Name = "Tools", Path = "nc_Config" }); // a command: not a folder
        vm.Settings.HistoryThinning = false; // the folders are only passed through here
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        await SettleAsync(2);
        var left = View(w, vm.Left);

        left.LocationsButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(2);
        Assert.True(left.IsLocationsOpen);
        Assert.Equal(LocationsTab.Favorites, left.LocationsTabShown);
        Assert.Equal([_fx.R()], left.LocationEntries);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "path-locations.png"));
        }

        // Tab: the recent folders (not the one shown); the filter narrows them; Enter opens the chosen one
        left.LocationsFilter.Focus();
        w.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        await SettleAsync();
        Assert.Equal(LocationsTab.Recent, left.LocationsTabShown);
        Assert.Contains(_fx.L("sub"), left.LocationEntries);
        Assert.DoesNotContain(_fx.L(), left.LocationEntries);
        left.LocationsFilter.Text = "sub";
        await SettleAsync();
        Assert.All(left.LocationEntries, p => Assert.Contains("sub", p, StringComparison.OrdinalIgnoreCase));
        w.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await WaitUntilAsync(() => vm.Left.CurrentPath?.Path == _fx.L("sub"));
        Assert.False(left.IsLocationsOpen);

        // the frequent folders: visited ones, with their score
        left.OpenLocations(LocationsTab.Frequent);
        await SettleAsync();
        Assert.Contains(_fx.L("sub"), left.LocationEntries);
        w.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await SettleAsync();
        Assert.False(left.IsLocationsOpen);
    }

    [AvaloniaFact]
    public async Task The_locations_button_stands_under_the_new_tab_button()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.AlwaysShowTabs = true;
        vm.LeftSide.RefreshTabStrip();
        await SettleAsync(3);
        var left = View(w, vm.Left);
        var plus = w.GetVisualDescendants().OfType<Button>().First(b => b.Name == "NewTabButton" && b.IsEffectivelyVisible
            && ReferenceEquals(b.FindAncestorOfType<FilePanelView>(), left));
        double Center(Button b) => b.PointToScreen(new Avalonia.Point(b.Bounds.Width / 2, 0)).X;
        Assert.True(Math.Abs(Center(plus) - Center(left.LocationsButton)) < 0.6, $"+ at {Center(plus)}, Locations at {Center(left.LocationsButton)}");
    }

    [AvaloniaFact]
    public async Task The_disk_chip_opens_the_drive_list()
    {
        var (w, vm) = await _fx.OpenAsync();
        await SettleAsync(2);
        var left = View(w, vm.Left);
        Assert.True(vm.Left.HasSpace);
        Assert.True(left.DiskChip.IsVisible);
        Assert.Contains("% full", vm.Left.SpaceTipText, StringComparison.Ordinal);
        Assert.EndsWith(" free", vm.Left.FreeChipText, StringComparison.Ordinal);

        left.DiskChip.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync(2);
        Assert.True(left.IsDriveBoxOpen);
        Assert.NotEmpty(left.DriveBoxEntries);
        left.DiskChip.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.False(left.IsDriveBoxOpen);
    }

    [Fact]
    public void Times_of_the_recent_folders_read_naturally()
    {
        var now = new DateTime(2026, 12, 2, 15, 0, 0);
        Assert.Equal("Just now", MainWindowViewModel.Ago(now.AddSeconds(-20), now));
        Assert.Equal("5 min ago", MainWindowViewModel.Ago(now.AddMinutes(-5), now));
        Assert.Equal("3 h ago", MainWindowViewModel.Ago(now.AddHours(-3), now));
        Assert.Equal("Yesterday", MainWindowViewModel.Ago(now.AddDays(-1), now));
        Assert.Equal("4 days ago", MainWindowViewModel.Ago(now.AddDays(-4), now));
    }
}
