using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>nc_Share (macOS, user's request, 19 December 2026): the system's share menu for the selected local files.</summary>
public sealed class ShareMenuTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_selected_local_files_go_to_the_systems_share_menu()
    {
        var (_, vm) = await _fx.OpenAsync();
        var shared = new List<IReadOnlyList<string>>();
        vm.ShowSharePicker = paths =>
        {
            shared.Add(paths);
            return true;
        };
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        vm.Left.MarkNames(["a.txt", "b.log"]);

        await vm.ExecuteAsync("nc_Share");

        if (!MainWindowViewModel.ShareAvailable)
        {
            Assert.Empty(shared); // no share menu on this system: the command does nothing (its items are hidden)
            return;
        }
        Assert.Equal([_fx.L("a.txt"), _fx.L("b.log")], shared.Single().Order(StringComparer.Ordinal));
        Assert.Empty(_fx.Dialogs.Messages);

        // the system refusing the menu is said
        vm.ShowSharePicker = _ => false;
        await vm.ExecuteAsync("nc_Share");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("could not be shown", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task The_share_submenu_lists_the_systems_services_then_more()
    {
        // user's request, 19 December 2026: Finder's Share submenu in place of a picker opened from the menu
        var (window, vm) = await _fx.OpenAsync();
        var asked = new List<IReadOnlyList<string>>();
        var sharedWith = new List<string>();
        vm.ShareTargetsOf = paths =>
        {
            asked.Add(paths);
            return
            [
                new ShareTarget("AirDrop", null, () => { sharedWith.Add("AirDrop"); return true; }),
                new ShareTarget("Mail", null, () => false),
            ];
        };
        vm.ShowSharePicker = _ => true;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        vm.Left.MarkNames(["a.txt"]);

        var menu = new MenuItem();
        Services.ShareMenu.Fill(menu.Items, vm, vm.Left);
        Assert.Equal(["AirDrop", "Mail", "More..."], menu.Items.OfType<MenuItem>().Select(i => (string)i.Header!));
        Assert.IsType<Separator>(menu.Items[2]);
        Assert.Equal([_fx.L("a.txt")], asked.Single());
        Assert.All(menu.Items.OfType<MenuItem>().Take(2), i => Assert.Contains("noloc", i.Classes)); // the system's names

        Click(menu.Items.OfType<MenuItem>().First());
        await UiFixture.SettleAsync(2);
        Assert.Equal(["AirDrop"], sharedWith);
        Assert.Empty(_fx.Dialogs.Messages);

        Click(menu.Items.OfType<MenuItem>().ElementAt(1)); // Mail refusing them is said
        await UiFixture.SettleAsync(2);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Mail could not share", StringComparison.Ordinal));

        // nothing of this computer selected: only More...
        vm.Left.MarkNames([]);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "..");
        Services.ShareMenu.Fill(menu.Items, vm, vm.Left);
        Assert.Equal(["More..."], menu.Items.OfType<MenuItem>().Select(i => (string)i.Header!));

        // Files > Share is a submenu on macOS
        window.EnsureMenus();
        Assert.Equal(MainWindowViewModel.ShareAvailable, window.Menus.ShareMenu.IsVisible);
    }

    private static void Click(MenuItem item) => item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
}
