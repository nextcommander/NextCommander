using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>The file list menu's order and its bold default item (user's requests, 12 December 2026).</summary>
public sealed class MenuTweaksTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Open_with_follows_open_in_new_tab_and_the_default_item_is_bold()
    {
        File.WriteAllBytes(_fx.L("Demo.dmg"), [0]);
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        var panel = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));

        var shown = panel.MenuShown();
        // (the Gallery follows Quick Look while the folder holds pictures, videos or PDFs)
        Assert.Equal(OperatingSystem.IsMacOS() ? ["Open", "Open in new tab", "Open with", "View", "Quick Look", "Edit"] : ["Open", "Open in new tab", "Open with", "View", "Edit"],
            shown.Where(i => i.Visible || i.Text != "Quick Look").Select(i => i.Text).Where(t => t != "Gallery").Take(OperatingSystem.IsMacOS() ? 6 : 5));
        Assert.Equal(["Open"], shown.Where(i => i.Bold).Select(i => i.Text));

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "Demo.dmg");
        shown = panel.MenuShown();
        if (OperatingSystem.IsMacOS())
        {
            Assert.Equal(["Install..."], shown.Where(i => i.Bold).Select(i => i.Text)); // Enter mounts it and offers to install
            Assert.Contains(shown, i => i.Text == "Install..." && i.Visible);
            // the bold item at the top; opened again on another file, it is back in its place
            var menu = panel.NewMenu();
            Assert.Equal("Install...", panel.MenuShown(menu).First(i => i.Visible).Text);
            await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
            var again = panel.MenuShown(menu);
            Assert.Equal("Open", again.First(i => i.Visible).Text);
            var order = again.Select(i => i.Text).ToList();
            Assert.Equal(order.IndexOf("Unmount disc image") + 1, order.IndexOf("Install..."));
        }
        else
        {
            Assert.Equal(["Open"], shown.Where(i => i.Bold).Select(i => i.Text));
        }
    }

    [AvaloniaFact]
    public async Task An_app_in_an_applications_folder_is_not_offered_for_installing()
    {
        Directory.CreateDirectory(_fx.L("Demo.app", "Contents"));
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "Demo.app");
        var panel = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));

        Assert.Equal(OperatingSystem.IsMacOS(), panel.MenuShown().Single(i => i.Text == "Install...").Visible); // elsewhere: installable
        if (OperatingSystem.IsWindows())
        {
            return; // the folders of macOS have "/" paths
        }
        Assert.True(FilePanelView.IsInstalled("/Applications/Safari.app"));
        Assert.True(FilePanelView.IsInstalled(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications", "Tool.app")));
        Assert.False(FilePanelView.IsInstalled("/Users/someone/Downloads/Tool.app"));
    }
}
