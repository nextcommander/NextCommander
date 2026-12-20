using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Views;

/// <summary>One side of the window: tab strip + the active tab's file panel.</summary>
public partial class PanelSideView : UserControl
{
    private static readonly (string Header, string Command)[] s_tabMenu =
    [
        ("New tab", "nc_OpenNewTab"),
        ("Also open in other panel", "nc_OpenTabInOther"),
        ("Rename...", "nc_RenameTab"),
        ("Lock / unlock", "nc_LockTab"),
        ("Locked (folder can change, resets on return)", "nc_LockTabResettable"),
        ("Move left", "nc_MoveTabLeft"),
        ("Move right", "nc_MoveTabRight"),
        ("-", ""),
        ("Close", "nc_CloseCurrentTab"),
        ("Close others", "nc_CloseAllTabs"),
        ("Close duplicates", "nc_CloseDuplicateTabs"),
        ("Reopen last closed", "nc_RestoreLastClosedTab"),
        ("Closed tabs...", "nc_ShowClosedTabs"),
        ("-", ""),
        ("Save tabs...", "nc_SaveTabs"),
        ("Load tabs...", "nc_LoadTabs"),
    ];

    public PanelSideView()
    {
        InitializeComponent();
        PaneSplitter.DragCompleted += (_, _) => KeepSplitShare();
        TabStrip.AddHandler(Button.ClickEvent, OnTabClick);
        TabStrip.AddHandler(PointerReleasedEvent, OnTabPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        TabStrip.AddHandler(PointerPressedEvent, OnTabPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        TabStrip.AddHandler(PointerMovedEvent, OnTabPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        TabStrip.AddHandler(PointerCaptureLostEvent, (_, _) =>
        {
            if (_dragging)
            {
                EndDrag();
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        TabStrip.ContextMenu = BuildTabMenu();
        TabStripHost.PointerWheelChanged += (_, e) =>
        {
            if (Side is { } side && e.Delta.Y != 0)
            {
                side.ActivateRelative(e.Delta.Y > 0 ? -1 : 1);
                e.Handled = true;
            }
        };
        TabStrip.DoubleTapped += (_, e) =>
        {
            if (Side is { Settings.DoubleClickClosesTab: true } side && TabOf(e.Source) is { } tab)
            {
                side.CloseTab(tab);
                e.Handled = true;
            }
        };
        DataContextChanged += (_, _) =>
        {
            if (_side is not null)
            {
                _side.PropertyChanged -= OnSidePropertyChanged;
            }
            _side = Side;
            if (_side is not null)
            {
                _side.PropertyChanged += OnSidePropertyChanged;
            }
            ApplyTabLayout();
            ApplySplit();
        };
        NewTabButton.Click += (_, _) =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            CommandRequested?.Invoke(this, "nc_OpenNewTab");
        };
        PreviousTabButton.Click += (_, _) => StepTab(-1);
        NextTabButton.Click += (_, _) => StepTab(1);
        TabScroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty)
            {
                UpdateTabArrows();
            }
        };
        FilePanel.Activated += (_, _) =>
        {
            Side?.FocusPane(Side.FirstPane);
            Activated?.Invoke(this, EventArgs.Empty);
        };
        // The tabs go between the drive line and the path line: move the strip into the panel.
        Root.Children.Remove(TabStripHost);
        TabStripHost[!DataContextProperty] = this[!DataContextProperty];
        FilePanel.TabSlot.Child = TabStripHost;
    }

    private TabSideViewModel? _side;
    private FilePanelView? _filePanel2;

    /// <summary>Raised when the second file panel is made (the side was split for the first time): the window wires it like the first.</summary>
    public event EventHandler<FilePanelView>? PanelCreated;

    /// <summary>
    /// The second file panel of a split side, made the first time it is needed (6 December 2026: made with every side, though
    /// hidden while the side is not split, it cost ~9 ms per side at the start).
    /// </summary>
    private FilePanelView FilePanel2 => _filePanel2 ??= CreateSecondPanel();

    private FilePanelView CreateSecondPanel()
    {
        var panel = new FilePanelView { IsVisible = false };
        panel[!DataContextProperty] = new Avalonia.Data.Binding(nameof(TabSideViewModel.SecondPane));
        panel.Activated += (_, _) =>
        {
            Side?.FocusPane(Side.SecondPane);
            Activated?.Invoke(this, EventArgs.Empty);
        };
        PaneGrid.Children.Add(panel);
        _filePanel2 = panel;
        PanelCreated?.Invoke(this, panel);
        return panel;
    }

    /// <summary>The file panel of the side's active tab (of a split side: the one that has the focus).</summary>
    public FilePanelView Panel => _side is { SecondPane: { } second } && ReferenceEquals(_side.ActiveTab, second) ? FilePanel2 : FilePanel;

    /// <summary>Both file panels of the side (the second shows something only while the side is split).</summary>
    public IReadOnlyList<FilePanelView> Panels => _filePanel2 is { } second ? [FilePanel, second] : [FilePanel];

    /// <summary>The file panel showing <paramref name="tab"/>, or null when it is not shown.</summary>
    public FilePanelView? PanelOf(PanelViewModel tab) =>
        _side is null ? null : ReferenceEquals(_side.FirstPane, tab) ? FilePanel : ReferenceEquals(_side.SecondPane, tab) ? FilePanel2 : null;

    /// <summary>The first panel's share after the splitter was dragged, kept by the side (and saved with the settings).</summary>
    private void KeepSplitShare()
    {
        if (_side is null || _side.SecondPane is null || _side.Split == SideSplit.None)
        {
            return;
        }
        var sideBySide = _side.Split == SideSplit.SideBySide;
        var first = sideBySide ? PaneGrid.ColumnDefinitions[0].ActualWidth : PaneGrid.RowDefinitions[0].ActualHeight;
        var second = sideBySide ? PaneGrid.ColumnDefinitions[2].ActualWidth : PaneGrid.RowDefinitions[2].ActualHeight;
        if (first + second > 0)
        {
            _side.SplitPercent = Math.Round(first * 100 / (first + second), 1);
        }
    }

    /// <summary>One file panel, or two side by side / one above the other with a splitter between.</summary>
    private void ApplySplit()
    {
        var split = _side?.SecondPane is null ? SideSplit.None : _side.Split;
        var two = split != SideSplit.None;
        var sideBySide = split == SideSplit.SideBySide;
        PaneSplitter.IsVisible = two;
        if (two || _filePanel2 is not null)
        {
            FilePanel2.IsVisible = two;
        }
        // the grid keeps its three rows and three columns, only their sizes change (removing and adding definitions
        // crashed a later layout pass: see ShowPreview)
        GridLength[] alone = [new(1, GridUnitType.Star), new(0), new(0)];
        var share = _side?.SplitPercent ?? 50;
        GridLength[] halves = [new(share, GridUnitType.Star), new(6), new(100 - share, GridUnitType.Star)];
        for (var i = 0; i < 3; i++)
        {
            PaneGrid.ColumnDefinitions[i].Width = two && sideBySide ? halves[i] : alone[i];
            PaneGrid.RowDefinitions[i].Height = two && !sideBySide ? halves[i] : alone[i];
        }
        PaneSplitter.ResizeDirection = sideBySide ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        var index = 0;
        foreach (var child in _filePanel2 is { } second ? new Control[] { FilePanel, PaneSplitter, second } : [FilePanel, PaneSplitter])
        {
            var used = two ? index : 0;
            Grid.SetColumn(child, sideBySide ? used : 0);
            Grid.SetRow(child, sideBySide ? 0 : used);
            index++;
        }
    }

    /// <summary>The tool shown in place of the file panel (null: the file panel).</summary>
    public Control? Overlay => OverlayHost.Content as Control;

    /// <summary>Shows a tool (the connection manager) in place of the file panel until <see cref="HideOverlay"/>.</summary>
    public void ShowOverlay(Control content)
    {
        OverlayHost.Content = content;
        OverlayHost.IsVisible = true;
        PaneGrid.IsVisible = false;
    }

    /// <summary>The file panel again (focused).</summary>
    public void HideOverlay()
    {
        OverlayHost.Content = null;
        OverlayHost.IsVisible = false;
        PaneGrid.IsVisible = true;
        Panel.FocusList();
    }

    /// <summary>The control sharing the side with the file list (the Quick View; null: none).</summary>
    public Control? Preview => PreviewHost.Content as Control;

    /// <summary>Whether the preview is right of the file list (else below it).</summary>
    public bool PreviewIsRight { get; private set; }

    /// <summary>The share of the side the preview takes now (the splitter moves it).</summary>
    public double PreviewRatio
    {
        get
        {
            if (Preview is null)
            {
                return 0;
            }
            var defs = PreviewIsRight ? SplitGrid.ColumnDefinitions.Select(c => c.ActualWidth).ToArray() : SplitGrid.RowDefinitions.Select(r => r.ActualHeight).ToArray();
            var total = defs[0] + defs[2];
            return total > 0 ? defs[2] / total : 0;
        }
    }

    /// <summary>
    /// Shows a control below or right of the file list (the Quick View, the user's request, 23 November 2026), taking
    /// <paramref name="ratio"/> of the side, with a splitter between; null: the file list alone again.
    /// </summary>
    public void ShowPreview(Control? content, bool right, double ratio)
    {
        PreviewHost.Content = content;
        PreviewHost.IsVisible = content is not null;
        PreviewSplitter.IsVisible = content is not null;
        PreviewIsRight = right;
        // the grid keeps its three rows and three columns; only their sizes change (unused ones 0)
        GridLength[] alone = [new(1, GridUnitType.Star), new(0), new(0)];
        GridLength[] sizes = alone;
        if (content is not null)
        {
            ratio = Math.Clamp(ratio, 0.15, 0.85);
            sizes = [new(1 - ratio, GridUnitType.Star), new(5), new(ratio, GridUnitType.Star)];
        }
        for (var i = 0; i < 3; i++)
        {
            SplitGrid.RowDefinitions[i].Height = content is not null && !right ? sizes[i] : alone[i];
            SplitGrid.ColumnDefinitions[i].Width = content is not null && right ? sizes[i] : alone[i];
        }
        foreach (var (control, index) in new (Control, int)[] { (FileArea, 0), (PreviewSplitter, 1), (PreviewHost, 2) })
        {
            var used = content is not null || index == 0 ? index : 0;
            Grid.SetRow(control, right ? 0 : used);
            Grid.SetColumn(control, right ? used : 0);
        }
        PreviewSplitter.ResizeDirection = right ? GridResizeDirection.Columns : GridResizeDirection.Rows;
    }

    private void OnSidePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TabSideViewModel.TabsMultiline))
        {
            ApplyTabLayout();
        }
        else if (e.PropertyName == nameof(TabSideViewModel.ActiveTab))
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(BringActiveTabIntoView, Avalonia.Threading.DispatcherPriority.Loaded);
        }
        else if (e.PropertyName is nameof(TabSideViewModel.Split) or nameof(TabSideViewModel.SecondPane) or nameof(TabSideViewModel.SplitPercent))
        {
            ApplySplit();
        }
    }

    /// <summary>Folder tabs: one scrolling row, or rows wrapping at the panel width.</summary>
    private void ApplyTabLayout()
    {
        var multiline = Side?.TabsMultiline == true;
        TabScroll.HorizontalScrollBarVisibility = multiline ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
            : Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden;
        TabStrip.Classes.Set("multiline", multiline);
        UpdateTabArrows();
    }

    /// <summary>
    /// The &lt; &gt; buttons beside the new tab button, shown while the tabs of one row do not fit (user's request,
    /// 13 December 2026): they make the previous / next tab active, which scrolls it into view.
    /// </summary>
    private void UpdateTabArrows()
    {
        var overflows = Side?.TabsMultiline != true && TabScroll.Extent.Width > TabScroll.Viewport.Width + 1;
        PreviousTabButton.IsVisible = overflows;
        NextTabButton.IsVisible = overflows;
    }

    /// <summary>The tab arrows show (tests).</summary>
    internal bool TabArrowsShown => PreviousTabButton.IsVisible;

    /// <summary>The previous (-1) or next (1) tab of this side made active, as the arrows do.</summary>
    internal void StepTab(int delta)
    {
        if (Side is not { } side)
        {
            return;
        }
        Activated?.Invoke(this, EventArgs.Empty);
        side.ActivateRelative(delta);
        BringActiveTabIntoView();
    }

    /// <summary>The active tab scrolled into the visible part of the strip.</summary>
    private void BringActiveTabIntoView()
    {
        if (Side?.ActiveTab is { } tab && TabStrip.ContainerFromItem(tab) is Control container)
        {
            var left = container.TranslatePoint(new Point(0, 0), TabStrip)?.X ?? 0;
            var right = left + container.Bounds.Width;
            var offset = TabScroll.Offset.X;
            if (left < offset)
            {
                TabScroll.Offset = TabScroll.Offset.WithX(left);
            }
            else if (right > offset + TabScroll.Viewport.Width)
            {
                TabScroll.Offset = TabScroll.Offset.WithX(right - TabScroll.Viewport.Width);
            }
        }
    }

    /// <summary>The strip's scroll position (tests).</summary>
    internal double TabScrollOffset => TabScroll.Offset.X;

    public TabSideViewModel? Side => DataContext as TabSideViewModel;

    /// <summary>The user clicked this side (tab strip or panel).</summary>
    public event EventHandler? Activated;

    /// <summary>A tab command (nc_*) for the active tab of this side.</summary>
    public event EventHandler<string>? CommandRequested;

    private ContextMenu BuildTabMenu()
    {
        var menu = new ContextMenu();
        foreach (var (header, command) in s_tabMenu)
        {
            if (header == "-")
            {
                menu.Items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = header, Tag = command };
            item.Click += (_, _) => CommandRequested?.Invoke(this, command);
            menu.Items.Add(item);
        }
        // the icons of the commands, made on every opening (the icon pack may have changed); Opening does not come when
        // the menu is opened in code, Opened does
        menu.Opening += (_, _) => PrepareTabMenu(menu);
        menu.Opened += (_, _) => PrepareTabMenu(menu);
        return menu;
    }

    /// <summary>Tells whether a folder is on a server that can be disconnected (the window sets it).</summary>
    public Func<Core.Vfs.VfsPath?, bool>? IsRemote { get; set; }

    private const string DisconnectTag = "tabdisconnect";

    /// <summary>
    /// The tab's menu: Disconnect first and a line after it while the tab is on a server (user's request, 13 December
    /// 2026), then the tab commands.
    /// </summary>
    internal void PrepareTabMenu(ContextMenu menu)
    {
        foreach (var old in menu.Items.OfType<Control>().Where(c => c.Classes.Contains(DisconnectTag)).ToList())
        {
            menu.Items.Remove(old);
        }
        if (IsRemote?.Invoke(Side?.ActiveTab.CurrentPath) == true)
        {
            var disconnect = new MenuItem { Header = "Disconnect", Tag = "nc_FtpDisconnect", Classes = { DisconnectTag } };
            disconnect.Click += (_, _) =>
            {
                Activated?.Invoke(this, EventArgs.Empty); // the command acts on the active side's panel
                CommandRequested?.Invoke(this, "nc_FtpDisconnect");
            };
            menu.Items.Insert(0, disconnect);
            menu.Items.Insert(1, new Separator { Classes = { DisconnectTag } });
        }
        SetIcons(menu);
    }

    /// <summary>The tab strip's menu (tests).</summary>
    internal ContextMenu? TabMenu => TabStrip.ContextMenu;

    private void SetIcons(ContextMenu menu)
    {
        var show = Side?.Settings.ShowMenuIcons != false;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            item.Icon = show && item.Tag is string command ? Services.MenuIcons.Create(command) : null;
        }
    }

    private static PanelViewModel? TabOf(object? source) =>
        (source as Avalonia.Visual)?.FindLogicalAncestorOrSelf<Button>() is { Tag: PanelViewModel tab } ? tab : null;

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { Tag: PanelViewModel closing } close && close.Classes.Contains("tabclose") && Side is { } owner)
        {
            owner.CloseTab(closing); // the × of the current tab
            e.Handled = true;
            return;
        }
        if (TabOf(e.Source) is { } tab && Side is { } side)
        {
            var wasCurrent = ReferenceEquals(side.ActiveTab, tab);
            side.ActiveTab = tab;
            // Configuration > Folder tabs: switching a tab of the other side may leave the focus where it is.
            if (side.Settings.TabClickActivatesPanel || wasCurrent)
            {
                Activated?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    // Dragging a tab with the left button moves it in the strip.
    private PanelViewModel? _dragTab;
    private Avalonia.Point _dragStart;
    private bool _dragging;

    private void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _dragging = false;
        _dragTab = e.GetCurrentPoint(TabStrip).Properties.IsLeftButtonPressed ? TabOf(e.Source) : null;
        _dragStart = e.GetPosition(TabStrip);
    }

    private void OnTabPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragTab is not { } tab || Side is not { } side || !e.GetCurrentPoint(TabStrip).Properties.IsLeftButtonPressed)
        {
            if (_dragging || _dragTab is not null)
            {
                EndDrag();
            }
            return;
        }
        var position = e.GetPosition(TabStrip);
        if (!_dragging && Math.Abs(position.X - _dragStart.X) + Math.Abs(position.Y - _dragStart.Y) < 8)
        {
            return;
        }
        _dragging = true;
        TabStrip.Cursor = s_dragCursor;
        // over the other side's panel: the tab goes there when it is let go
        if (OtherSide is { IsEffectivelyVisible: true } other && e.GetPosition(other) is var there
            && new Rect(other.Bounds.Size).Contains(there))
        {
            SetDropTarget(other);
            return;
        }
        SetDropTarget(null);
        if (TabAt(position) is { } target && !ReferenceEquals(target, tab))
        {
            side.MoveTab(tab, side.Tabs.IndexOf(target));
        }
    }

    private static readonly Cursor s_dragCursor = new(StandardCursorType.DragMove);

    /// <summary>The side on the other half of the window (set by the main window): a tab dragged onto it moves there.</summary>
    public PanelSideView? OtherSide { get; set; }

    /// <summary>A tab of this side was let go over <see cref="OtherSide"/>: the tab and where in that side's strip (null: after its current tab).</summary>
    public event EventHandler<(PanelViewModel Tab, int? At)>? TabDroppedOnOtherSide;

    private PanelSideView? _dropTarget;

    /// <summary>Whether a tab of the other side is dragged over this side now (tests, the highlight).</summary>
    public bool IsDropTarget => Classes.Contains("droptarget");

    private void SetDropTarget(PanelSideView? target)
    {
        if (ReferenceEquals(target, _dropTarget))
        {
            return;
        }
        _dropTarget?.Classes.Set("droptarget", false);
        _dropTarget = target;
        target?.Classes.Set("droptarget", true);
    }

    /// <summary>Where a tab let go at a point of this side goes: before the tab under it, or null (after the current tab).</summary>
    private int? DropIndexAt(Point inSide)
    {
        if (Side is not { } side || this.TranslatePoint(inSide, TabStrip) is not { } inStrip)
        {
            return null;
        }
        return TabAt(inStrip) is { } under ? side.Tabs.IndexOf(under) : null;
    }

    private void EndDrag()
    {
        _dragging = false;
        _dragTab = null;
        TabStrip.Cursor = null;
        SetDropTarget(null);
    }

    /// <summary>The tab under a point of the strip.</summary>
    private PanelViewModel? TabAt(Avalonia.Point position)
    {
        foreach (var button in TabStrip.GetRealizedContainers().Select(c => c is Avalonia.Controls.Presenters.ContentPresenter p ? p.Child : c).OfType<Button>())
        {
            if (button.Tag is PanelViewModel tab && button.TranslatePoint(new Avalonia.Point(0, 0), TabStrip) is { } origin
                && new Avalonia.Rect(origin, button.Bounds.Size).Contains(position))
            {
                return tab;
            }
        }
        return null;
    }

    private void OnTabPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging && _dragTab is { } dragged && Side is { } dragSide)
        {
            var onto = _dropTarget;
            EndDrag();
            e.Handled = true;
            if (onto is not null)
            {
                TabDroppedOnOtherSide?.Invoke(this, (dragged, onto.DropIndexAt(e.GetPosition(onto))));
                return;
            }
            // end of a drag: the moved tab becomes the current one (its Click may have been lost with the move)
            dragSide.ActiveTab = dragged;
            Activated?.Invoke(this, EventArgs.Empty);
            return;
        }
        _dragTab = null;
        if (TabOf(e.Source) is not { } tab || Side is not { } side)
        {
            return;
        }
        if (e.InitialPressMouseButton == MouseButton.Middle)
        {
            side.CloseTab(tab); // middle click closes, like browsers
            e.Handled = true;
        }
        else if (e.InitialPressMouseButton == MouseButton.Right)
        {
            // Context menu acts on the clicked tab.
            side.ActiveTab = tab;
            Activated?.Invoke(this, EventArgs.Empty);
        }
    }
}

internal static class LogicalExtensions
{
    public static T? FindLogicalAncestorOrSelf<T>(this Avalonia.Visual visual)
        where T : class
    {
        for (Avalonia.StyledElement? e = visual; e is not null; e = e.Parent)
        {
            if (e is T match)
            {
                return match;
            }
        }
        return null;
    }
}
