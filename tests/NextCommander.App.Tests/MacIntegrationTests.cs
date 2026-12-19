using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>The Dock's and the menu bar's menu (user's request, 20 December 2026).</summary>
public sealed class MacIntegrationTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        ViewModels.PanelViewModel.LaunchOverride = null;
        _fx.Dispose();
    }

    private static List<string> Headers(NativeMenu menu) =>
        [.. menu.Items.Select(i => i is NativeMenuItem item ? item.Header ?? string.Empty : "-")];

    [AvaloniaFact]
    public async Task The_quick_menu_lists_favorites_and_recent_files_and_opens_them()
    {
        var started = new List<string>();
        ViewModels.PanelViewModel.LaunchOverride = started.Add;
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.Hotlist.Clear();
        vm.Settings.Hotlist.Add(new Core.Config.HotlistEntry { Name = "Sub", Path = _fx.L("sub") });
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.Left.OpenCursorAsync();

        var dock = new NativeMenu();
        w.FillQuickMenu(dock, menuBar: false);
        Assert.Equal(["Favorites", "Sub", "-", "Recent files", "a.txt", "-", "Quick open..."], Headers(dock));
        var bar = new NativeMenu();
        w.FillQuickMenu(bar, menuBar: true);
        Assert.Equal("Show NextCommander", Headers(bar)[0]);
        Assert.Equal("Quit NextCommander", Headers(bar)[^1]);

        // a favorite opens in the active panel, a recent file as Enter opens it
        ((NativeMenuItem)dock.Items[1]).Command!.Execute(null);
        await UiFixture.WaitUntilAsync(() => vm.ActivePanel.CurrentPath == VfsPath.Local(_fx.L("sub")));
        Assert.Equal(VfsPath.Local(_fx.L("sub")), vm.ActivePanel.CurrentPath);
        ((NativeMenuItem)dock.Items[4]).Command!.Execute(null);
        await UiFixture.WaitUntilAsync(() => started.Count == 2);
        Assert.Equal([_fx.L("a.txt"), _fx.L("a.txt")], started);
    }
}
