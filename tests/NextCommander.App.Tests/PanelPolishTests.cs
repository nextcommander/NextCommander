using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.Views;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The column headers have no context menu; the inactive panel keeps a faded cursor; the hotlist menu's look; the new tab button.</summary>
public sealed class PanelPolishTests
{
    [AvaloniaFact]
    public async Task The_inactive_panel_keeps_a_faded_cursor()
    {
        using var fx = new UiFixture();
        var (w, vm) = await fx.OpenAsync();
        vm.ActivateSide(vm.LeftSide);
        await SettleAsync(3);
        var right = w.RightPanel.GetVisualDescendants().OfType<Controls.DetailListControl>().First(l => l.IsEffectivelyVisible);
        Assert.False(right.IsActivePanel);
        Assert.NotNull(right.CursorItem);
        Assert.True(w.TryFindResource("NcMwCursorInactiveBrush", w.ActualThemeVariant, out var resource), "no NcMwCursorInactiveBrush");
        Assert.NotNull(resource);
        var fill = Assert.IsAssignableFrom<ISolidColorBrush>(resource);
        Assert.True(fill.Color.A > 0);
        Point Edge(Rect row) => right.TranslatePoint(new Point(right.Bounds.Width - 2, row.Center.Y), w)!.Value;
        var cursorRow = right.RowRect(right.CursorItem!)!.Value;
        var below = new Point(right.Bounds.Width - 2, right.Bounds.Height - 4);
        Assert.NotEqual(ConfigViewModeTests.PixelAt(w, right.TranslatePoint(below, w)!.Value), ConfigViewModeTests.PixelAt(w, Edge(cursorRow)));
        vm.Dispose();
    }

    [AvaloniaFact]
    public async Task The_hotlist_menu_is_drawn_like_the_drive_list()
    {
        using var fx = new UiFixture();
        var (w, vm) = await fx.OpenAsync();
        vm.Settings.Hotlist.Add(new Core.Config.HotlistEntry { Name = "Project", Path = fx.L() });
        await vm.ExecuteAsync("nc_DirectoryHotlist");
        await SettleAsync(3);
        var menu = w.HotlistMenu!;
        Assert.True(menu.IsOpen);
        Assert.Contains("mwmenu", menu.FlyoutPresenterClasses);
        Assert.All(menu.Items.OfType<MenuItem>(), item => Assert.NotNull(item.Icon)); // icons in every menu
        menu.Hide();
        vm.Dispose();
    }
}
