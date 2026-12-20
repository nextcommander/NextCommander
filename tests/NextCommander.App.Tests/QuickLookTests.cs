using System.IO.Compression;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Quick Look (macOS, user's request, 20 December 2026) with a fake panel.</summary>
public sealed class QuickLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private sealed class FakeQuickLook : IQuickLook
    {
        public bool IsOpen { get; set; }

        public List<(IReadOnlyList<string> Paths, int Index)> Shown { get; } = [];

        public List<(IReadOnlyList<string> Paths, int Index)> Updates { get; } = [];

        public bool Show(IReadOnlyList<string> paths, int index)
        {
            Shown.Add((paths, index));
            IsOpen = true;
            return true;
        }

        public void Update(IReadOnlyList<string> paths, int index) => Updates.Add((paths, index));

        public void Close() => IsOpen = false;
    }

    [AvaloniaFact]
    public async Task The_cursor_item_is_shown_and_followed()
    {
        var (_, vm) = await _fx.OpenAsync();
        var look = new FakeQuickLook();
        vm.QuickLook = look;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");

        await vm.ExecuteAsync("nc_QuickLook");
        var shown = Assert.Single(look.Shown);
        Assert.Equal([_fx.L("a.txt")], shown.Paths);
        Assert.Equal(0, shown.Index);

        // the panel follows the cursor
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "b.log");
        await UiFixture.SettleAsync();
        var update = Assert.Single(look.Updates);
        Assert.Equal([_fx.L("b.log")], update.Paths);

        // again: closed; the cursor no longer updates it
        await vm.ExecuteAsync("nc_QuickLook");
        Assert.False(look.IsOpen);
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "a.txt");
        await UiFixture.SettleAsync();
        Assert.Single(look.Updates);
    }

    [AvaloniaFact]
    public async Task The_other_panel_is_followed_when_it_becomes_the_active_one()
    {
        File.WriteAllText(_fx.R("r.txt"), "R");
        var (_, vm) = await _fx.OpenAsync();
        var look = new FakeQuickLook();
        vm.QuickLook = look;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.Right.NavigateAsync(VfsPath.Local(_fx.R()), "r.txt");

        await vm.ExecuteAsync("nc_QuickLook");
        Assert.Equal([_fx.L("a.txt")], Assert.Single(look.Shown).Paths);

        await vm.ExecuteAsync("nc_FocusSide right");
        await UiFixture.SettleAsync();
        Assert.Equal([_fx.R("r.txt")], look.Updates[^1].Paths);
    }

    [AvaloniaFact]
    public async Task The_marked_items_are_shown_and_the_cursor_moves_among_them()
    {
        var (_, vm) = await _fx.OpenAsync();
        var look = new FakeQuickLook();
        vm.QuickLook = look;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        vm.Left.MarkNames(["a.txt", "b.log", "sub"]);
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "b.log");

        await vm.ExecuteAsync("nc_QuickLook");
        var shown = Assert.Single(look.Shown);
        Assert.Equal([_fx.L("a.txt"), _fx.L("b.log"), _fx.L("sub")], shown.Paths.Order(StringComparer.Ordinal));
        Assert.Equal(_fx.L("b.log"), shown.Paths[shown.Index]);

        // onto a marked item: the panel goes to it; onto another: it stays
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "a.txt");
        await UiFixture.SettleAsync();
        var update = Assert.Single(look.Updates);
        Assert.Equal(_fx.L("a.txt"), update.Paths[update.Index]);
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "file10.txt");
        await UiFixture.SettleAsync();
        Assert.Single(look.Updates);
    }

    [AvaloniaFact]
    public async Task Files_of_other_places_are_copied_first()
    {
        var zip = _fx.L("pack.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var writer = new StreamWriter(archive.CreateEntry("inside.txt").Open()))
            {
                writer.Write("hello");
            }
            archive.CreateEntry("folder/");
        }
        var (_, vm) = await _fx.OpenAsync();
        var look = new FakeQuickLook();
        vm.QuickLook = look;
        await vm.Left.NavigateAsync(VfsPath.Create(VfsPath.ArchiveScheme, zip, "/"), "inside.txt");
        vm.Left.MarkNames(["inside.txt", "folder"]);

        await vm.ExecuteAsync("nc_QuickLook");
        var shown = Assert.Single(look.Shown);
        Assert.Equal(2, shown.Paths.Count);
        var file = Assert.Single(shown.Paths, p => Path.GetFileName(p) == "inside.txt");
        Assert.Equal("hello", await File.ReadAllTextAsync(file));
        Assert.True(Directory.Exists(Assert.Single(shown.Paths, p => Path.GetFileName(p) == "folder")));
    }

    [AvaloniaFact]
    public async Task Space_opens_quick_look_only_by_the_setting()
    {
        var (window, vm) = await _fx.OpenAsync();
        var look = new FakeQuickLook();
        vm.QuickLook = look;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        window.LeftPanel.FocusList();
        await UiFixture.SettleAsync();

        UiFixture.Press(window, Key.Space);
        await UiFixture.SettleAsync();
        Assert.Empty(look.Shown);
        Assert.Contains(vm.Left.Items, i => i.IsMarked);

        vm.Left.MarkNames([]);
        vm.Left.CursorItem = vm.Left.Items.First(i => i.Entry?.Name == "a.txt");
        vm.Settings.SpaceOpensQuickLook = true;
        UiFixture.Press(window, Key.Space);
        await UiFixture.SettleAsync();
        Assert.Single(look.Shown);
        Assert.DoesNotContain(vm.Left.Items, i => i.IsMarked);
    }

    [AvaloniaFact]
    public void Cmd_Y_is_quick_look_on_macos_and_Ctrl_Y_still_clears_the_filter()
    {
        var map = new HotkeyMap(new Core.Config.AppSettings());
        Assert.Equal("nc_ClearQuickFilter", map.CommandFor("Ctrl+Y"));
        Assert.Equal(OperatingSystem.IsMacOS() ? "nc_QuickLook" : null, map.CommandFor("Meta+Y"));
    }
}
