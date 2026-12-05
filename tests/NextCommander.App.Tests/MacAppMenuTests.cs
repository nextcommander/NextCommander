using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Services;
using NextCommander.Core.Commands;

namespace NextCommander.App.Tests;

/// <summary>The macOS application menu: the program's name and items, not Avalonia's (user's report, 3 December 2026).</summary>
[Collection("Appearance")]
public sealed class MacAppMenuTests
{
    private static List<NativeMenuItem> Items(NativeMenu menu) =>
        [.. menu.Items.OfType<NativeMenuItem>().Where(i => i is not NativeMenuItemSeparator)];

    [AvaloniaFact]
    public async Task The_menu_runs_about_and_settings_once_the_commands_are_connected()
    {
        var menu = MacAppMenu.Build();
        var items = Items(menu);
        Assert.Equal(["About NextCommander", "Internal terminal", "Settings..."], items.Select(i => i.Header));
        Assert.All(menu.Items, i => Assert.False(((NativeMenuItem)i).IsVisible)); // a Lister or editor run alone
        Assert.Equal(new KeyGesture(Key.OemComma, KeyModifiers.Meta), items[2].Gesture);

        var run = new List<string>();
        var commands = new CommandRegistry();
        commands.Register("nc_About", "About", () => run.Add("about"));
        commands.Register("nc_ToggleTerminal", "Terminal", () => run.Add("terminal"));
        commands.Register("nc_Config", "Settings", () => run.Add("settings"));
        MacAppMenu.Connect(commands);
        Assert.All(menu.Items, i => Assert.True(((NativeMenuItem)i).IsVisible));
        foreach (var item in items)
        {
            item.Command!.Execute(null);
        }
        await Task.Delay(50);
        Assert.Equal(["about", "terminal", "settings"], run);
    }

    [AvaloniaFact]
    public void The_systems_items_Avalonia_adds_later_are_named_in_the_programs_language()
    {
        var menu = MacAppMenu.Build();
        // what Avalonia's exporter adds to the application's menu (AvaloniaNativeMenuExporter.PopulateStandardOSXMenuItems)
        foreach (var header in new[] { "Services", "Hide NextCommander", "Hide Others", "Show All", "Quit" })
        {
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(new NativeMenuItem(header));
        }
        Assert.Equal(["About NextCommander", "Internal terminal", "Settings...", "Services", "Hide NextCommander", "Hide Others", "Show All", "Quit NextCommander"],
            Items(menu).Select(i => i.Header));

        try
        {
            UiLocalization.Switch("tr");
            Assert.Equal(["NextCommander hakkında", "Dahili terminal", "Ayarlar...", "Servisler", "NextCommander'ı Gizle", "Diğerlerini Gizle", "Tümünü Göster", "NextCommander'dan Çık"],
                Items(menu).Select(i => i.Header));
        }
        finally
        {
            UiLocalization.Switch("en");
        }
        Assert.Equal("Quit NextCommander", Items(menu)[^1].Header);
    }

    [AvaloniaFact]
    public void The_application_is_named_after_the_program()
    {
        // the title of the menu and the name in Avalonia's "Hide NextCommander"
        Assert.Equal("NextCommander", Avalonia.Application.Current!.Name);
    }
}
