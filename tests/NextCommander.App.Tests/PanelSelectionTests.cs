using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Focusing a panel changes neither its cursor nor its marks; Ctrl+Shift+End / Home mark to the ends of the list.</summary>
[Collection("Appearance")]
public sealed class PanelSelectionTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<(MainWindow Window, MainWindowViewModel Vm, FilePanelView View)> OpenAsync(PanelViewMode mode, int files = 30)
    {
        Directory.CreateDirectory(_fx.L("many"));
        for (var i = 0; i < files; i++)
        {
            File.WriteAllText(_fx.L("many", $"f{i:0000}.txt"), "x");
        }
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("many")));
        vm.Left.ViewMode = mode;
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        return (w, vm, view);
    }

    private static void AssertUntouched(PanelViewModel panel, FileItemViewModel? cursor)
    {
        Assert.Same(cursor, panel.CursorItem);
        Assert.DoesNotContain(panel.Items, i => i.IsMarked);
    }

    private static readonly PanelViewMode[] s_modes = [PanelViewMode.Full, PanelViewMode.Brief, PanelViewMode.Thumbnails];

    [AvaloniaFact]
    public async Task A_click_on_the_empty_space_below_the_rows_marks_nothing()
    {
        var (w, vm, view) = await OpenAsync(PanelViewMode.Full, files: 5);
        var panel = vm.Left;
        var list = view.GetVisualDescendants().OfType<DetailListControl>().First();
        panel.MoveCursorTo(2);
        var cursor = panel.CursorItem;
        Assert.True((panel.Items.Count * list.RowHeight) + list.HeaderHeight < list.Bounds.Height - 40);

        Avalonia.Point In(Avalonia.Point p) => list.TranslatePoint(p, w)!.Value;
        var empty = new Avalonia.Point(80, list.Bounds.Height - 20);
        w.MouseMove(In(empty));
        w.MouseDown(In(empty), MouseButton.Left);
        w.MouseMove(In(new Avalonia.Point(84, list.Bounds.Height - 16)), RawInputModifiers.LeftMouseButton);
        w.MouseUp(In(new Avalonia.Point(84, list.Bounds.Height - 16)), MouseButton.Left);
        await SettleAsync();
        AssertUntouched(panel, cursor);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Ctrl_Shift_End_and_Home_mark_from_the_cursor_to_the_ends(int modeIndex)
    {
        var (w, vm, _) = await OpenAsync(s_modes[modeIndex], files: 40);
        var panel = vm.Left;
        var files = panel.Items.Where(i => !i.IsParent).ToList();
        panel.MoveCursorTo(panel.IndexOf(files[10]));
        Press(w, Key.Space); // an earlier mark above the cursor stays
        panel.MoveCursorTo(panel.IndexOf(files[20]));

        Press(w, Key.End, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(panel.Items[^1], panel.CursorItem);
        Assert.True(files[10].IsMarked);
        Assert.False(files[19].IsMarked);
        Assert.All(files.Skip(20), f => Assert.True(f.IsMarked));
        Assert.False(panel.Items[0].IsParent && panel.Items[0].IsMarked);

        panel.MoveCursorTo(panel.IndexOf(files[5]));
        Press(w, Key.Home, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.Same(panel.Items[0], panel.CursorItem);
        Assert.All(files.Take(6), f => Assert.True(f.IsMarked));
        Assert.False(files[6].IsMarked);
        Assert.False(panel.Items[0].IsParent && panel.Items[0].IsMarked);
    }

    [AvaloniaFact]
    public async Task Ctrl_Shift_End_inverts_the_marks_it_passes()
    {
        var (w, vm, _) = await OpenAsync(PanelViewMode.Full, files: 20);
        var panel = vm.Left;
        var files = panel.Items.Where(i => !i.IsParent).ToList();
        foreach (var f in files.Skip(5).Take(3))
        {
            panel.SetMark(f, true);
        }
        panel.MoveCursorTo(panel.IndexOf(files[4]));

        Press(w, Key.End, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.False(files[3].IsMarked);
        Assert.True(files[4].IsMarked);
        Assert.All(files.Skip(5).Take(3), f => Assert.False(f.IsMarked));
        Assert.All(files.Skip(8), f => Assert.True(f.IsMarked));

        panel.MoveCursorTo(panel.IndexOf(files[10]));
        Press(w, Key.End, RawInputModifiers.Control | RawInputModifiers.Shift);
        Assert.All(files.Skip(10), f => Assert.False(f.IsMarked));
        Assert.True(files[8].IsMarked);
    }

    [AvaloniaFact]
    public async Task Shift_PageDown_and_PageUp_invert_the_marks_the_cursor_leaves()
    {
        var (w, vm, _) = await OpenAsync(PanelViewMode.Full, files: 60);
        var panel = vm.Left;
        var files = panel.Items.Where(i => !i.IsParent).ToList();
        panel.SetMark(files[3], true);
        panel.MoveCursorTo(panel.IndexOf(files[2]));
        var start = panel.IndexOf(panel.CursorItem!);

        Press(w, Key.PageDown, RawInputModifiers.Shift);
        var landed = panel.IndexOf(panel.CursorItem!);
        Assert.True(landed > start + 1);
        Assert.True(files[2].IsMarked);
        Assert.False(files[3].IsMarked);
        Assert.False(panel.CursorItem!.IsMarked);

        Press(w, Key.PageUp, RawInputModifiers.Shift);
        Assert.Equal(start, panel.IndexOf(panel.CursorItem!));
        Assert.True(files[2].IsMarked);
        Assert.True(files[3].IsMarked);
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Giving_the_focus_to_the_panel_moves_neither_the_cursor_nor_the_marks(int modeIndex)
    {
        var (w, vm, view) = await OpenAsync(s_modes[modeIndex]);
        var panel = vm.Left;
        panel.MoveCursorTo(3);
        var cursor = panel.CursorItem;

        var commandLine = w.FindControl<TextBox>("CommandLine")!;
        commandLine.Focus();
        await SettleAsync();
        view.FocusList();
        await SettleAsync();
        AssertUntouched(panel, cursor);

        commandLine.Focus();
        view.GetVisualDescendants().OfType<Control>()
            .First(c => c.IsEffectivelyVisible && c is DetailListControl or BriefListControl or ThumbnailListControl).Focus();
        await SettleAsync();
        AssertUntouched(panel, cursor);

        Press(w, Key.Tab);
        await SettleAsync();
        Press(w, Key.Tab);
        await SettleAsync();
        AssertUntouched(panel, cursor);
        AssertUntouched(vm.Right, vm.Right.CursorItem);
    }
}
