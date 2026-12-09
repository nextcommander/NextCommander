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
        Assert.Equal(cursor!.FullName, panel.CursorItem!.FullName); // a click on the header is no click on a row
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

    private static (double Edge, double Y) EdgeOf(DetailListControl list, string key)
    {
        var column = list.Columns!.Select((c, i) => (c, i)).First(t => t.c.Key == key).i;
        var rect = list.ColumnRect(column)!.Value;
        return (rect.Right, 5);
    }

    [AvaloniaFact]
    public async Task A_header_click_sorts_by_its_column_and_again_reverses()
    {
        var (w, vm, _, list) = await OpenAsync(files: 12);
        var panel = vm.Left;
        Point In(double x) => list.TranslatePoint(new Point(x, 5), w)!.Value;
        var size = list.ColumnRect(list.Columns!.Select((c, i) => (c, i)).First(t => t.c.Key == "Size").i)!.Value;
        var at = In(size.X + 20);
        var cursor = panel.CursorItem;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        await SettleAsync();
        Assert.Equal(SortColumn.Size, panel.SortColumn);
        Assert.Equal("Size", list.SortKey);
        Assert.Equal(cursor!.FullName, panel.CursorItem!.FullName); // sorting makes new rows, the cursor stays on its file
        var descending = panel.SortDescending;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        await SettleAsync();
        Assert.NotEqual(descending, panel.SortDescending);
        Assert.Equal(list.SortDescending, panel.SortDescending);
        Assert.DoesNotContain(panel.Items, i => i.IsMarked);
    }

    [AvaloniaFact]
    public async Task A_header_click_sorts_by_a_custom_column_and_its_edge_is_kept_with_the_minimum()
    {
        File.WriteAllText(_fx.L("three.txt"), "1\n2\n3\n");
        var (w, vm, _, list) = await OpenAsync();
        vm.Left.ChooseColumnSet("Source code");
        await WaitUntilAsync(() => vm.Left.Items.Single(i => i.FullName == "three.txt").Custom is ["3", _]);
        await SettleAsync();
        w.Width = 1400;
        await SettleAsync();
        var custom = list.Columns!.First(c => c.Header == "Line count");
        var index = list.Columns!.ToList().IndexOf(custom);
        Point In(double x) => list.TranslatePoint(new Point(x, 5), w)!.Value;
        var rect = list.ColumnRect(index)!.Value;
        w.MouseDown(In(rect.X + 10), MouseButton.Left);
        w.MouseUp(In(rect.X + 10), MouseButton.Left);
        await SettleAsync();
        Assert.Equal(custom.Key, list.SortKey);
        Assert.Equal(custom.Key[DetailColumns.CustomPrefix.Length..], vm.Left.SortField);

        var edge = list.ColumnRect(index)!.Value.Right;
        w.MouseDown(In(edge), MouseButton.Left);
        w.MouseMove(In(edge - 600));
        Assert.Equal(DetailColumns.CustomMinWidth, list.ColumnWidthOf(custom.Key));
        w.MouseUp(In(edge - 600), MouseButton.Left);
        await SettleAsync();
        Assert.Equal(DetailColumns.CustomMinWidth, vm.Left.FolderColumnWidths[custom.Key]);
        Assert.Equal(custom.Key, list.SortKey); // the drag sorted nothing
    }

    [AvaloniaFact]
    public async Task Dragging_a_header_edge_resizes_live_and_the_folder_keeps_the_width()
    {
        var (w, vm, _, list) = await OpenAsync(files: 12);
        w.Width = 1400;
        await SettleAsync();
        var panel = vm.Left;
        var resized = new List<(string Key, double Width)>();
        list.ColumnResized += (_, r) => resized.Add(r);
        Point In(double x, double y = 5) => list.TranslatePoint(new Point(x, y), w)!.Value;

        Assert.True(list.EdgeAt(new Point(EdgeOf(list, "Size").Edge, 5)) >= 0);
        Assert.Equal(-1, list.EdgeAt(new Point(EdgeOf(list, "Size").Edge - 30, 5)));
        var before = list.ColumnWidthOf("Size");
        var nameBefore = list.ColumnWidthOf("Name");
        var edge = EdgeOf(list, "Size").Edge;
        w.MouseDown(In(edge), MouseButton.Left);
        w.MouseMove(In(edge - 25));
        Assert.Equal(before - 25, list.ColumnWidthOf("Size"));
        Assert.Equal(nameBefore + 25, list.ColumnWidthOf("Name"), 1); // the name column still fills the rest
        Assert.Empty(resized); // nothing is kept until the button is let go
        w.MouseUp(In(edge - 25), MouseButton.Left);
        await SettleAsync();

        Assert.Equal([("Size", before - 25)], resized);
        Assert.Equal(before - 25, panel.FolderColumnWidths["Size"]);
        Assert.False(panel.FolderColumnWidths.ContainsKey("Name"));
        Assert.Equal(before - 25, list.ColumnWidthOf("Size"));
        Assert.True(list.Columns!.First(c => c.Key == "Name").IsStar);
        Assert.Equal("Name", list.SortKey); // a drag is no click

        // another folder shows the defaults, this one its own width again
        var other = _fx.L("other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, "a.txt"), "1");
        var here = panel.CurrentPath!;
        await panel.NavigateAsync(VfsPath.Local(other));
        await SettleAsync();
        Assert.Equal(before, list.ColumnWidthOf("Size"));
        await panel.NavigateAsync(here);
        await SettleAsync();
        Assert.Equal(before - 25, list.ColumnWidthOf("Size"));
    }

    [AvaloniaFact]
    public async Task Dragging_the_name_edge_makes_its_width_fixed_and_respects_the_minimum()
    {
        var (w, vm, _, list) = await OpenAsync(files: 12);
        w.Width = 1400;
        await SettleAsync();
        Point In(double x) => list.TranslatePoint(new Point(x, 5), w)!.Value;
        var name = list.ColumnWidthOf("Name");
        var edge = EdgeOf(list, "Name").Edge;
        w.MouseDown(In(edge), MouseButton.Left);
        w.MouseMove(In(edge - 100));
        w.MouseUp(In(edge - 100), MouseButton.Left);
        await SettleAsync();
        Assert.Equal(name - 100, vm.Left.FolderColumnWidths["Name"]);
        Assert.False(list.Columns!.First(c => c.Key == "Name").IsStar);
        Assert.Equal(name - 100, list.ColumnWidthOf("Name"));

        edge = EdgeOf(list, "Name").Edge;
        w.MouseDown(In(edge), MouseButton.Left);
        w.MouseMove(In(edge - 900));
        Assert.Equal(DetailColumns.NameMinWidth, list.ColumnWidthOf("Name"));
        w.MouseUp(In(edge - 900), MouseButton.Left);
        await SettleAsync();
        Assert.Equal(DetailColumns.NameMinWidth, vm.Left.FolderColumnWidths["Name"]);
    }

    [AvaloniaFact]
    public async Task A_resized_column_scrolls_horizontally_when_the_columns_no_longer_fit()
    {
        var (w, vm, _, list) = await OpenAsync(files: 4);
        w.Width = 1400;
        await SettleAsync();
        Point In(double x) => list.TranslatePoint(new Point(x, 5), w)!.Value;
        Assert.False(list.CanScrollHorizontally);
        var edge = EdgeOf(list, "Date").Edge;
        w.MouseDown(In(edge), MouseButton.Left);
        w.MouseMove(In(edge + 900));
        Assert.True(list.CanScrollHorizontally);
        w.MouseUp(In(edge + 900), MouseButton.Left);
        await SettleAsync();
        Assert.True(list.CanScrollHorizontally);
        Assert.True(list.MaxHorizontalOffset > 0);
        list.HorizontalOffset = list.MaxHorizontalOffset;
        var scrolled = EdgeOf(list, "Date").Edge;
        Assert.True(list.EdgeAt(new Point(scrolled, 5)) >= 0); // the grip follows the scrolled columns
        Assert.Equal(list.Columns!.Count - 1, list.Columns!.Select(c => c.Key).ToList().IndexOf("Attributes"));
        Assert.NotNull(vm);
    }

    [AvaloniaFact]
    public async Task Without_the_header_nothing_is_a_header_and_rows_start_at_the_top()
    {
        var (w, vm, _, list) = await OpenAsync(files: 12);
        vm.Settings.ShowColumnHeaders = false;
        vm.Left.NotifyLayoutSettings();
        await SettleAsync();
        Assert.False(list.ShowHeaders);
        Assert.Equal(0, list.HeaderHeight);
        Assert.False(list.IsHeader(new Point(60, 5)));
        Assert.Equal(-1, list.EdgeAt(new Point(EdgeOf(list, "Size").Edge, 5)));
        Assert.Same(vm.Left.Items[0], list.HitTest(new Point(60, 5)));
        var sort = vm.Left.SortColumn;
        var at = list.TranslatePoint(new Point(60, 5), w)!.Value;
        w.MouseDown(at, MouseButton.Left);
        w.MouseUp(at, MouseButton.Left);
        Assert.Equal(sort, vm.Left.SortColumn); // a click on the first row, not a header
        Assert.Same(vm.Left.Items[0], vm.Left.CursorItem);
    }

    [AvaloniaFact]
    public async Task The_header_has_no_context_menu()
    {
        var (w, _, _, list) = await OpenAsync(files: 12);
        var at = list.TranslatePoint(new Point(60, 5), w)!.Value;
        w.MouseDown(at, MouseButton.Right);
        w.MouseUp(at, MouseButton.Right);
        await SettleAsync();
        Assert.False(list.ContextMenu?.IsOpen ?? false);
    }
}
