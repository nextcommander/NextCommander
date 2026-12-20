using Avalonia;
using Avalonia.Headless;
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

    /// <summary>A trash in a folder of the test, so nothing goes to the user's real one.</summary>
    private sealed class FolderTrash(string folder) : ITrashService
    {
        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(nativePath)));
            return Task.CompletedTask;
        }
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
        await SettleAsync();
        Assert.Contains("Network", sidebar.RowTexts);

        // items of this computer dropped on the Trash go into it at once, as in Finder
        Assert.Equal(MacSidebar.DropKind.Trash, sidebar.DropKindAt("Trash", 0.5, allFolders: false));
        Assert.Equal(MacSidebar.DropKind.None, sidebar.DropKindAt("Trash", 0.5, allFolders: false, anyLocal: false));
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        var dropped = await vm.ActivePanel.GetEntryAsync(VfsPath.Local(_fx.L("side", "a.txt")));
        await vm.MoveDroppedToTrashAsync([dropped!], vm.Left);
        await SettleAsync();
        Assert.False(File.Exists(_fx.L("side", "a.txt")));
        Assert.Single(Directory.GetFiles(Path.Combine(_fx.Root, "trash"), "*a.txt"));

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

        // a real drag with the mouse puts it back and opens nothing (the opening handler runs before the drag's own:
        // a drag in the real window took the panel to the dragged folder, 20 December 2026)
        var before = vm.ActivePanel.CurrentPath;
        var beta = sidebar.RowOf("Beta")!;
        var alpha = sidebar.RowOf("Alpha")!;
        var from = beta.TranslatePoint(new Avalonia.Point(40, beta.Bounds.Height / 2), w)!.Value;
        var to = alpha.TranslatePoint(new Avalonia.Point(40, alpha.Bounds.Height - 3), w)!.Value;
        w.MouseDown(from, Avalonia.Input.MouseButton.Left);
        for (var i = 1; i <= 6; i++)
        {
            w.MouseMove(new Avalonia.Point(from.X, from.Y + (to.Y - from.Y) * i / 6), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        }
        w.MouseUp(to, Avalonia.Input.MouseButton.Left);
        await SettleAsync();
        rows = sidebar.RowTexts.ToList();
        Assert.True(rows.IndexOf("Alpha") < rows.IndexOf("Beta"));
        Assert.Equal(before, vm.ActivePanel.CurrentPath);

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

    [AvaloniaFact]
    public async Task The_system_disk_opens_at_its_root_and_airdrop_sends_the_selection()
    {
        // as Finder (user's report, 20 December 2026): Macintosh HD went to the folder last used there, AirDrop opened Finder
        if (!OperatingSystem.IsMacOS())
        {
            return; // the macOS drives and AirDrop
        }
        Directory.CreateDirectory(_fx.L("disk"));
        File.WriteAllText(_fx.L("disk", "a.txt"), "hello");
        MacLook.Set(true);
        var (w, vm) = await _fx.OpenAsync();
        var sent = new List<IReadOnlyList<string>>();
        vm.AirDropOverride = paths =>
        {
            sent.Add(paths);
            return true;
        };
        await vm.Left.NavigateAsync(VfsPath.Local("/"));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("disk")));
        await SettleAsync();
        var sidebar = w.MacSidebar!;
        var disk = MacSidebar.SystemDiskName() ?? sidebar.RowTexts.First(t => vm.Left.Drives.Any(d => d.RootPath == "/" && (d.Label == t || d.Name == t)));
        await vm.Left.ChangeDriveAsync(vm.Left.Drives.First(d => d.RootPath == "/")); // the drive box: the folder last used there
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("disk")));
        sidebar.Click(disk);
        await UiFixture.WaitUntilAsync(() => vm.Left.CurrentPath?.Path == "/");

        // AirDrop sends the selected files; without a selection it says how
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("disk")), "a.txt");
        sidebar.Click("AirDrop");
        await UiFixture.WaitUntilAsync(() => sent.Count == 1);
        Assert.Equal([_fx.L("disk", "a.txt")], sent[0]);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("disk")));
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "..");
        sidebar.Click("AirDrop");
        await UiFixture.WaitUntilAsync(() => _fx.Dialogs.Messages.Any(m => m.StartsWith("Select the files to send with AirDrop", StringComparison.Ordinal)));
        Assert.Single(sent);
    }
}
