using System.Diagnostics;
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
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Show > Group by drawn like Explorer's: a chevron, a larger title and a line; a click selects the group.</summary>
[Collection("Appearance")]
public sealed class GroupHeaderTests(ITestOutputHelper output) : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        Localizer.Current = null;
        _fx.Dispose();
    }

    private void DateTheFiles()
    {
        var now = DateTime.Now;
        File.SetLastWriteTime(_fx.L("a.txt"), now);
        File.SetLastWriteTime(_fx.L("b.log"), now.AddDays(-1).Date.AddHours(12));
        File.SetLastWriteTime(_fx.L("file10.txt"), new DateTime(2019, 5, 1));
        File.SetLastWriteTime(_fx.L("file2.txt"), new DateTime(2019, 6, 1));
        File.WriteAllText(_fx.L("9lives.txt"), "9");
        File.SetLastWriteTime(_fx.L("9lives.txt"), new DateTime(2018, 1, 1));
    }

    private async Task<(MainWindow Window, MainWindowViewModel Vm, FilePanelView View, DetailListControl List, BriefListControl Brief)> OpenGroupedAsync()
    {
        DateTheFiles();
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.RefreshAsync();
        await vm.ExecuteAsync("nc_GroupByDate");
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        view.MacClicksOverride = false; // the classic clicks (on macOS Ctrl+click opens the menu, Cmd+click marks)
        return (w, vm, view, view.GetVisualDescendants().OfType<DetailListControl>().First(), view.GetVisualDescendants().OfType<BriefListControl>().First());
    }

    private static FileItemViewModel Header(PanelViewModel panel, string title) =>
        panel.Items.Single(i => i.IsGroupHeader && i.Name == title);

    private static Point At(Visual list, Visual window, Point p) => list.TranslatePoint(p, window)!.Value;

    private static void Click(Window w, Point at, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.MouseDown(at, MouseButton.Left, mods);
        w.MouseUp(at, MouseButton.Left, mods);
    }

    [AvaloniaFact]
    public async Task A_header_row_is_taller_and_every_row_is_found_where_it_is_drawn()
    {
        var (_, vm, _, list, _) = await OpenGroupedAsync();
        var items = vm.Left.Items;
        Assert.Contains(items, i => i.IsGroupHeader);
        for (var i = 0; i < items.Count && i < list.PageRows; i++)
        {
            var row = list.RowRect(items[i])!.Value;
            Assert.Equal(list.RowHeight, row.Height);
            Assert.Same(items[i], list.HitTest(row.Center));
            if (items[i].IsGroupHeader)
            {
                Assert.Null(list.HitTest(new Point(row.X + 40, row.Y - (DetailListControl.GroupGap / 2)))); // the space above the title
            }
            if (i + 1 < items.Count)
            {
                var next = list.RowRect(items[i + 1])!.Value;
                Assert.Equal(row.Bottom + (items[i + 1].IsGroupHeader ? DetailListControl.GroupGap : 0), next.Y, 3);
            }
        }
    }

    [AvaloniaFact]
    public async Task The_chevron_folds_and_opens_the_group_and_a_plain_click_selects_its_files()
    {
        var (w, vm, _, list, _) = await OpenGroupedAsync();
        var panel = vm.Left;
        var year = Header(panel, "2019");
        var row = list.RowRect(year)!.Value;
        Assert.True(list.IsOnChevron(new Point(12, row.Center.Y)));
        Assert.False(list.IsOnChevron(new Point(200, row.Center.Y)));

        // elsewhere on the header: its files, nothing else, are marked (a mark of another group goes)
        var other = panel.Items.First(i => i.FullName == "a.txt");
        other.IsMarked = true;
        Click(w, At(list, w, new Point(200, row.Center.Y)));
        Assert.Same(Header(panel, "2019"), panel.CursorItem);
        Assert.Equal(["file10.txt", "file2.txt"], panel.Items.Where(i => i.IsMarked).Select(i => i.FullName).Order());
        Click(w, At(list, w, new Point(200, list.RowRect(Header(panel, "2019"))!.Value.Center.Y))); // again: still selected
        Assert.Equal(2, panel.Items.Count(i => i.IsMarked));

        // Ctrl+click adds another group, and takes it away again
        var today = Header(panel, "Today");
        var todayPoint = At(list, w, new Point(200, list.RowRect(today)!.Value.Center.Y));
        Click(w, todayPoint, RawInputModifiers.Control);
        Assert.Equal(3, panel.Items.Count(i => i.IsMarked));
        Click(w, At(list, w, new Point(200, list.RowRect(Header(panel, "Today"))!.Value.Center.Y)), RawInputModifiers.Control);
        Assert.Equal(2, panel.Items.Count(i => i.IsMarked));

        // the chevron folds the group away; its marks are kept; again opens it
        Click(w, At(list, w, new Point(12, list.RowRect(Header(panel, "2019"))!.Value.Center.Y)));
        Assert.True(Header(panel, "2019").IsCollapsed);
        Assert.DoesNotContain(panel.Items, i => i.FullName == "file10.txt");
        Assert.True(panel.CursorItem!.IsGroupHeader);
        Click(w, At(list, w, new Point(12, list.RowRect(Header(panel, "2019"))!.Value.Center.Y)));
        Assert.False(Header(panel, "2019").IsCollapsed);
        Assert.Equal(2, panel.Items.Count(i => i.IsMarked));
    }

    [AvaloniaFact]
    public async Task The_arrow_keys_fold_and_open_the_group_of_the_header()
    {
        var (w, vm, view, _, _) = await OpenGroupedAsync();
        var panel = vm.Left;
        panel.CursorItem = Header(panel, "2019");
        view.FocusList();
        await SettleAsync();
        Press(w, Key.Right); // already open: nothing
        Assert.False(Header(panel, "2019").IsCollapsed);
        Press(w, Key.Left);
        Assert.True(Header(panel, "2019").IsCollapsed);
        Assert.True(panel.CursorItem!.IsGroupHeader);
        Press(w, Key.Left);
        Assert.True(Header(panel, "2019").IsCollapsed);
        Press(w, Key.Right);
        Assert.False(Header(panel, "2019").IsCollapsed);
        Press(w, Key.Enter);
        Assert.True(Header(panel, "2019").IsCollapsed);
    }

    [AvaloniaFact]
    public async Task A_folded_group_can_be_selected_and_its_marks_come_back_when_it_opens()
    {
        var (w, vm, _, list, _) = await OpenGroupedAsync();
        var panel = vm.Left;
        panel.CursorItem = Header(panel, "2019");
        await panel.OpenCursorAsync(); // folded
        Assert.True(Header(panel, "2019").IsCollapsed);
        var row = list.RowRect(Header(panel, "2019"))!.Value;
        Click(w, At(list, w, new Point(200, row.Center.Y)));
        await panel.OpenCursorAsync(); // opened again
        Assert.Equal(["file10.txt", "file2.txt"], panel.Items.Where(i => i.IsMarked).Select(i => i.FullName).Order());
    }

    [AvaloniaFact]
    public async Task The_cursor_stays_in_view_with_the_taller_headers_all_the_way_down_and_up()
    {
        var folder = _fx.L("years");
        Directory.CreateDirectory(folder);
        for (var i = 0; i < 90; i++)
        {
            var path = Path.Combine(folder, $"f{i:000}.txt");
            File.WriteAllText(path, "x");
            File.SetLastWriteTime(path, new DateTime(2000 + (i / 3), 3, 3));
        }
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(folder));
        await vm.ExecuteAsync("nc_GroupByDate");
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        var list = view.GetVisualDescendants().OfType<DetailListControl>().First();
        var panel = vm.Left;
        Assert.True(panel.Items.Count(i => i.IsGroupHeader) > 20);
        view.FocusList();
        await SettleAsync();

        void CursorIsInView()
        {
            var row = list.RowRect(panel.CursorItem!)!.Value;
            Assert.True(row.Y >= list.HeaderHeight - 0.5, $"top {row.Y}");
            Assert.True(row.Bottom <= list.Bounds.Height + 0.5, $"bottom {row.Bottom} of {list.Bounds.Height}");
        }
        for (var i = 0; i < panel.Items.Count; i++)
        {
            CursorIsInView();
            Press(w, Key.Down);
        }
        Press(w, Key.End);
        await SettleAsync();
        CursorIsInView();
        Assert.Equal(list.MaxFirstRow, list.FirstRow);
        Assert.Same(panel.Items[^1], panel.CursorItem);
        var last = list.RowRect(panel.Items[^1])!.Value;
        Assert.True(last.Bottom <= list.Bounds.Height + 0.5);
        Assert.True(last.Bottom > list.Bounds.Height - list.RowHeight - DetailListControl.GroupGap); // the end sits at the bottom
        for (var i = 0; i < panel.Items.Count; i++)
        {
            Press(w, Key.Up);
            CursorIsInView();
        }
        Press(w, Key.PageDown);
        CursorIsInView();
        Press(w, Key.PageUp);
        CursorIsInView();

        // the wheel and the hit test agree on rows far down
        list.FirstRow = list.MaxFirstRow / 2;
        await SettleAsync();
        foreach (var item in panel.Items.Skip(list.FirstRow).Take(list.PageRows))
        {
            if (list.RowRect(item) is { } r && r.Bottom <= list.Bounds.Height)
            {
                Assert.Same(item, list.HitTest(r.Center));
            }
        }
    }

    [AvaloniaFact]
    public async Task The_brief_view_folds_and_selects_by_a_click_on_the_header_too()
    {
        var (w, vm, _, _, brief) = await OpenGroupedAsync();
        var panel = vm.Left;
        panel.ViewMode = PanelViewMode.Brief;
        await SettleAsync();
        Point Cell(FileItemViewModel item, double x) => At(brief, w, new Point(x, (panel.IndexOf(item) * brief.RowHeight) + (brief.RowHeight / 2)));
        var year = Header(panel, "2019");
        Assert.True(brief.IsOnChevron(new Point(12, (panel.IndexOf(year) * brief.RowHeight) + 5)));
        Assert.False(brief.IsOnChevron(new Point(120, (panel.IndexOf(year) * brief.RowHeight) + 5)));

        Click(w, Cell(year, 120));
        Assert.Equal(["file10.txt", "file2.txt"], panel.Items.Where(i => i.IsMarked).Select(i => i.FullName).Order());
        Assert.Same(Header(panel, "2019"), panel.CursorItem);
        Click(w, Cell(Header(panel, "2019"), 12));
        Assert.True(Header(panel, "2019").IsCollapsed);
        Assert.DoesNotContain(panel.Items, i => i.FullName == "file10.txt");
        Assert.Equal("2019 (2)", Header(panel, "2019").BriefName);
    }

    [AvaloniaFact]
    public async Task Single_click_open_never_folds_a_group_by_itself()
    {
        var (w, vm, _, list, _) = await OpenGroupedAsync();
        vm.Settings.SingleClickOpen = true;
        var panel = vm.Left;
        Click(w, At(list, w, new Point(200, list.RowRect(Header(panel, "2019"))!.Value.Center.Y)));
        Assert.False(Header(panel, "2019").IsCollapsed);
        Assert.Equal(2, panel.Items.Count(i => i.IsMarked));
    }

    [AvaloniaFact]
    public async Task The_headers_draw_and_a_frame_with_many_groups_costs_little()
    {
        var (w, vm, _, list, _) = await OpenGroupedAsync();
        var panel = vm.Left;
        panel.CursorItem = Header(panel, "2019");
        await SettleAsync();
        Assert.NotNull(w.CaptureRenderedFrame());
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "groups-detail.png"));
            await panel.OpenCursorAsync();
            await SettleAsync();
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "groups-detail-folded.png"));
            await panel.OpenCursorAsync();
            panel.ViewMode = PanelViewMode.Brief;
            await SettleAsync(4);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "groups-brief.png"));
            panel.ViewMode = PanelViewMode.Full;
            await SettleAsync(4);
        }

        var many = _fx.L("big");
        Directory.CreateDirectory(many);
        for (var i = 0; i < 3000; i++)
        {
            var path = Path.Combine(many, $"file{i}.txt");
            File.WriteAllBytes(path, []);
            File.SetLastWriteTime(path, new DateTime(1990 + (i % 30), 1 + (i % 12), 1 + (i % 27)));
        }
        await panel.NavigateAsync(VfsPath.Local(many));
        await vm.ExecuteAsync("nc_GroupByDate");
        await SettleAsync();
        Assert.True(panel.Items.Count(i => i.IsGroupHeader) >= 30);
        w.CaptureRenderedFrame();
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
        {
            list.InvalidateVisual();
            w.CaptureRenderedFrame();
        }
        var ms = sw.Elapsed.TotalMilliseconds / 10;
        output.WriteLine($"3,000 files in {panel.Items.Count(i => i.IsGroupHeader)} groups, a frame: {ms:0.0} ms");
        Assert.True(ms < 250, $"{ms} ms");
        list.FirstRow = list.MaxFirstRow;
        Assert.NotNull(list.HitTest(new Point(60, list.HeaderHeight + 4)));
    }

    private static string[] Headers(PanelViewModel panel) => [.. panel.Items.Where(i => i.IsGroupHeader).Select(i => i.Name)];

    private static string[] Members(PanelViewModel panel, string header) =>
        [.. panel.GroupItems(Header(panel, header)).Select(i => i.FullName)];

    [AvaloniaFact]
    public async Task Groups_by_size_ranges()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("empty.bin"), []);
        File.WriteAllBytes(_fx.L("two.bin"), new byte[2 * 1024 * 1024]);
        var panel = vm.Left;
        await panel.RefreshAsync();
        await vm.ExecuteAsync("nc_GroupByColumn Size");
        await SettleAsync();
        Assert.Equal("Size", panel.Grouping);
        Assert.Equal(["Folders", "Empty (0 bytes)", "Tiny", "Medium"], Headers(panel));
        Assert.Equal(["empty.bin"], Members(panel, "Empty (0 bytes)"));
        Assert.Equal(["two.bin"], Members(panel, "Medium"));
    }

    [AvaloniaFact]
    public async Task Groups_by_the_combination_of_tags()
    {
        var (_, vm) = await _fx.OpenAsync();
        var store = Core.Tags.TagStore.Current!; // the window's
        store.Toggle([VfsPath.Local(_fx.L("a.txt"))], "Work");
        store.Toggle([VfsPath.Local(_fx.L("b.log"))], "Work");
        store.Toggle([VfsPath.Local(_fx.L("b.log"))], "Urgent");
        var panel = vm.Left;
        panel.ToggleColumn("tags.names");
        panel.SetGrouping("custom:tags.names");
        await SettleAsync();
        Assert.Equal(["Folders", "Urgent, Work", "Work", "No tags"], Headers(panel));
        Assert.Equal(["a.txt"], Members(panel, "Work"));
        Assert.Equal(["b.log"], Members(panel, "Urgent, Work"));
        Assert.Equal(panel.Items.Count(i => i.Entry is not null), panel.Items.Where(i => i.Entry is not null).Select(i => i.FullName).Distinct().Count());

        store.Toggle([VfsPath.Local(_fx.L("a.txt"))], "Work"); // untagged: in "No tags" after the panels are refreshed
        await SettleAsync();
        Assert.Equal(["Folders", "Urgent, Work", "No tags"], Headers(panel));
        await WaitUntilAsync(() => panel.Items.Single(i => i.FullName == "a.txt").Custom is [""]);
    }

    [AvaloniaFact]
    public async Task Groups_by_a_background_field_once_its_values_arrive()
    {
        File.WriteAllText(_fx.L("three.txt"), "1\n2\n3\n");
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        await panel.RefreshAsync();
        panel.Items.Single(i => i.FullName == "a.txt").IsMarked = true;
        panel.SetGrouping("custom:text.lines"); // a field the panel does not show: loaded for the grouping
        await WaitUntilAsync(() => Headers(panel) is { Length: > 0 } h && !h.Contains("…"));
        await SettleAsync();
        Assert.Equal(["Folders", "1", "3"], Headers(panel));
        Assert.Equal(["three.txt"], Members(panel, "3"));
        Assert.True(panel.Items.Single(i => i.FullName == "a.txt").IsMarked);
        Assert.Empty(panel.ExtraColumns);
    }

    [AvaloniaFact]
    public async Task Groups_by_a_date_column_at_once()
    {
        DateTheFiles();
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        await panel.RefreshAsync();
        panel.SetGrouping("custom:file.modified");
        Assert.Equal(["Folders", "Today", "Yesterday", "2019", "2018"], Headers(panel));
    }

    [AvaloniaFact]
    public async Task Hiding_the_grouped_column_ends_the_grouping()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.ToggleColumn("file.created");
        Assert.Contains(panel.GroupableColumns, c => c.Key == "custom:file.created" && c.Header == "Created");
        panel.SetGrouping("custom:file.created");
        panel.ToggleColumn("file.created");
        await SettleAsync();
        Assert.Null(panel.Grouping);
        Assert.DoesNotContain(panel.Items, i => i.IsGroupHeader);
    }

    [AvaloniaFact]
    public async Task The_brief_view_groups_by_kind()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.ViewMode = PanelViewMode.Brief;
        await vm.ExecuteAsync("nc_GroupByType");
        await WaitUntilAsync(() => Headers(panel).Contains("Documents") || Headers(panel).Contains("Code"));
        Assert.Equal("custom:file.kind", panel.Grouping);
        Assert.DoesNotContain("…", Headers(panel));
        Assert.Equal("Folders", Headers(panel)[0]);
    }

    [AvaloniaFact]
    public async Task The_header_menu_shows_a_column_and_groups_by_the_one_under_the_pointer()
    {
        var (w, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel));
        var menu = view.HeaderMenu("Size");
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Created", "Modified", "Kind", "Version", "Comment", "Tags"], items.Take(6).Select(i => i.Header as string));
        Assert.All(items.Take(6), i => Assert.Equal(MenuItemToggleType.CheckBox, i.ToggleType));
        items[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.Equal(["file.created"], panel.ExtraColumns);
        Assert.True(view.HeaderMenu(null).Items.OfType<MenuItem>().First().IsChecked);

        var group = view.HeaderMenu("Size").Items.OfType<MenuItem>().Single(i => i.Header as string == "Group by this column");
        group.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.Equal("Size", panel.Grouping);
        Assert.True(view.HeaderMenu("Size").Items.OfType<MenuItem>().Single(i => i.Header as string == "Group by this column").IsChecked);
        Assert.DoesNotContain(view.HeaderMenu(null).Items.OfType<MenuItem>(), i => i.Header as string == "Group by this column");

        var none = view.HeaderMenu("Size").Items.OfType<MenuItem>().Single(i => i.Header as string == "No groups");
        none.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync();
        Assert.Null(panel.Grouping);
    }

    [AvaloniaFact]
    public async Task The_group_by_menu_lists_the_shown_columns()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.Left.ToggleColumn("tags.names");
        var headers = w.GroupByMenuItems().Select(i => i.Header as string).ToList();
        Assert.Equal("No groups", headers[0]);
        Assert.Contains("Tags", headers);
        Assert.Contains("Size", headers);
        Assert.Contains("Kind", headers); // the former "Type", also while not shown
        Assert.Equal(headers.Count, headers.Distinct().Count());
    }

    [AvaloniaFact]
    public async Task Hiding_a_sorted_column_does_not_keep_its_sorting_for_the_folder()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        var folder = panel.CurrentPath!;
        panel.ToggleColumn("file.created");
        panel.SetSortField("file.created");
        panel.ToggleColumn("file.created");
        Assert.Null(panel.State.SortField);
        Assert.Null(vm.FolderViews.Get(folder)!.SortField);
        await panel.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await panel.NavigateAsync(folder);
        await SettleAsync();
        Assert.Null(panel.State.SortField);
    }

    [AvaloniaFact]
    public async Task Grouping_by_kind_reads_nothing_in_the_background()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        await vm.ExecuteAsync("nc_GroupByType");
        await SettleAsync();
        var entry = panel.Items.First(i => i.FullName == "a.txt").Entry!;
        Assert.False(vm.ColumnValues.TryGet(entry, "file.kind", out _)); // computed at once, not loaded and grouped twice
        Assert.DoesNotContain("…", Headers(panel));
    }

    [AvaloniaFact]
    public async Task A_key_typed_in_another_case_still_groups_and_an_unknown_one_turns_grouping_off()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        await vm.ExecuteAsync("nc_GroupByColumn size");
        Assert.Equal("Size", panel.Grouping);
        Assert.DoesNotContain("…", Headers(panel));
        await vm.ExecuteAsync("nc_GroupByColumn Custom:file.kind");
        Assert.Equal("custom:file.kind", panel.Grouping);
        await vm.ExecuteAsync("nc_GroupByColumn nonsense");
        Assert.Null(panel.Grouping);
    }
}
