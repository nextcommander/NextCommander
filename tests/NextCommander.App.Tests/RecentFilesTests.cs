using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Files > Recent files (user's request, 12 December 2026) and the panel tools' title line as high as the tab strip.</summary>
public sealed class RecentFilesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        PanelViewModel.LaunchOverride = null;
        _fx.Dispose();
    }

    private static List<string> Headers(MenuItem menu) =>
        [.. menu.Items.Select(i => i is MenuItem m ? m.Header as string ?? string.Empty : "-")];

    [AvaloniaFact]
    public async Task Opened_files_are_listed_the_latest_first_opened_again_and_cleared()
    {
        var started = new List<string>();
        PanelViewModel.LaunchOverride = started.Add;
        var (w, vm) = await _fx.OpenAsync();
        var folder = VfsPath.Local(_fx.L());

        w.FillRecentFilesMenu();
        Assert.Equal(["Clear", "Show in the panel", "-", "No recent files"], Headers(w.Menus.RecentFilesMenu));
        Assert.False(((MenuItem)w.Menus.RecentFilesMenu.Items[0]!).IsEnabled);

        foreach (var name in new[] { "a.txt", "b.log", "a.txt" })
        {
            await vm.Left.NavigateAsync(folder, name);
            await vm.Left.OpenCursorAsync();
        }
        Assert.Equal([_fx.L("a.txt"), _fx.L("b.log"), _fx.L("a.txt")], started);
        Assert.Equal([VfsPath.Local(_fx.L("a.txt")), VfsPath.Local(_fx.L("b.log"))], vm.RecentFiles); // once each, the latest first

        w.FillRecentFilesMenu();
        Assert.Equal(["Clear", "Show in the panel", "-", "a.txt", "b.log"], Headers(w.Menus.RecentFilesMenu));
        Assert.True(((MenuItem)w.Menus.RecentFilesMenu.Items[0]!).IsEnabled);

        // opened again from the list, also from another folder; the file comes first
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await vm.ExecuteAsync("nc_OpenRecentFile 2");
        Assert.Equal(_fx.L("b.log"), started[^1]);
        Assert.Equal(VfsPath.Local(_fx.L("sub")), vm.Left.CurrentPath);
        Assert.Equal(VfsPath.Local(_fx.L("b.log")), vm.RecentFiles[0]);

        // a file that is gone is said and leaves the list
        File.Delete(_fx.L("a.txt"));
        await vm.ExecuteAsync("nc_OpenRecentFile 2");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("a.txt is no longer there", StringComparison.Ordinal));
        Assert.Equal([VfsPath.Local(_fx.L("b.log"))], vm.RecentFiles);

        // the length is a setting; Clear empties the list
        vm.Settings.RecentFilesLength = 1;
        await vm.Left.NavigateAsync(folder, "file2.txt");
        await vm.Left.OpenCursorAsync();
        Assert.Equal([VfsPath.Local(_fx.L("file2.txt"))], vm.RecentFiles);
        await vm.ExecuteAsync("nc_ClearRecentFiles");
        Assert.Empty(vm.RecentFiles);
        Assert.Empty(vm.Settings.RecentFiles);
    }

    [AvaloniaFact]
    public async Task A_panel_tools_title_line_is_as_high_as_the_tab_strip()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_NewTab");
        await vm.ExecuteAsync("nc_DiskUsage");
        await UiFixture.SettleAsync(6);
        var host = w.DiskUsageHost.IsVisible ? w.DiskUsageHost : w.PanelToolHost;
        var header = ((DockPanel)host.Child!).Children.OfType<Border>().First();
        var tabs = Math.Max(w.LeftSideView.TabStripHost.Bounds.Height, w.RightSideView.TabStripHost.Bounds.Height);
        Assert.True(tabs > 20);
        Assert.Equal(tabs, header.Bounds.Height, 1);
        var buttons = ((DockPanel)header.Child!).Children.OfType<Button>().ToList();
        Assert.Equal(2, buttons.Count);
        Assert.All(buttons, b => Assert.Equal(tabs, b.Bounds.Height, 1));
    }
}
