using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Views;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Each folder keeps its own sorting, view mode, grouping and column widths (user's request, 8 December 2026).</summary>
public sealed class FolderViewTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private (VfsPath A, VfsPath B) MakeFolders()
    {
        var a = _fx.L("photos");
        var b = _fx.L("music");
        Directory.CreateDirectory(a);
        Directory.CreateDirectory(b);
        File.WriteAllText(Path.Combine(a, "small.txt"), "1");
        File.WriteAllText(Path.Combine(a, "big.txt"), new string('x', 5000));
        File.WriteAllText(Path.Combine(b, "x.txt"), "1");
        return (VfsPath.Local(a), VfsPath.Local(b));
    }

    [AvaloniaFact]
    public async Task Every_folder_keeps_its_view_and_others_show_the_defaults()
    {
        var (w, vm) = await _fx.OpenAsync();
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        await panel.NavigateAsync(a);
        panel.SetSort(SortColumn.Size); // biggest first
        panel.SetGrouping(GroupKeys.Kind);
        panel.ViewMode = PanelViewMode.Brief;
        await SettleAsync();
        Assert.Equal("big", panel.Items.First(i => !i.IsParent && i.GroupKey is null).Name);

        await panel.NavigateAsync(b); // never changed: the defaults
        await SettleAsync();
        Assert.Equal(SortColumn.Name, panel.State.SortColumn);
        Assert.False(panel.State.SortDescending);
        Assert.Null(panel.Grouping);
        Assert.Equal(PanelViewMode.Full, panel.ViewMode);

        await panel.NavigateAsync(a); // its own view again
        await SettleAsync();
        Assert.Equal(SortColumn.Size, panel.State.SortColumn);
        Assert.True(panel.State.SortDescending);
        Assert.Equal(GroupKeys.Kind, panel.Grouping);
        Assert.Equal(PanelViewMode.Brief, panel.ViewMode);
        Assert.Equal(1, vm.FolderViews.Count);

        // Show > Forget this folder's view: the defaults
        await vm.ExecuteAsync("nc_ForgetFolderView");
        await SettleAsync();
        Assert.Equal(SortColumn.Name, panel.State.SortColumn);
        Assert.Equal(PanelViewMode.Full, panel.ViewMode);
        Assert.Null(panel.Grouping);
        Assert.Equal(0, vm.FolderViews.Count);
        Assert.NotNull(w);
    }

    [AvaloniaFact]
    public async Task A_shown_column_is_kept_per_folder()
    {
        var (w, vm) = await _fx.OpenAsync();
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        panel.ChooseColumnSet(string.Empty);
        await panel.NavigateAsync(a);
        panel.ToggleColumn("file.created");
        await SettleAsync();
        var list = ListOf(w, panel);
        Assert.Contains(list.Columns!, c => c.Key == "custom:file.created" && c.Header == "Created");
        Assert.Equal(["file.created"], panel.ExtraColumns);
        await WaitUntilAsync(() => panel.Items.Single(i => i.FullName == "big.txt").Custom is [{ Length: > 1 }]);

        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.DoesNotContain(list.Columns!, c => c.Key == "custom:file.created");
        Assert.Empty(panel.ExtraColumns);

        await panel.NavigateAsync(a);
        await SettleAsync();
        Assert.Contains(list.Columns!, c => c.Key == "custom:file.created");

        panel.ToggleColumn("file.created"); // hidden again
        await SettleAsync();
        Assert.DoesNotContain(list.Columns!, c => c.Key == "custom:file.created");
        Assert.Empty(vm.FolderViews.Get(a)!.Columns);
    }

    [AvaloniaFact]
    public async Task A_column_in_the_set_and_the_folder_shows_once()
    {
        var (w, vm) = await _fx.OpenAsync();
        var (a, _) = MakeFolders();
        vm.Settings.ColumnSets.Add(new Core.Columns.ColumnSet { Name = "Dates", Columns = [new Core.Columns.ColumnSpec { Field = "file.created", Header = "Born" }] });
        var panel = vm.Left;
        panel.ChooseColumnSet("Dates");
        await panel.NavigateAsync(a);
        panel.ToggleColumn("file.created");
        await SettleAsync();
        var list = ListOf(w, panel);
        Assert.Single(list.Columns!, c => c.Key == "custom:file.created");
        Assert.Equal("Born", list.Columns!.Single(c => c.Key == "custom:file.created").Header);
    }

    /// <summary>Drags the right edge of a column's header by <paramref name="by"/> pixels with the mouse.</summary>
    private static async Task DragEdgeAsync(Window w, Controls.DetailListControl list, string key, double by)
    {
        var index = list.Columns!.Select((c, i) => (c, i)).First(t => t.c.Key == key).i;
        var edge = list.TranslatePoint(new Avalonia.Point(list.ColumnRect(index)!.Value.Right, 5), w)!.Value;
        w.MouseMove(edge);
        w.MouseDown(edge, Avalonia.Input.MouseButton.Left);
        w.MouseMove(edge + new Avalonia.Point(by / 2, 0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        w.MouseMove(edge + new Avalonia.Point(by, 0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        w.MouseUp(edge + new Avalonia.Point(by, 0), Avalonia.Input.MouseButton.Left);
        await SettleAsync();
    }

    private static Controls.DetailListControl ListOf(Window w, ViewModels.PanelViewModel panel) =>
        w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel))
            .GetVisualDescendants().OfType<Controls.DetailListControl>().First();

    [AvaloniaFact]
    public async Task A_dragged_column_width_is_kept_for_the_folder()
    {
        var (w, vm) = await _fx.OpenAsync();
        w.Width = 1400;
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        panel.ChooseColumnSet(string.Empty); // no automatic media columns for these folder names
        await panel.NavigateAsync(a);
        await SettleAsync();
        var list = ListOf(w, panel);
        var standard = list.ColumnWidthOf("Size");
        Assert.Equal(0, vm.FolderViews.Count); // the program's own widths are not the user's

        await DragEdgeAsync(w, list, "Size", -29);
        Assert.Equal(standard - 29, vm.FolderViews.Get(a)!.Widths["Size"]);

        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.Equal(standard, list.ColumnWidthOf("Size")); // the options' width elsewhere
        await panel.NavigateAsync(a);
        await SettleAsync();
        Assert.Equal(standard - 29, list.ColumnWidthOf("Size"));

        // the options' Forget all
        vm.FolderViews.Clear();
        Assert.Equal(0, vm.FolderViews.Count);
    }

    [AvaloniaFact]
    public async Task Dragging_the_edge_of_the_filling_name_column_is_kept_too()
    {
        var (w, vm) = await _fx.OpenAsync();
        w.Width = 2000;
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        panel.ChooseColumnSet(string.Empty);
        Assert.True(vm.Settings.FitColumnsToWidth);
        await panel.NavigateAsync(a);
        await SettleAsync();
        var list = ListOf(w, panel);
        var drawn = list.ColumnWidthOf("Name");

        // a fixed column dragged: the name column keeps filling the width
        await DragEdgeAsync(w, list, "Size", -30);
        Assert.Equal(list.ColumnWidthOf("Size"), vm.FolderViews.Get(a)!.Widths["Size"]);
        Assert.False(vm.FolderViews.Get(a)!.Widths.ContainsKey("Name"));

        // the name column's own edge: kept as its width
        await DragEdgeAsync(w, list, "Name", -60);
        var kept = vm.FolderViews.Get(a)!.Widths["Name"];
        Assert.InRange(kept, drawn - 10 - 70, drawn + 30 - 50);

        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.True(list.Columns!.First(c => c.Key == "Name").IsStar); // filling elsewhere
        await panel.NavigateAsync(a);
        await SettleAsync();
        Assert.False(list.Columns!.First(c => c.Key == "Name").IsStar);
        Assert.Equal(kept, list.ColumnWidthOf("Name"));
    }

    [AvaloniaFact]
    public async Task Turned_off_the_view_stays_with_the_tab()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.RememberFolderViews = false;
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        await panel.NavigateAsync(a);
        panel.SetSort(SortColumn.Size);
        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.Equal(SortColumn.Size, panel.State.SortColumn);
        Assert.Equal(0, vm.FolderViews.Count);
    }
}
