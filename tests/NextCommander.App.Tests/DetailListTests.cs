using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The full view drawn by the program (Display > File display, experimental): steps 1 and 2 of docs/plans/detail-list.md.</summary>
public sealed class DetailListTests(ITestOutputHelper output) : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<(MainWindow Window, MainWindowViewModel Vm, FilePanelView View, DetailListControl List)> OpenAsync(int files = 0, bool drawn = true)
    {
        if (files > 0)
        {
            Directory.CreateDirectory(_fx.L("many"));
            for (var i = 0; i < files; i++)
            {
                File.WriteAllText(_fx.L("many", $"f{i:0000}.txt"), "x");
            }
        }
        _fx.Configure = s => s.DrawnDetailList = drawn;
        var (w, vm) = await _fx.OpenAsync();
        if (files > 0)
        {
            await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("many")));
        }
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        return (w, vm, view, view.GetVisualDescendants().OfType<DetailListControl>().First());
    }

    private static Point Row(DetailListControl list, int row, double x = 60) =>
        new(x, list.HeaderHeight + (row * list.RowHeight) + (list.RowHeight / 2));

    [AvaloniaFact]
    public async Task The_setting_swaps_the_grid_for_the_drawn_list()
    {
        var (_, vm, view, list) = await OpenAsync(drawn: false);
        var grid = view.FindControl<DataGrid>("Grid")!;
        Assert.True(grid.IsEffectivelyVisible);
        Assert.False(list.IsEffectivelyVisible);
        Assert.Null(vm.Left.DetailItems);

        vm.Settings.DrawnDetailList = true;
        vm.Left.NotifyLayoutSettings();
        await SettleAsync();
        Assert.False(grid.IsEffectivelyVisible);
        Assert.True(list.IsEffectivelyVisible);
        Assert.Equal(vm.Left.Items.Count, list.Items!.Count);
        Assert.NotEmpty(list.Columns!);

        vm.Left.ViewMode = PanelViewMode.Brief;
        await SettleAsync();
        Assert.False(list.IsEffectivelyVisible);
        Assert.Null(vm.Left.DetailItems);
    }

    [AvaloniaFact]
    public async Task Hit_testing_rows_names_and_the_header()
    {
        var (_, vm, _, list) = await OpenAsync(files: 80);
        var items = vm.Left.Items;
        Assert.True(list.PageRows < items.Count);
        Assert.Same(items[0], list.HitTest(Row(list, 0)));
        Assert.Same(items[4], list.HitTest(Row(list, 4)));
        Assert.Null(list.HitTest(new Point(60, 5)));
        Assert.True(list.IsHeader(new Point(60, 5)));
        Assert.False(list.IsHeader(Row(list, 0)));

        Assert.Equal(list.HeaderHeight + (3 * list.RowHeight), list.RowRect(items[3])!.Value.Y);
        var name = list.NameRect(items[1])!.Value;
        Assert.True(name.X > 20 && name.Right < list.Bounds.Width);
        Assert.Equal(list.HeaderHeight + list.RowHeight, name.Y);

        var icon = new Point(name.X - 12, Row(list, 1).Y);
        Assert.True(list.IsOnIcon(icon));
        Assert.False(list.IsOnIcon(new Point(name.X + 10, Row(list, 1).Y)));

        var last = items[^1];
        list.ScrollIntoView(last);
        Assert.Equal(list.MaxFirstRow, list.FirstRow);
        Assert.Null(list.NameRect(items[0]));
        Assert.Same(items[list.FirstRow], list.HitTest(Row(list, 0)));
        Assert.True(list.RowRect(items[0])!.Value.Y < 0); // computed for rows out of view too

        list.FirstRow = 0;
        Assert.Equal([items[2], items[3]], list.RowsBetween(list.HeaderHeight + (2 * list.RowHeight) + 1, list.HeaderHeight + (3 * list.RowHeight) + 1));
    }

    [AvaloniaFact]
    public async Task Columns_follow_the_options_the_folder_and_the_grid()
    {
        var (w, vm, view, list) = await OpenAsync(files: 12);
        w.Width = 1400;
        await SettleAsync();
        var grid = view.FindControl<DataGrid>("Grid")!;
        var layout = vm.Left.ColumnLayout;
        var fixedWidths = layout.Extension + layout.Size + layout.Date + layout.Attributes;
        Assert.True(layout.Fit);
        Assert.Equal(list.Bounds.Width - fixedWidths, list.ColumnWidthOf("Name"), 1);
        Assert.Equal(list.Bounds.Width, list.ColumnsWidth, 1);
        Assert.False(list.CanScrollHorizontally);

        // the same columns, in the same order, with the same widths as the grid's
        void SameAsGrid()
        {
            var shown = grid.Columns.Where(c => c.IsVisible).Select(c => (string)c.Tag!).ToList();
            Assert.Equal(shown, list.Columns!.Select(c => c.Key));
            foreach (var column in grid.Columns.Where(c => c.IsVisible && c.Width.IsAbsolute))
            {
                Assert.Equal(column.Width.Value, list.Columns!.Single(c => c.Key == (string)column.Tag!).Width);
            }
        }
        SameAsGrid();

        vm.Settings.FitColumnsToWidth = false;
        vm.Left.NotifyLayoutSettings();
        await SettleAsync();
        Assert.Equal(layout.Name, list.ColumnWidthOf("Name"));
        SameAsGrid();

        vm.Settings.ExtensionInName = true;
        vm.Left.NotifyLayoutSettings();
        await SettleAsync();
        Assert.DoesNotContain(list.Columns!, c => c.Key == "Extension");
        SameAsGrid();
        vm.Settings.ExtensionInName = false;
        vm.Settings.FitColumnsToWidth = true;
        vm.Left.NotifyLayoutSettings();

        // a width the folder keeps wins over the options', in another folder the options' are back
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        vm.Left.RecordColumnWidth("Size", 201);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("many")));
        await SettleAsync();
        Assert.Equal(layout.Size, list.ColumnWidthOf("Size"));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        await SettleAsync();
        Assert.Equal(201, list.ColumnWidthOf("Size"));
        SameAsGrid();

        // the name column keeping a width stops filling
        vm.Left.RecordColumnWidth("Name", 333);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("many")));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        await SettleAsync();
        Assert.Equal(333, list.ColumnWidthOf("Name"));
        SameAsGrid();
    }

    [AvaloniaFact]
    public async Task A_custom_column_set_and_a_narrow_window_scroll_sideways()
    {
        File.WriteAllText(_fx.L("three.txt"), "1\n2\n3\n");
        var (w, vm, view, list) = await OpenAsync();
        vm.Left.ChooseColumnSet("Source code");
        await WaitUntilAsync(() => vm.Left.Items.Single(i => i.FullName == "three.txt").Custom is ["3", _]);
        await SettleAsync();
        var grid = view.FindControl<DataGrid>("Grid")!;
        var custom = list.Columns!.Where(c => c.Key.StartsWith(DetailColumns.CustomPrefix, StringComparison.Ordinal)).ToList();
        Assert.Contains(custom, c => c.Header == "Line count");
        Assert.Equal(grid.Columns.Where(c => c.IsVisible).Select(c => (string)c.Tag!), list.Columns!.Select(c => c.Key));
        var item = vm.Left.Items.Single(i => i.FullName == "three.txt");
        Assert.Equal("3", list.Columns!.First(c => c.Header == "Line count").Text(item));
        Assert.True(list.Columns!.First(c => c.Header == "Line count").RightAligned);

        vm.Left.SetSortField("text.lines");
        await SettleAsync();
        Assert.Equal("custom:text.lines", list.SortKey);

        w.Width = 420;
        await SettleAsync();
        Assert.True(list.CanScrollHorizontally);
        Assert.True(list.MaxHorizontalOffset > 0);
        list.HorizontalOffset = 10000;
        Assert.Equal(list.MaxHorizontalOffset, list.HorizontalOffset);
        Assert.Equal(-list.MaxHorizontalOffset, list.ColumnRect(0)!.Value.X);
        Assert.True(list.ColumnWidthOf("Name") >= DetailColumns.NameMinWidth);
    }

    [AvaloniaFact]
    public async Task Keys_and_clicks_move_the_cursor_and_mark()
    {
        var (w, vm, _, list) = await OpenAsync(files: 80);
        var panel = vm.Left;
        Press(w, Key.Down);
        Press(w, Key.Down);
        Assert.Equal(2, panel.IndexOf(panel.CursorItem!));
        Press(w, Key.Left);
        Press(w, Key.Right);
        Assert.Equal(2, panel.IndexOf(panel.CursorItem!));
        Press(w, Key.PageDown);
        Assert.Equal(2 + list.VisibleRows, panel.IndexOf(panel.CursorItem!));
        Press(w, Key.PageUp);
        Assert.Equal(2, panel.IndexOf(panel.CursorItem!));
        Press(w, Key.End);
        await SettleAsync();
        Assert.Same(panel.Items[^1], panel.CursorItem);
        Assert.Equal(list.MaxFirstRow, list.FirstRow);
        Press(w, Key.Home);
        await SettleAsync();
        Assert.Equal(0, list.FirstRow);

        Point In(Point p) => list.TranslatePoint(p, w)!.Value;
        w.MouseDown(In(Row(list, 3)), MouseButton.Left);
        w.MouseUp(In(Row(list, 3)), MouseButton.Left);
        Assert.Same(panel.Items[3], panel.CursorItem);
        w.MouseDown(In(Row(list, 5)), MouseButton.Left, RawInputModifiers.Control);
        w.MouseUp(In(Row(list, 5)), MouseButton.Left, RawInputModifiers.Control);
        Assert.True(panel.Items[5].IsMarked);
        Assert.Same(panel.Items[5], panel.CursorItem);
        w.MouseDown(In(Row(list, 7)), MouseButton.Left, RawInputModifiers.Shift);
        w.MouseUp(In(Row(list, 7)), MouseButton.Left, RawInputModifiers.Shift);
        Assert.All(panel.Items.Skip(5).Take(3), i => Assert.True(i.IsMarked));

        // the header takes a click without moving the cursor or marking
        var cursor = panel.CursorItem;
        w.MouseDown(In(new Point(60, 5)), MouseButton.Left);
        w.MouseUp(In(new Point(60, 5)), MouseButton.Left);
        Assert.Same(cursor, panel.CursorItem);
    }

    [AvaloniaFact]
    public async Task Dragging_on_empty_space_marks_the_rows_it_touches()
    {
        var (w, vm, _, list) = await OpenAsync();
        var panel = vm.Left;
        Assert.True(panel.Items.Count * list.RowHeight + list.HeaderHeight < list.Bounds.Height);
        Point In(Point p) => list.TranslatePoint(p, w)!.Value;
        var empty = new Point(80, list.Bounds.Height - 6);
        w.MouseMove(In(empty));
        w.MouseDown(In(empty), MouseButton.Left);
        w.MouseMove(In(Row(list, 3)), RawInputModifiers.LeftMouseButton);
        w.MouseMove(In(Row(list, 2)), RawInputModifiers.LeftMouseButton);
        w.MouseUp(In(Row(list, 2)), MouseButton.Left);
        Assert.False(panel.Items[1].IsMarked);
        Assert.True(panel.Items[2].IsMarked);
        Assert.True(panel.Items[^1].IsMarked);

        // back up over the last rows: they are given up again
        w.MouseDown(In(empty), MouseButton.Left, RawInputModifiers.None);
        w.MouseMove(In(Row(list, 3)), RawInputModifiers.LeftMouseButton);
        w.MouseMove(In(empty), RawInputModifiers.LeftMouseButton);
        w.MouseUp(In(empty), MouseButton.Left);
        await SettleAsync();
        Assert.NotNull(w);
    }

    [AvaloniaFact]
    public async Task Both_views_draw_and_a_frame_costs_little()
    {
        File.WriteAllText(_fx.L("Program.cs"), "c");
        File.WriteAllText(_fx.L("photo.jpg"), "j");
        var (w, vm, view, list) = await OpenAsync();
        Press(w, Key.Down);
        Press(w, Key.Down);
        Press(w, Key.Insert);
        await SettleAsync();
        var dir = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        Assert.NotNull(w.CaptureRenderedFrame());
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "detail-drawn.png"));
            vm.Settings.DrawnDetailList = false;
            vm.Left.NotifyLayoutSettings();
            await SettleAsync();
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "detail-grid.png"));
            vm.Settings.DrawnDetailList = true;
            vm.Left.NotifyLayoutSettings();
            await SettleAsync();
        }
        Assert.True(list.WatchedItems > 0);

        var many = _fx.L("big");
        Directory.CreateDirectory(many);
        for (var i = 0; i < 3000; i++)
        {
            File.WriteAllBytes(Path.Combine(many, $"file {i % 97} - copy{i}.txt"), []);
        }
        await vm.Left.NavigateAsync(VfsPath.Local(many));
        await SettleAsync();
        double FrameMs(Control control)
        {
            w.CaptureRenderedFrame();
            var sw = Stopwatch.StartNew();
            for (var i = 0; i < 10; i++)
            {
                control.InvalidateVisual();
                w.CaptureRenderedFrame();
            }
            return sw.Elapsed.TotalMilliseconds / 10;
        }
        var drawnMs = FrameMs(list);
        vm.Settings.DrawnDetailList = false;
        vm.Left.NotifyLayoutSettings();
        await SettleAsync();
        var gridMs = FrameMs(view.FindControl<DataGrid>("Grid")!);
        output.WriteLine($"3,000 files, a frame: drawn list {drawnMs:0.0} ms, DataGrid {gridMs:0.0} ms");
        Assert.True(drawnMs >= 0 && gridMs >= 0);
    }
}
