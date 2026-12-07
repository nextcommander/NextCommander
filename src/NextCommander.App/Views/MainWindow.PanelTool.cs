using Avalonia.Controls;

namespace NextCommander.App.Views;

/// <summary>
/// A tool in place of the other panel, like the folder sizes (user's requests, 6 December 2026: the picture tool, then
/// the map of photos): a title with Maximize and Close above the view; Maximize moves the same view, with what it
/// holds and does, to a page of its own with a tab, and Back into the panel puts it over the other panel again. One
/// such tool at a time.
/// </summary>
public partial class MainWindow
{
    private Tools.IPanelTool? _panelTool;
    private Tools.IPanelTool? _movingTool;

    /// <summary>The tool shown over a panel (null: none; a maximized one is <see cref="ToolPage"/>).</summary>
    public Tools.IPanelTool? PanelTool => _panelTool;

    /// <summary>The tool maximized: a page of its own (null: not open).</summary>
    public Tools.IPanelTool? ToolPage { get; private set; }

    private void UpdatePanelToolHost()
    {
        if (_vm is null)
        {
            return;
        }
        if (_vm.PanelTool is not { } request || _vm.PanelToolSide is null)
        {
            PanelToolHost.IsVisible = false;
            if (_panelTool is { } old && !ReferenceEquals(old, _movingTool))
            {
                old.Release();
            }
            _panelTool = null;
            PanelToolHost.Child = null;
            if (_page == WorkspacePage.Files)
            {
                ActiveView.FocusList();
            }
            return;
        }
        if (_panelTool is { } shown && !ReferenceEquals(shown, _movingTool))
        {
            shown.Release(); // another tool, or the same for other files
        }
        if (ToolPage is not null && !ReferenceEquals(ToolPage, _movingTool))
        {
            CloseToolPage(); // one tool at a time
        }
        var view = _movingTool ?? NewPanelTool(request);
        _panelTool = view;
        PanelToolHost.Child = ToolChrome(view, page: false);
        PlacePanelToolHost();
        PanelToolHost.IsVisible = true;
        ((Control)view).Focus();
    }

    /// <summary>Over the side the tool covers (also after the panels change from side by side to one above the other).</summary>
    private void PlacePanelToolHost()
    {
        if (_vm?.PanelToolSide is not { } side)
        {
            return;
        }
        var vertical = _vm.VerticalPanels;
        var onLeft = ReferenceEquals(side, _vm.LeftSide);
        Grid.SetColumn(PanelToolHost, vertical ? 0 : onLeft ? 0 : 2);
        Grid.SetRow(PanelToolHost, vertical ? (onLeft ? 0 : 2) : 0);
    }

    /// <summary>
    /// A file a tool shows in the panel (the map of photos): the files page first when the tool is maximized, then the
    /// panel gets the focus with its cursor on the file and is marked for a moment (7 December 2026: on the files page
    /// nothing seemed to happen when the photo was already in the panel's folder).
    /// </summary>
    private async Task ShowFoundFileAsync(Func<Core.Vfs.VfsEntry, Task> goToFile, Core.Vfs.VfsEntry entry)
    {
        if (_page != WorkspacePage.Files)
        {
            SelectPage(WorkspacePage.Files);
        }
        await goToFile(entry);
        ActiveView.FocusList();
        ActiveView.Flash();
    }

    private Tools.IPanelTool NewPanelTool(object request)
    {
        Tools.IPanelTool view = request switch
        {
            Tools.PictureToolRequest pictures => new Tools.PictureToolView(pictures),
            Tools.PhotoMapRequest photos => new Tools.PhotoMapView(photos with { GoToFile = entry => ShowFoundFileAsync(photos.GoToFile, entry) }),
            Tools.DiskCleanupRequest cleanup => new Tools.DiskCleanupView(cleanup with { GoToFile = entry => ShowFoundFileAsync(cleanup.GoToFile, entry) }),
            _ => throw new ArgumentException("Not a tool of the panel: " + request.GetType().Name, nameof(request)),
        };
        view.CloseRequested += (_, _) => CloseTool(view);
        return view;
    }

    private void CloseTool(Tools.IPanelTool view)
    {
        if (ReferenceEquals(view, ToolPage))
        {
            CloseToolPage();
        }
        else if (ReferenceEquals(view, _panelTool))
        {
            _vm?.ClosePanelTool();
        }
    }

    private DockPanel ToolChrome(Tools.IPanelTool view, bool page) =>
        ToolChrome((Control)view, view.ToolName, page, page ? RestoreTool : MaximizeTool, () => CloseTool(view));

    /// <summary>Maximize: the same view moves to a page of its own with a tab; the panel is shown again.</summary>
    public void MaximizeTool()
    {
        if (_vm is null || _panelTool is not { } view)
        {
            return;
        }
        _movingTool = view;
        _vm.ClosePanelTool();
        _movingTool = null;
        ToolPage = view;
        ToolPageHost.Child = ToolChrome(view, page: true);
        SelectPage(WorkspacePage.Tool);
    }

    /// <summary>Back into the panel: the view of the page over the other panel again, as it is.</summary>
    public void RestoreTool()
    {
        if (_vm is null || ToolPage is not { } view)
        {
            return;
        }
        ToolPage = null;
        ToolPageHost.Child = null;
        _page = WorkspacePage.Files;
        ApplyPage();
        _movingTool = view;
        _vm.ShowPanelTool(view.Request);
        _movingTool = null;
        ((Control)view).Focus();
    }

    /// <summary>Closes the tool's page (work in progress stops; what was done stays).</summary>
    public void CloseToolPage()
    {
        if (ToolPage is not { } view)
        {
            return;
        }
        view.Release();
        ToolPage = null;
        ToolPageHost.Child = null;
        var wasShown = _page == WorkspacePage.Tool;
        ApplyPage();
        if (wasShown)
        {
            ActiveView.FocusList();
        }
    }
}
