using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.Core.Pools;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Selection pools (user's request, 5 December 2026): files from many folders gathered and worked on together.</summary>
public sealed class PoolUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static VfsPath P(string path) => VfsPath.Local(path);

    [AvaloniaFact]
    public async Task Files_from_two_folders_are_gathered_shown_with_their_location_and_worked_on()
    {
        var (w, vm) = await _fx.OpenAsync();
        Directory.CreateDirectory(_fx.L("other"));
        File.WriteAllText(_fx.L("other", "a.txt"), "second a");

        // from the left folder and one below it: two a.txt (the list of pools asks; Enter takes the first)
        _fx.Dialogs.QuickListHandler = items => new Services.QuickListResult(items[0], -1);
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_AddToPool");
        await vm.Left.NavigateAsync(P(_fx.L("other")));
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_AddToPool");
        await vm.ExecuteAsync("nc_AddToPool"); // again: nothing new, said
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("in the pool Default Pool already", StringComparison.Ordinal));
        Assert.Equal([P(_fx.L("a.txt")), P(_fx.L("other", "a.txt"))], vm.Pools.ItemsOf("Default Pool"));

        // shown in the panel: the real files, the Location column chosen by itself
        await vm.ExecuteAsync("nc_ShowPool Default Pool");
        Assert.Equal(PoolFileSystemProvider.PathOf(PoolStore.DefaultName).ToString(), vm.Left.CurrentPath?.ToString());
        var items = vm.Left.Items.Where(i => i.Entry is not null).ToList();
        Assert.Equal(2, items.Count);
        Assert.All(items, i => Assert.Equal("a.txt", i.Entry!.Name));
        Assert.Equal("Pool", vm.Left.ActiveColumnSet?.Name);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            await SettleAsync(6);
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)!.Save(Path.Combine(shots, "pool-panel.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        }

        // the same name from two folders marked one by one, kept so after a refresh
        vm.Left.ToggleMark(items[1]);
        await vm.Left.RefreshAsync();
        var marked = vm.Left.Items.Where(i => i.IsMarked).ToList();
        Assert.Equal(_fx.L("other", "a.txt"), Assert.Single(marked).Entry!.Path.Path);

        // F5 out of the pool: the real file copied
        await vm.ExecuteAsync("nc_Copy");
        await WaitUntilAsync(() => File.Exists(_fx.R("a.txt")));
        Assert.Equal("second a", File.ReadAllText(_fx.R("a.txt")));

        // Del takes it out of the pool, the file stays; Ctrl+Z puts it back
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Path.Path == _fx.L("other", "a.txt"));
        vm.Left.MarkAll(false);
        Press(w, Key.Delete);
        await WaitUntilAsync(() => vm.Pools.CountOf("Default Pool") == 1);
        Assert.True(File.Exists(_fx.L("other", "a.txt")));
        Assert.Single(vm.Left.Items, i => i.Entry is not null);
        await vm.ExecuteAsync("nc_Undo");
        Assert.Equal(2, vm.Pools.CountOf("Default Pool"));

        // F5 from the other panel into the pool: added, nothing copied
        vm.ActivateSide(vm.RightSide);
        vm.Right.CursorItem = vm.Right.Items.First(i => i.FullName == "a.txt");
        var before = Directory.GetFiles(_fx.L()).Length;
        await vm.ExecuteAsync("nc_Copy");
        Assert.Contains(P(_fx.R("a.txt")), vm.Pools.ItemsOf("Default Pool"));
        Assert.Equal(before, Directory.GetFiles(_fx.L()).Length);
        await WaitUntilAsync(() => vm.Left.Items.Count(i => i.Entry is not null) == 3);

        // a rename inside the pool: the panel stays, the pool follows the new name
        vm.ActivateSide(vm.LeftSide);
        var right = vm.Left.Items.First(i => i.Entry?.Path.Path == _fx.R("a.txt"));
        Assert.True(await vm.RenameEntryAsync(vm.Left, right.Entry!, "renamed.txt"));
        Assert.Equal(PoolFileSystemProvider.PathOf(PoolStore.DefaultName).ToString(), vm.Left.CurrentPath?.ToString());
        Assert.Contains(P(_fx.R("renamed.txt")), vm.Pools.ItemsOf("Default Pool"));

        // "Delete the files...": asked, the file deleted and out of the pool
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "renamed.txt");
        await vm.ExecuteAsync("nc_DeletePoolFiles");
        await WaitUntilAsync(() => !File.Exists(_fx.R("renamed.txt")));
        Assert.DoesNotContain(P(_fx.R("renamed.txt")), vm.Pools.ItemsOf("Default Pool"));

        // kept for the next start
        Assert.Equal(vm.Pools.ItemsOf("Default Pool"), new PoolStore(vm.Pools.File).ItemsOf("Default Pool"));
    }

    [AvaloniaFact]
    public async Task A_new_pool_is_in_sight_with_one_pool_and_the_last_used_comes_first()
    {
        // user's request, 5 December 2026: with the one default pool, a new pool was nowhere to be seen
        var (w, vm) = await _fx.OpenAsync();
        List<string>? offered = null;
        _fx.Dialogs.QuickListHandler = items =>
        {
            offered = [.. items.Select(i => i.Text)];
            return new Services.QuickListResult(items[0], -1);
        };
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
        await vm.ExecuteAsync("nc_AddToPool");
        Assert.Equal(["Default Pool", "New pool..."], offered); // asked also with one pool
        Assert.Single(vm.Pools.ItemsOf("Default Pool"));

        // New pool...: asked, made and shown
        _fx.Dialogs.NextPrompt = "Photos";
        await vm.ExecuteAsync("nc_NewPool");
        Assert.Equal(["Default Pool", "Photos"], vm.Pools.Names);
        Assert.Equal("pool:///Photos", vm.Left.CurrentPath?.ToString());
        await vm.ExecuteAsync("nc_NewPool Photos"); // taken: said, nothing made
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("A pool named Photos exists", StringComparison.Ordinal));

        // the pool made or added to last is first: Enter adds there
        await vm.Left.NavigateAsync(P(_fx.L()));
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "b.log");
        await vm.ExecuteAsync("nc_AddToPool");
        Assert.Equal(["Photos", "Default Pool", "New pool..."], offered);
        Assert.Equal([P(_fx.L("b.log"))], vm.Pools.ItemsOf("Photos"));
        Assert.Equal("Photos", new PoolStore(vm.Pools.File).Last); // also after a restart

        // Show the pools: always the list (F7 makes one there), each pool also in the menu
        await vm.ExecuteAsync("nc_ShowPool");
        Assert.Equal("pool:///", vm.Left.CurrentPath?.ToString());
        w.FillPoolsMenu();
        var headers = w.Menus.PoolsMenu.Items.OfType<Avalonia.Controls.MenuItem>().Select(m => m.Header as string).ToList();
        Assert.Equal(["Default Pool (1)", "Photos (1)", "Show the pools", "New pool...", "Add to pool..."], headers);
    }

    [AvaloniaFact]
    public async Task Pools_are_made_chosen_and_deleted_without_touching_their_files()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "b.log");
        _fx.Dialogs.QuickListHandler = items => new Services.QuickListResult(items[^1], -1); // New pool...
        vm.Pools.Create("Reports");
        _fx.Dialogs.NextPrompt = "Backup";
        await vm.ExecuteAsync("nc_AddToPool");
        Assert.Equal(["Default Pool", "Reports", "Backup"], vm.Pools.Names);
        Assert.Equal([P(_fx.L("b.log"))], vm.Pools.ItemsOf("Backup"));
        await vm.ExecuteAsync("nc_AddToPool Reports");
        Assert.Single(vm.Pools.ItemsOf("Reports"));

        // the list of pools: F8 deletes a pool after asking, its files stay
        await vm.ExecuteAsync("nc_ShowPool");
        Assert.Equal("pool:///", vm.Left.CurrentPath?.ToString());
        Assert.Equal(["Backup", "Default Pool", "Reports"], vm.Left.Items.Where(i => i.Entry is not null).Select(i => i.Entry!.Name)); // sorted like folders
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "Backup");
        await vm.ExecuteAsync("nc_Delete");
        Assert.Contains(_fx.Dialogs.ConfirmMessages, m => m.Contains("stay where they are", StringComparison.Ordinal));
        Assert.Equal(["Default Pool", "Reports"], vm.Pools.Names);
        Assert.True(File.Exists(_fx.L("b.log")));

        // Enter opens a pool; ".." goes back to the list
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "Reports");
        await vm.Left.OpenCursorAsync();
        Assert.Equal("pool:///Reports", vm.Left.CurrentPath?.ToString());
        await vm.Left.GoUpAsync();
        Assert.Equal("pool:///", vm.Left.CurrentPath?.ToString());
    }
}
