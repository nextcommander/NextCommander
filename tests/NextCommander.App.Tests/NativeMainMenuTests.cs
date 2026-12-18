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

    [AvaloniaFact]
    public async Task The_menu_bar_shows_the_keys_and_hands_a_taken_key_to_the_window()
    {
        // user's request, 16 December 2026: Finder's menus show their keys; a key macOS gives the menu goes to the
        // window, so a text box's or the program's own handling stays as it was
        var (window, vm) = await _fx.OpenAsync();
        window.EnsureMenus();
        var source = window.GetLogicalDescendants().OfType<Menu>().First(m => m.Name == "MainMenu");
        var byKey = false;
        var passed = new List<Avalonia.Input.KeyGesture>();
        var mirror = new NativeMainMenu(source, () => false, () => byKey, g =>
        {
            passed.Add(g);
            return true;
        });
        var edit = Item(mirror.Root, "Edit").Menu!;
        mirror.Update(edit);
        Assert.Equal(Avalonia.Input.KeyGesture.Parse("F5"), Item(edit, "Copy").Gesture);
        Assert.Equal(Avalonia.Input.KeyGesture.Parse("Cmd+C"), Item(edit, "Copy to clipboard").Gesture); // Ctrl shown as Cmd

        // the cursor on "..": Copy greyed while the menu is open, enabled once it closed (macOS takes a disabled
        // item's key and does nothing: F5 or a text box's Cmd+C would be lost)
        Assert.True(vm.ActivePanel.CursorItem?.IsParent);
        Assert.False(Item(edit, "Copy").IsEnabled);
        NativeMainMenu.Closed(edit);
        Assert.True(Item(edit, "Copy").IsEnabled);
        Assert.True(Item(edit, "Copy to clipboard").IsEnabled);

        var before = vm.VerticalPanels;
        var show = Item(mirror.Root, "Show").Menu!;
        mirror.Update(show);
        var panels = Item(show, "Panels").Menu!;
        mirror.Update(panels);
        var vertical = Item(panels, "Vertical arrangement");
        vertical.Gesture = Avalonia.Input.KeyGesture.Parse("Cmd+F12"); // a key of its own for the test

        byKey = true; // macOS gave the menu the key: handed on, the command not run here
        mirror.Activate(vertical);
        await UiFixture.SettleAsync(4);
        Assert.Equal([Avalonia.Input.KeyGesture.Parse("Cmd+F12")], passed);
        Assert.Equal(before, vm.VerticalPanels);

        byKey = false; // chosen with the mouse: run
        mirror.Activate(vertical);
        await UiFixture.SettleAsync(4);
        Assert.NotEqual(before, vm.VerticalPanels);
        mirror.Activate(vertical); // back
        await UiFixture.SettleAsync(4);
        Assert.Single(passed);
    }

    [AvaloniaTheory]
    [InlineData("F5", "F5")]
    [InlineData("Alt+F1", "Alt+F1")]
    [InlineData("Delete", "Delete")]
    [InlineData("Ctrl+L", "Cmd+L")]
    [InlineData("Ctrl+Shift+Enter", "Cmd+Shift+Enter")]
    [InlineData("Cmd+Ctrl+F", "Cmd+Ctrl+F")]
    [InlineData("Alt+Q", null)] // "@" on a Turkish keyboard
    [InlineData("Space", null)]
    [InlineData("Shift+A", null)]
    [InlineData("Alt+Enter", null)]
    [InlineData("Tab", null)]
    [InlineData("Ctrl+Q", null)] // the application menu's Quit keeps Cmd+Q
    [InlineData("Ctrl+H", null)] // Hide NextCommander
    [InlineData("Ctrl+Alt+H", null)] // Hide Others
    [InlineData("Ctrl+OemComma", null)] // Settings...
    [InlineData("Ctrl+Shift+Q", "Cmd+Shift+Q")]
    public void Only_keys_that_type_no_text_go_into_the_menu_bar(string gesture, string? expected) =>
        Assert.Equal(expected is null ? null : Avalonia.Input.KeyGesture.Parse(expected),
            MacMenuKeys.Shown(Avalonia.Input.KeyGesture.Parse(gesture)));

    [AvaloniaFact]
    public async Task A_key_handed_on_reaches_the_focused_control()
    {
        var (window, _) = await _fx.OpenAsync();
        var box = new TextBox();
        window.RootDock.Children.Add(box);
        box.Focus();
        await UiFixture.SettleAsync(2);
        var seen = new List<Avalonia.Input.KeyEventArgs>();
        box.AddHandler(Avalonia.Input.InputElement.KeyDownEvent, (_, e) => seen.Add(e),
            Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        window.Activate();
        Assert.True(MacMenuKeys.PassOn(Avalonia.Input.KeyGesture.Parse("Cmd+F12"), window));
        Assert.Contains(seen, e => e.Key == Avalonia.Input.Key.F12 && e.KeyModifiers == Avalonia.Input.KeyModifiers.Meta);
        window.RootDock.Children.Remove(box);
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
