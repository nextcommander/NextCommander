using Avalonia.Headless.XUnit;
using NextCommander.App.Controls;
using NextCommander.App.Services;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Editing the macOS sidebar as in Finder and Send with AirDrop (user's request, 20 December 2026).</summary>
[Collection("Appearance")]
public sealed class MacSidebarEditTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MacLook.Set(null);
        MacSidebar.AirDropOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task Items_are_left_out_favorites_are_put_in_order_and_drops_are_told_apart()
    {
        Directory.CreateDirectory(_fx.L("side", "Alpha"));
        Directory.CreateDirectory(_fx.L("side", "Beta"));
        File.WriteAllText(_fx.L("side", "a.txt"), "hello");
        MacLook.Set(true);
        MacSidebar.AirDropOverride = () => Task.CompletedTask;
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("side")));
        await SettleAsync();
        var sidebar = w.MacSidebar!;

        // the network is left out at first, as in Finder; the settings' switch shows it
        Assert.DoesNotContain("Network", sidebar.RowTexts);
        Assert.Contains("Trash", sidebar.RowTexts);
        Assert.Contains("AirDrop", sidebar.RowTexts);
        MacSidebarItems.Set(vm.Settings, MacSidebarItems.Network, true);
        sidebar.Rebuild();
        Assert.Contains("Network", sidebar.RowTexts);

        // Remove from Sidebar leaves an item out
        Assert.Contains("Remove from Sidebar", sidebar.MenuTexts("Trash"));
        sidebar.RemoveRow(sidebar.InfoOf("Trash")!);
        await SettleAsync();
        Assert.DoesNotContain("Trash", sidebar.RowTexts);
        Assert.Contains(MacSidebarItems.Trash, vm.Settings.MacSidebarHidden);

        // favorites added, put in order by a drag, removed
        vm.AddFavorite(VfsPath.Local(_fx.L("side", "Alpha")));
        vm.AddFavorite(VfsPath.Local(_fx.L("side", "Beta")));
        await SettleAsync();
        var rows = sidebar.RowTexts.ToList();
        Assert.True(rows.IndexOf("Alpha") < rows.IndexOf("Beta"));
        sidebar.MoveFavoriteTo(sidebar.InfoOf("Beta")!.Favorite!, sidebar.InfoOf("Alpha")!.Favorite);
        await SettleAsync();
        rows = sidebar.RowTexts.ToList();
        Assert.True(rows.IndexOf("Beta") < rows.IndexOf("Alpha"));
        Assert.Equal(["Open in New Tab", "Remove from Sidebar", "Sidebar Settings..."], sidebar.MenuTexts("Alpha"));

        // drops: into a favorite's middle, a new favorite at its edge (folders only), AirDrop, nothing on the trash's place
        await SettleAsync();
        Assert.Equal(MacSidebar.DropKind.CopyInto, sidebar.DropKindAt("Alpha", 0.5, allFolders: true));
        Assert.Equal(MacSidebar.DropKind.AddFavorite, sidebar.DropKindAt("Alpha", 0.1, allFolders: true));
        Assert.Equal(MacSidebar.DropKind.CopyInto, sidebar.DropKindAt("Alpha", 0.1, allFolders: false));
        Assert.Equal(MacSidebar.DropKind.AirDrop, sidebar.DropKindAt("AirDrop", 0.5, allFolders: false));
        Assert.Equal(MacSidebar.DropKind.None, sidebar.DropKindAt("AirDrop", 0.5, allFolders: false, anyLocal: false));
        Assert.Equal(MacSidebar.DropKind.None, sidebar.DropKindAt("Network", 0.5, allFolders: true));

        sidebar.RemoveRow(sidebar.InfoOf("Alpha")!);
        await SettleAsync();
        Assert.DoesNotContain("Alpha", sidebar.RowTexts);
        Assert.DoesNotContain(vm.Settings.Hotlist, h => h.Path.EndsWith("Alpha", StringComparison.Ordinal));
        // adding a favorite again moves it instead of adding it twice
        vm.AddFavorite(VfsPath.Local(_fx.L("side", "Beta")));
        Assert.Single(vm.Settings.Hotlist, h => h.Path.EndsWith("Beta", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Send_with_AirDrop_takes_the_selected_local_files()
    {
        Directory.CreateDirectory(_fx.L("air"));
        File.WriteAllText(_fx.L("air", "a.txt"), "hello");
        MacLook.Set(true);
        MacSidebar.AirDropOverride = () => Task.CompletedTask;
        var (w, vm) = await _fx.OpenAsync();
        IReadOnlyList<string>? sent = null;
        vm.AirDropOverride = paths =>
        {
            sent = paths;
            return true;
        };
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("air")));
        await SettleAsync();
        vm.Left.CursorItem = vm.Left.Items.Single(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_AirDrop");
        Assert.Equal([_fx.L("air", "a.txt")], sent);
        Assert.Contains("Send the selected files", w.MacSidebar!.MenuTexts("AirDrop"));
    }
}
