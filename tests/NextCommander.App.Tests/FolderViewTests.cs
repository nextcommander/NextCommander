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
        panel.SetGrouping(PanelGrouping.Type);
        panel.ViewMode = PanelViewMode.Brief;
        await SettleAsync();
        Assert.Equal("big", panel.Items.First(i => !i.IsParent && i.GroupKey is null).Name);

        await panel.NavigateAsync(b); // never changed: the defaults
        await SettleAsync();
        Assert.Equal(SortColumn.Name, panel.State.SortColumn);
        Assert.False(panel.State.SortDescending);
        Assert.Equal(PanelGrouping.None, panel.Grouping);
        Assert.Equal(PanelViewMode.Full, panel.ViewMode);

        await panel.NavigateAsync(a); // its own view again
        await SettleAsync();
        Assert.Equal(SortColumn.Size, panel.State.SortColumn);
        Assert.True(panel.State.SortDescending);
        Assert.Equal(PanelGrouping.Type, panel.Grouping);
        Assert.Equal(PanelViewMode.Brief, panel.ViewMode);
        Assert.Equal(1, vm.FolderViews.Count);

        // Show > Forget this folder's view: the defaults
        await vm.ExecuteAsync("nc_ForgetFolderView");
        await SettleAsync();
        Assert.Equal(SortColumn.Name, panel.State.SortColumn);
        Assert.Equal(PanelViewMode.Full, panel.ViewMode);
        Assert.Equal(PanelGrouping.None, panel.Grouping);
        Assert.Equal(0, vm.FolderViews.Count);
        Assert.NotNull(w);
    }

    [AvaloniaFact]
    public async Task A_dragged_column_width_is_kept_for_the_folder()
    {
        var (w, vm) = await _fx.OpenAsync();
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        await panel.NavigateAsync(a);
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel));
        var grid = view.FindControl<DataGrid>("Grid")!;
        var size = grid.Columns.First(c => (string?)c.Tag == "Size");
        var standard = size.Width.Value;

        // a width the program sets is not the user's
        size.Width = new DataGridLength(standard + 50);
        view.RecordDraggedWidths();
        Assert.Equal(0, vm.FolderViews.Count);

        // a drag: the header pressed, the width changed, the pointer released
        view.BeginColumnDrag();
        size.Width = new DataGridLength(201);
        view.RecordDraggedWidths();
        Assert.Equal(201, vm.FolderViews.Get(a)!.Widths["Size"]);

        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.Equal(standard, size.Width.Value); // the options' width elsewhere
        await panel.NavigateAsync(a);
        await SettleAsync();
        Assert.Equal(201, size.Width.Value);

        // the options' Forget all
        vm.FolderViews.Clear();
        Assert.Equal(0, vm.FolderViews.Count);
    }

    /// <summary>Drags the right edge of a column's header by <paramref name="by"/> pixels with the mouse.</summary>
    private static async Task DragEdgeAsync(Window w, DataGrid grid, DataGridColumn column, double by)
    {
        var header = grid.GetVisualDescendants().OfType<DataGridColumnHeader>()
            .First(h => h.IsEffectivelyVisible && h.Content?.ToString() == column.Header?.ToString());
        var edge = header.TranslatePoint(new Avalonia.Point(header.Bounds.Width - 2, header.Bounds.Height / 2), w)!.Value;
        w.MouseMove(edge);
        w.MouseDown(edge, Avalonia.Input.MouseButton.Left);
        w.MouseMove(edge + new Avalonia.Point(by / 2, 0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        w.MouseMove(edge + new Avalonia.Point(by, 0), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        w.MouseUp(edge + new Avalonia.Point(by, 0), Avalonia.Input.MouseButton.Left);
        await SettleAsync();
    }

    [AvaloniaFact]
    public async Task Dragging_the_edge_of_the_filling_name_column_is_kept_too()
    {
        var (w, vm) = await _fx.OpenAsync();
        w.Width = 2000;
        var (a, b) = MakeFolders();
        var panel = vm.Left;
        Assert.True(vm.Settings.FitColumnsToWidth);
        await panel.NavigateAsync(a);
        await SettleAsync();
        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel));
        var grid = view.FindControl<DataGrid>("Grid")!;
        var name = grid.Columns.First(c => (string?)c.Tag == "Name");
        var size = grid.Columns.First(c => (string?)c.Tag == "Size");
        var drawn = name.ActualWidth;

        // a fixed column dragged: the name column keeps filling the width
        await DragEdgeAsync(w, grid, size, -30);
        Assert.Equal(size.Width.Value, vm.FolderViews.Get(a)!.Widths["Size"]);
        Assert.False(vm.FolderViews.Get(a)!.Widths.ContainsKey("Name"));

        // the name column's own edge: kept as its width
        await DragEdgeAsync(w, grid, name, -60);
        var kept = vm.FolderViews.Get(a)!.Widths["Name"];
        Assert.InRange(kept, drawn - 70, drawn - 50);

        await panel.NavigateAsync(b);
        await SettleAsync();
        Assert.True(name.Width.IsStar); // filling elsewhere
        await panel.NavigateAsync(a);
        await SettleAsync();
        Assert.True(name.Width.IsAbsolute);
        Assert.Equal(kept, name.Width.Value);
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
