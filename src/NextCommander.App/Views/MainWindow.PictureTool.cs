using Avalonia.Controls;

namespace NextCommander.App.Views;

/// <summary>
/// The picture tool in place of the other panel, like the folder sizes (user's request, 6 December 2026): a title with
/// Maximize and Close above the view; Maximize moves the same view, its pictures and a running job, to a page of its own
/// with a tab, and Back into the panel puts it over the other panel again.
/// </summary>
public partial class MainWindow
{
    private Tools.PictureToolView? _panelPictureTool;
    private Tools.PictureToolView? _movingPictureTool;

    /// <summary>The picture tool shown over a panel (null: none; a maximized one is <see cref="PictureToolPage"/>).</summary>
    public Tools.PictureToolView? PanelPictureTool => _panelPictureTool;

    /// <summary>The picture tool maximized: a page of its own (null: not open).</summary>
    public Tools.PictureToolView? PictureToolPage { get; private set; }

    private void UpdatePictureToolHost()
    {
        if (_vm is null)
        {
            return;
        }
        if (_vm.PictureTool is not { } request || _vm.PictureToolSide is null)
        {
            PictureToolHost.IsVisible = false;
            if (_panelPictureTool is { } old && !ReferenceEquals(old, _movingPictureTool))
            {
                old.Release();
            }
            _panelPictureTool = null;
            PictureToolHost.Child = null;
            if (_page == WorkspacePage.Files)
            {
                ActiveView.FocusList();
            }
            return;
        }
        if (_panelPictureTool is { } shown && !ReferenceEquals(shown, _movingPictureTool))
        {
            shown.Release(); // the tool opened again for other pictures
        }
        if (PictureToolPage is not null)
        {
            ClosePictureToolPage(); // one picture tool at a time
        }
        var view = _movingPictureTool ?? NewPictureToolView(request);
        _panelPictureTool = view;
        PictureToolHost.Child = PictureToolChrome(view, page: false);
        PlacePictureToolHost();
        PictureToolHost.IsVisible = true;
        view.Focus();
    }

    /// <summary>Over the side the tool covers (also after the panels change from side by side to one above the other).</summary>
    private void PlacePictureToolHost()
    {
        if (_vm?.PictureToolSide is not { } side)
        {
            return;
        }
        var vertical = _vm.VerticalPanels;
        var onLeft = ReferenceEquals(side, _vm.LeftSide);
        Grid.SetColumn(PictureToolHost, vertical ? 0 : onLeft ? 0 : 2);
        Grid.SetRow(PictureToolHost, vertical ? (onLeft ? 0 : 2) : 0);
    }

    private Tools.PictureToolView NewPictureToolView(Tools.PictureToolRequest request)
    {
        var view = new Tools.PictureToolView(request);
        view.CloseRequested += (_, _) =>
        {
            if (ReferenceEquals(view, PictureToolPage))
            {
                ClosePictureToolPage();
            }
            else if (ReferenceEquals(view, _panelPictureTool))
            {
                _vm?.ClosePictureTool();
            }
        };
        return view;
    }

    private DockPanel PictureToolChrome(Tools.PictureToolView view, bool page) =>
        ToolChrome(view, "Picture tool", page, page ? RestorePictureTool : MaximizePictureTool, () =>
        {
            if (page)
            {
                ClosePictureToolPage();
            }
            else
            {
                _vm?.ClosePictureTool();
            }
        });

    /// <summary>Maximize: the same view moves to a page of its own with a tab; the panel is shown again.</summary>
    public void MaximizePictureTool()
    {
        if (_vm is null || _panelPictureTool is not { } view)
        {
            return;
        }
        _movingPictureTool = view;
        _vm.ClosePictureTool();
        _movingPictureTool = null;
        PictureToolPage = view;
        PictureToolPageHost.Child = PictureToolChrome(view, page: true);
        SelectPage(WorkspacePage.PictureTool);
    }

    /// <summary>Back into the panel: the view of the page over the other panel again, as it is.</summary>
    public void RestorePictureTool()
    {
        if (_vm is null || PictureToolPage is not { } view)
        {
            return;
        }
        PictureToolPage = null;
        PictureToolPageHost.Child = null;
        _page = WorkspacePage.Files;
        ApplyPage();
        _movingPictureTool = view;
        _vm.ShowPictureTool(view.Request);
        _movingPictureTool = null;
        view.Focus();
    }

    /// <summary>Closes the picture tool's page (a running job stops; what was saved stays).</summary>
    public void ClosePictureToolPage()
    {
        if (PictureToolPage is not { } view)
        {
            return;
        }
        view.Release();
        PictureToolPage = null;
        PictureToolPageHost.Child = null;
        var wasShown = _page == WorkspacePage.PictureTool;
        ApplyPage();
        if (wasShown)
        {
            ActiveView.FocusList();
        }
    }
}
