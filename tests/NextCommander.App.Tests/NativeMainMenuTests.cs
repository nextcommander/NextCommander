using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NextCommander.App.Services;
using NextCommander.Core.Localization;

namespace NextCommander.App.Tests;

/// <summary>The main menu in the macOS menu bar: a native menu made from the window's menu, which stays the source.</summary>
[Collection("Appearance")]
public sealed class NativeMainMenuTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        Localizer.Current = null;
        _fx.Dispose();
    }

    private static NativeMenuItem Item(NativeMenu menu, string header) =>
        menu.Items.OfType<NativeMenuItem>().FirstOrDefault(i => i.Header == header)
        ?? throw new Xunit.Sdk.XunitException($"No \"{header}\" in: {string.Join(", ", menu.Items.OfType<NativeMenuItem>().Select(i => i.Header))}");

    [AvaloniaFact]
    public async Task Switching_the_setting_keeps_the_same_menu_and_only_empties_it()
    {
        // Avalonia's macOS exporter refuses another menu for a window once it has one ("The menu being updated
        // does not match"): switching the setting while running crashed the program (11 December 2026)
        var (window, _) = await _fx.OpenAsync();
        window.EnsureMenus();
        var source = window.GetLogicalDescendants().OfType<Menu>().First(m => m.Name == "MainMenu");
        var mirror = new NativeMainMenu(source, () => true);
        var root = mirror.Root;
        Assert.True(mirror.Shown);

        mirror.Shown = false;
        Assert.Same(root, mirror.Root);
        Assert.Empty(root.Items);

        mirror.Shown = true;
        Assert.Same(root, mirror.Root);
        Assert.Equal(10, root.Items.Count);
        var files = Item(root, "Files");
        Assert.Same(source.Items.OfType<MenuItem>().First(), mirror.SourceOf(files));
        mirror.Update(files.Menu!);
        Assert.NotEmpty(files.Menu!.Items);
    }

    [AvaloniaFact]
    public async Task The_menu_bar_mirrors_the_main_menu_and_runs_its_commands()
    {
        var (window, vm) = await _fx.OpenAsync();
        window.EnsureMenus();
        var source = window.GetLogicalDescendants().OfType<Menu>().First(m => m.Name == "MainMenu");
        var mirror = new NativeMainMenu(source, () => true);

        // the top menus in the window's order, without access keys
        Assert.Equal(["Files", "Edit", "Mark", "Commands", "Connection", "Show", "Configuration", "Tools", "Start", "Help"],
            mirror.Root.Items.OfType<NativeMenuItem>().Select(i => i.Header));

        // Show > Panels > Vertical arrangement: a check mark from the source, choosing it runs the command
        var show = Item(mirror.Root, "Show").Menu!;
        mirror.Update(show);
        var panels = Item(show, "Panels").Menu!;
        mirror.Update(panels);
        var vertical = Item(panels, "Vertical arrangement");
        Assert.Equal(MenuItemToggleType.CheckBox, vertical.ToggleType);
        var before = vm.VerticalPanels;
        Assert.Equal(before, vertical.IsChecked);
        mirror.Activate(vertical);
        await UiFixture.SettleAsync(4);
        Assert.NotEqual(before, vm.VerticalPanels);
        mirror.Update(panels);
        Assert.Equal(vm.VerticalPanels, Item(panels, "Vertical arrangement").IsChecked);
        mirror.Activate(Item(panels, "Vertical arrangement")); // back
        await UiFixture.SettleAsync(4);

        // a menu filled when it opens: Show > Group by
        var groupBy = Item(show, "Group by").Menu!;
        mirror.Update(groupBy);
        Assert.Equal(MenuItemToggleType.Radio, Item(groupBy, "No groups").ToggleType);

        // the icons drawn as pictures; separators kept between groups, never first or doubled
        var files = Item(mirror.Root, "Files").Menu!;
        mirror.Update(files);
        Assert.Contains(files.Items.OfType<NativeMenuItem>(), i => i.Icon is not null);
        Assert.IsNotType<NativeMenuItemSeparator>(files.Items[0]);
        Assert.DoesNotContain(files.Items.Zip(files.Items.Skip(1)), p => p.First is NativeMenuItemSeparator && p.Second is NativeMenuItemSeparator);

        // no icons when the setting is off
        var plain = new NativeMainMenu(source, () => false);
        var plainFiles = Item(plain.Root, "Files").Menu!;
        plain.Update(plainFiles);
        Assert.All(plainFiles.Items.OfType<NativeMenuItem>(), i => Assert.Null(i.Icon));
    }

    [AvaloniaFact]
    public async Task The_menu_bar_is_translated()
    {
        var (window, _) = await _fx.OpenAsync();
        window.EnsureMenus();
        var source = window.GetLogicalDescendants().OfType<Menu>().First(m => m.Name == "MainMenu");
        UiLocalization.Install();
        Localizer.Current = UiLocalization.Read("tr")!;
        var mirror = new NativeMainMenu(source, () => false);
        var headers = mirror.Root.Items.OfType<NativeMenuItem>().Select(i => i.Header).ToList();
        Assert.Contains("Dosya", headers);
        Assert.DoesNotContain(headers, h => h!.Contains('_'));
    }

    [AvaloniaFact]
    public void Icons_are_cut_to_what_they_draw()
    {
        // macOS shows the picture at a fixed height: the empty edges of the 16-pixel box are cut off, the picture square
        foreach (var key in new[] { "nc_Copy", "nc_Properties", "nc_SrcByName" })
        {
            var picture = NativeMainMenu.Draw(MenuIcons.Create(key)!);
            Assert.Equal(picture.PixelSize.Width, picture.PixelSize.Height);
            Assert.InRange(picture.PixelSize.Width, 16, 63);
        }
    }

    [AvaloniaTheory]
    [InlineData("_Files", "Files")]
    [InlineData("Co_nnection", "Connection")]
    [InlineData("视图(_V)", "视图")]
    [InlineData("a__b", "a_b")]
    [InlineData("Plain", "Plain")]
    public void Access_keys_are_left_out(string text, string expected) =>
        Assert.Equal(expected, NativeMainMenu.WithoutAccessKeys(text));
}
