using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.Services;
using NextCommander.App.Views;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Customize toolbar of the macOS look (user's request, 20 December 2026).</summary>
[Collection("Appearance")]
public sealed class MacToolbarCustomizeTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MainWindow.CustomizeToolbarOpened = null;
        MacLook.Set(null);
        _fx.Dispose();
    }

    private static Point Center(Window window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    private static async Task DragAsync(Window window, Control from, Point to)
    {
        var start = Center(window, from);
        window.MouseDown(start, MouseButton.Left);
        window.MouseMove(start + new Point(12, 0));
        window.MouseMove(to);
        window.MouseUp(to, MouseButton.Left);
        await SettleAsync();
    }

    private static Border Chip(IEnumerable<Border> chips, string id) => chips.First(c => c.Tag is (string tag, int) && tag == id);

    [AvaloniaFact]
    public async Task Items_are_dragged_into_and_out_of_the_bar_and_the_toolbar_follows()
    {
        MacLook.Set(true);
        var (w, vm) = await _fx.OpenAsync();
        Assert.Equal(MacToolbarLayout.Default, w.MacToolbar!.Items);

        MacToolbarCustomizeWindow? window = null;
        MainWindow.CustomizeToolbarOpened = opened => window = opened;
        _ = vm.ExecuteAsync("nc_CustomizeToolbar");
        await WaitUntilAsync(() => window is { IsVisible: true });
        await SettleAsync(4);
        var customize = window!;

        // Share dragged in before the first item
        await DragAsync(customize, Chip(customize.PaletteChips, "nc_Share"), Center(customize, customize.BarChips[0]) - new Point(20, 0));
        Assert.Equal("nc_Share", customize.Items[0]);
        Assert.Equal("nc_Share", vm.Settings.MacToolbarItems[0]);
        Assert.Equal("nc_Share", w.MacToolbar!.Items[0]); // the bar made again at once
        Assert.DoesNotContain(customize.PaletteChips, c => c.Tag is ("nc_Share", _));

        // Delete dragged out of the bar: gone, and back in the list below
        var delete = Chip(customize.BarChips, "nc_Delete");
        await DragAsync(customize, delete, Center(customize, customize.PaletteChips[0]));
        Assert.DoesNotContain("nc_Delete", customize.Items);
        Assert.DoesNotContain("nc_Delete", w.MacToolbar!.Items);
        Assert.Contains(customize.PaletteChips, c => c.Tag is ("nc_Delete", _));

        // a click and Delete removes, Enter adds the chosen item at the end
        var palette = Chip(customize.BarChips, MacToolbarLayout.Search);
        customize.MouseDown(Center(customize, palette), MouseButton.Left);
        customize.MouseUp(Center(customize, palette), MouseButton.Left);
        customize.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await SettleAsync();
        Assert.DoesNotContain(MacToolbarLayout.Search, customize.Items);
        var clean = Chip(customize.PaletteChips, "nc_DiskCleanup");
        customize.MouseDown(Center(customize, clean), MouseButton.Left);
        customize.MouseUp(Center(customize, clean), MouseButton.Left);
        customize.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await SettleAsync();
        Assert.Equal("nc_DiskCleanup", customize.Items[^1]);
        Assert.Equal("nc_DiskCleanup", w.MacToolbar!.Items[^1]);

        // icon only: the bar without names, lower
        customize.GetVisualDescendants().OfType<ComboBox>().Single().SelectedIndex = 1;
        await SettleAsync();
        Assert.False(vm.Settings.MacToolbarKeys);
        Assert.False(w.MacToolbar!.ShowsKeys);
        Assert.Equal(MacToolbar.BarHeight, w.MacToolbar.Height);

        // the default set: nothing kept
        customize.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Default set")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await SettleAsync();
        Assert.Empty(vm.Settings.MacToolbarItems);
        Assert.Equal(MacToolbarLayout.Default, w.MacToolbar!.Items);
        customize.Close();
    }

    [AvaloniaFact]
    public async Task The_bar_takes_new_commands_and_its_menu_switches_the_look()
    {
        MacLook.Set(true);
        var (w, vm) = await _fx.OpenAsync();
        vm.SetMacToolbar(["nc_QuickOpen", "nc_ClipboardHistory", MacToolbarLayout.Space, "nc_ToggleTerminal", MacToolbarLayout.Search], iconAndText: true);
        await SettleAsync();
        var bar = w.MacToolbar!;
        Assert.Equal(["nc_QuickOpen", "nc_ClipboardHistory", MacToolbarLayout.Space, "nc_ToggleTerminal", MacToolbarLayout.Search], bar.Items);
        Assert.Contains("⌃⇧O Quick open", bar.KeyTexts);
        Assert.Contains(bar.KeyTexts, t => t.EndsWith(" Terminal", StringComparison.Ordinal));
        Assert.DoesNotContain(bar.KeyTexts, t => t.EndsWith(" Copy", StringComparison.Ordinal));
        Assert.False(bar.ShowsAssistant && bar.Items.Contains("nc_ToggleAssistant"));

        var menu = bar.BarMenu();
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Customize toolbar...", "Icon and text", "Icon only"], items.Select(i => i.Header as string));
        Assert.True(items[1].IsChecked);
        items[2].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.False(w.MacToolbar!.ShowsKeys);
        Assert.Equal(bar.Items, w.MacToolbar.Items);
    }
}
