using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NextCommander.App.ViewModels;
using NextCommander.Core.Localization;

namespace NextCommander.App.Controls;

/// <summary>
/// The full view drawn by the program: a header row and the visible rows with their columns, like the brief view and the
/// thumbnails (a DataGrid needed about 30 controls per row). Only the rows in view are drawn, so a folder of 100k entries
/// costs the same as one of 100.
/// </summary>
public sealed class DetailListControl : Control
{
    public const double HeaderRowHeight = 28;

    /// <summary>The space above a group's header row (Show > Group by), on top of the row's own height.</summary>
    public const double GroupGap = 12;

    private const double CellPadding = 6;

    private const double EdgeGrip = 4;

    private const double ColumnFloor = 16;

    public static readonly StyledProperty<IReadOnlyList<FileItemViewModel>?> ItemsProperty =
        AvaloniaProperty.Register<DetailListControl, IReadOnlyList<FileItemViewModel>?>(nameof(Items));

    public static readonly StyledProperty<FileItemViewModel?> CursorItemProperty =
        AvaloniaProperty.Register<DetailListControl, FileItemViewModel?>(nameof(CursorItem), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    public static readonly StyledProperty<IReadOnlyList<DetailColumn>?> ColumnsProperty =
        AvaloniaProperty.Register<DetailListControl, IReadOnlyList<DetailColumn>?>(nameof(Columns));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<DetailListControl, double>(nameof(RowHeight), 22);

    public static readonly StyledProperty<bool> IsActivePanelProperty =
        AvaloniaProperty.Register<DetailListControl, bool>(nameof(IsActivePanel), true);

    public static readonly StyledProperty<bool> InvertedSelectionProperty =
        AvaloniaProperty.Register<DetailListControl, bool>(nameof(InvertedSelection));

    public static readonly StyledProperty<bool> ShowHeadersProperty =
        AvaloniaProperty.Register<DetailListControl, bool>(nameof(ShowHeaders), true);

    public static readonly StyledProperty<string?> SortKeyProperty =
        AvaloniaProperty.Register<DetailListControl, string?>(nameof(SortKey));

    public static readonly StyledProperty<bool> SortDescendingProperty =
        AvaloniaProperty.Register<DetailListControl, bool>(nameof(SortDescending));

    public static readonly StyledProperty<int> FirstRowProperty =
        AvaloniaProperty.Register<DetailListControl, int>(nameof(FirstRow), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay,
            coerce: (o, v) => Math.Clamp(v, 0, ((DetailListControl)o).MaxFirstRow));

    public static readonly StyledProperty<double> HorizontalOffsetProperty =
        AvaloniaProperty.Register<DetailListControl, double>(nameof(HorizontalOffset), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay,
            coerce: (o, v) => Math.Clamp(v, 0, ((DetailListControl)o).MaxHorizontalOffset));

    public static readonly DirectProperty<DetailListControl, int> MaxFirstRowProperty =
        AvaloniaProperty.RegisterDirect<DetailListControl, int>(nameof(MaxFirstRow), o => o.MaxFirstRow);

    public static readonly DirectProperty<DetailListControl, int> PageRowsProperty =
        AvaloniaProperty.RegisterDirect<DetailListControl, int>(nameof(PageRows), o => o.PageRows);

    public static readonly DirectProperty<DetailListControl, double> MaxHorizontalOffsetProperty =
        AvaloniaProperty.RegisterDirect<DetailListControl, double>(nameof(MaxHorizontalOffset), o => o.MaxHorizontalOffset);

    public static readonly DirectProperty<DetailListControl, double> ViewportWidthProperty =
        AvaloniaProperty.RegisterDirect<DetailListControl, double>(nameof(ViewportWidth), o => o.ViewportWidth);

    public static readonly DirectProperty<DetailListControl, bool> CanScrollHorizontallyProperty =
        AvaloniaProperty.RegisterDirect<DetailListControl, bool>(nameof(CanScrollHorizontally), o => o.CanScrollHorizontally);

    private readonly RenderedItems _rendered;
    private readonly TextLayoutCache _headers = new();
    private double[] _xs = [];
    private double[] _ws = [];
    private double _total;
    private int[] _groups = [];
    private int _maxFirstRow;
    private int _pageRows = 1;
    private double _maxHorizontalOffset;
    private FormattedText? _mark;
    private IBrush? _markBrush;
    private string? _resizeKey;
    private double _resizeWidth;
    private bool _dragging;
    private double _dragStartX;
    private double _dragStartWidth;
    private int _pressedHeader = -1;
    private Cursor? _resizeCursor;
    private FileItemViewModel? _hot;

    /// <summary>The row under the pointer.</summary>
    public FileItemViewModel? HotItem => _hot;
    private Color? _hoverColor;
    private IBrush? _hoverBrush;

    static DetailListControl()
    {
        FocusableProperty.OverrideDefaultValue<DetailListControl>(true);
        AffectsRender<DetailListControl>(ItemsProperty, CursorItemProperty, ColumnsProperty, RowHeightProperty, IsActivePanelProperty,
            InvertedSelectionProperty, ShowHeadersProperty, SortKeyProperty, SortDescendingProperty, FirstRowProperty, HorizontalOffsetProperty);
    }

    public DetailListControl()
    {
        ClipToBounds = true;
        _rendered = new RenderedItems(InvalidateVisual);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ResourcesChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<FileItemViewModel>? Items
    {
        get => GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public FileItemViewModel? CursorItem
    {
        get => GetValue(CursorItemProperty);
        set => SetValue(CursorItemProperty, value);
    }

    /// <summary>A header was clicked (not dragged): the key of its column; the host sorts by it.</summary>
    public event EventHandler<string>? HeaderClicked;

    /// <summary>The user dragged a column's edge and let go: the column's key and its new width.</summary>
    public event EventHandler<(string Key, double Width)>? ColumnResized;

    public IReadOnlyList<DetailColumn>? Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    public bool IsActivePanel
    {
        get => GetValue(IsActivePanelProperty);
        set => SetValue(IsActivePanelProperty, value);
    }

    public bool InvertedSelection
    {
        get => GetValue(InvertedSelectionProperty);
        set => SetValue(InvertedSelectionProperty, value);
    }

    public bool ShowHeaders
    {
        get => GetValue(ShowHeadersProperty);
        set => SetValue(ShowHeadersProperty, value);
    }

    /// <summary>The key of the column the list is sorted by, for the arrow in its header.</summary>
    public string? SortKey
    {
        get => GetValue(SortKeyProperty);
        set => SetValue(SortKeyProperty, value);
    }

    public bool SortDescending
    {
        get => GetValue(SortDescendingProperty);
        set => SetValue(SortDescendingProperty, value);
    }

    /// <summary>Vertical scroll position, in rows.</summary>
    public int FirstRow
    {
        get => GetValue(FirstRowProperty);
        set => SetValue(FirstRowProperty, value);
    }

    /// <summary>Horizontal scroll position, in pixels (the columns are wider than the view).</summary>
    public double HorizontalOffset
    {
        get => GetValue(HorizontalOffsetProperty);
        set => SetValue(HorizontalOffsetProperty, value);
    }

    public int MaxFirstRow
    {
        get => _maxFirstRow;
        private set => SetAndRaise(MaxFirstRowProperty, ref _maxFirstRow, value);
    }

    public int PageRows
    {
        get => _pageRows;
        private set => SetAndRaise(PageRowsProperty, ref _pageRows, value);
    }

    public double MaxHorizontalOffset
    {
        get => _maxHorizontalOffset;
        private set
        {
            var could = CanScrollHorizontally;
            SetAndRaise(MaxHorizontalOffsetProperty, ref _maxHorizontalOffset, value);
            RaisePropertyChanged(CanScrollHorizontallyProperty, could, CanScrollHorizontally);
        }
    }

    public double ViewportWidth => Bounds.Width;

    public bool CanScrollHorizontally => _maxHorizontalOffset > 0;

    public double HeaderHeight => ShowHeaders ? HeaderRowHeight : 0;

    /// <summary>The rows that fit whole below the header (the step of Page Up / Page Down).</summary>
    public int VisibleRows => PageRows;

    private int HeadersBefore(int index)
    {
        var low = 0;
        var high = _groups.Length;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (_groups[mid] < index)
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }
        return low;
    }

    private double RowTop(int index) => (index * RowHeight) + (HeadersBefore(index) * GroupGap);

    private double HeightOf(int index) => RowHeight + (Items is { } items && index >= 0 && index < items.Count && items[index].IsGroupHeader ? GroupGap : 0);

    private double ViewHeight => Math.Max(0, Bounds.Height - HeaderHeight);

    /// <summary>The row at a distance below the top of the first row shown; the last row for a distance beyond the end.</summary>
    private int IndexAtOffset(double offset)
    {
        var count = Items?.Count ?? 0;
        if (count == 0)
        {
            return 0;
        }
        var target = RowTop(FirstRow) + offset;
        var low = 0;
        var high = count - 1;
        while (low < high)
        {
            var mid = (low + high + 1) / 2;
            if (RowTop(mid) <= target)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }
        return low;
    }

    /// <summary>The first row to show for the row <paramref name="last"/> to be the last one that fits whole (or the nearest to it).</summary>
    private int FirstShowing(int last)
    {
        if (last <= 0)
        {
            return 0;
        }
        var bottom = RowTop(last) + HeightOf(last);
        var low = 0;
        var high = last;
        while (low < high)
        {
            var mid = (low + high) / 2;
            if (bottom - RowTop(mid) <= ViewHeight)
            {
                high = mid;
            }
            else
            {
                low = mid + 1;
            }
        }
        return low;
    }

    private void FindGroups()
    {
        if (Items is not { Count: > 0 } items)
        {
            _groups = [];
            return;
        }
        List<int>? found = null;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].IsGroupHeader)
            {
                (found ??= []).Add(i);
            }
        }
        _groups = found?.ToArray() ?? [];
    }

    public int ColumnCount => _xs.Length;

    /// <summary>The columns' own width in total (the name column's share included).</summary>
    public double ColumnsWidth => _total;

    /// <summary>Where a column is in control coordinates (scrolled), or null for a number outside the columns.</summary>
    public Rect? ColumnRect(int column) =>
        column >= 0 && column < _xs.Length ? new Rect(_xs[column] - HorizontalOffset, 0, _ws[column], Bounds.Height) : null;

    public double ColumnWidthOf(string key)
    {
        var columns = Columns;
        if (columns is not null)
        {
            for (var i = 0; i < columns.Count && i < _ws.Length; i++)
            {
                if (columns[i].Key == key)
                {
                    return _ws[i];
                }
            }
        }
        return 0;
    }

    public bool IsHeader(Point point) => ShowHeaders && point.Y >= 0 && point.Y < HeaderRowHeight && point.X >= 0 && point.X < Bounds.Width;

    /// <summary>Item at a point in control coordinates, or null for the header and the empty space below the rows.</summary>
    public FileItemViewModel? HitTest(Point point)
    {
        if (Items is not { } items || point.X < 0 || point.X >= Bounds.Width || point.Y < HeaderHeight)
        {
            return null;
        }
        var offset = point.Y - HeaderHeight;
        var index = IndexAtOffset(offset);
        if (index >= items.Count)
        {
            return null;
        }
        var inRow = RowTop(FirstRow) + offset - RowTop(index);
        if (inRow < 0 || inRow >= HeightOf(index))
        {
            return null;
        }
        return items[index].IsGroupHeader && inRow < GroupGap ? null : items[index];
    }

    /// <summary>Whether a point is on the chevron of a group's header (it folds the group).</summary>
    public bool IsOnChevron(Point point) =>
        HitTest(point) is { IsGroupHeader: true } && GroupHeaderDrawing.IsOnChevron(point.X, 0);

    /// <summary>The index of the column under a point's x (on the header or a row), or -1.</summary>
    public int ColumnAt(Point point)
    {
        for (var c = 0; c < _xs.Length; c++)
        {
            var x = _xs[c] - HorizontalOffset;
            if (point.X >= x && point.X < x + _ws[c])
            {
                return c;
            }
        }
        return -1;
    }

    /// <summary>The row and the column under a point (control coordinates), or null on the header and empty space.</summary>
    public (FileItemViewModel Item, int Column)? CellAt(Point point)
    {
        if (HitTest(point) is not { } item)
        {
            return null;
        }
        for (var c = 0; c < _xs.Length; c++)
        {
            var x = _xs[c] - HorizontalOffset;
            if (point.X >= x && point.X < x + _ws[c])
            {
                return (item, c);
            }
        }
        return null;
    }

    /// <summary>Whether the text of a cell was cut short with an ellipsis when it was last drawn.</summary>
    public bool IsTruncated(FileItemViewModel item, int column) => _rendered.IsTrimmed(item, column);

    /// <summary>The text of a column's header as drawn: translated, with the sort arrow.</summary>
    public string HeaderText(int column) =>
        Columns is { } columns && column >= 0 && column < columns.Count
            ? Localizer.T(columns[column].Header) + (columns[column].Key == SortKey ? (SortDescending ? " ▼" : " ▲") : string.Empty)
            : string.Empty;

    /// <summary>Whether a point is on the icon of an item (Operation > select by clicking the icon).</summary>
    public bool IsOnIcon(Point point)
    {
        if (HitTest(point) is not { ShowIcon: true, IsGroupHeader: false } || _xs.Length == 0)
        {
            return false;
        }
        var (size, margin) = IconMetrics();
        var left = _xs[0] - HorizontalOffset + margin.Left;
        return point.X >= left && point.X < left + size;
    }

    /// <summary>The row of an item in control coordinates, also for a row scrolled out of view.</summary>
    public Rect? RowRect(FileItemViewModel item)
    {
        if (Items is not { } items || IndexOf(items, item) is var index && index < 0)
        {
            return null;
        }
        var top = HeaderHeight + RowTop(index) - RowTop(FirstRow);
        return new Rect(0, items[index].IsGroupHeader ? top + GroupGap : top, Bounds.Width, RowHeight);
    }

    /// <summary>The items whose rows touch the vertical span (control coordinates): the rubber band.</summary>
    public IEnumerable<FileItemViewModel> RowsBetween(double top, double bottom)
    {
        if (Items is not { Count: > 0 } items)
        {
            yield break;
        }
        var lastRow = items.Count - 1;
        if (RowTop(FirstRow) + top - HeaderHeight >= RowTop(lastRow) + HeightOf(lastRow))
        {
            yield break; // the band is below the last row: IndexAtOffset would answer with that row
        }
        var first = top - HeaderHeight < -RowTop(FirstRow) ? 0 : IndexAtOffset(top - HeaderHeight);
        var last = IndexAtOffset(bottom - HeaderHeight - 0.001);
        for (var i = first; i <= last; i++)
        {
            yield return items[i];
        }
    }

    /// <summary>Where the name of an item is drawn (control coordinates); null when its row is not in view.</summary>
    public Rect? NameRect(FileItemViewModel item)
    {
        if (Items is not { } items || _xs.Length == 0 || IndexOf(items, item) is var index && index < 0)
        {
            return null;
        }
        var y = HeaderHeight + RowTop(index) - RowTop(FirstRow) + (item.IsGroupHeader ? GroupGap : 0);
        if (y < HeaderHeight || y >= Bounds.Height)
        {
            return null;
        }
        var x = _xs[0] - HorizontalOffset;
        var textX = x + NameTextOffset(item);
        return new Rect(textX, y, Math.Max(40, x + _ws[0] - textX - 4), RowHeight);
    }

    public void ScrollIntoView(FileItemViewModel? item)
    {
        if (item is null || Items is not { } items)
        {
            return;
        }
        var index = IndexOf(items, item);
        if (index < 0)
        {
            return;
        }
        if (index < FirstRow)
        {
            FirstRow = index;
        }
        else if (RowTop(index) + HeightOf(index) - RowTop(FirstRow) > ViewHeight)
        {
            FirstRow = FirstShowing(index);
        }
        InvalidateVisual();
    }

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() =>
        new FileListAutomationPeer(this, () => CursorItem, () => Items?.Count ?? 0);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty)
        {
            _hot = null;
            _rendered.Clear();
            FindGroups();
            UpdateScrollRange();
            FirstRow = 0;
            ScrollIntoView(CursorItem);
        }
        else if (change.Property == CursorItemProperty)
        {
            ScrollIntoView(CursorItem);
            FileListAutomationPeer.CursorMoved(this);
        }
        else if (change.Property == ColumnsProperty || change.Property == BoundsProperty)
        {
            if (change.Property == ColumnsProperty && !_dragging)
            {
                _resizeKey = null;
            }
            UpdateScrollRange();
            if (change.Property == BoundsProperty)
            {
                RaisePropertyChanged(ViewportWidthProperty, default, ViewportWidth);
            }
        }
        else if (change.Property == RowHeightProperty || change.Property == ShowHeadersProperty)
        {
            UpdateScrollRange();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _rendered.Clear();
    }

    /// <summary>The column whose right edge is at a point of the header, or -1.</summary>
    public int EdgeAt(Point point)
    {
        if (!IsHeader(point))
        {
            return -1;
        }
        for (var c = 0; c < _xs.Length; c++)
        {
            if (Math.Abs(point.X - (_xs[c] - HorizontalOffset + _ws[c])) <= EdgeGrip)
            {
                return c;
            }
        }
        return -1;
    }

    /// <summary>The column under a point of the header, or -1.</summary>
    public int HeaderColumnAt(Point point)
    {
        if (!IsHeader(point))
        {
            return -1;
        }
        for (var c = 0; c < _xs.Length; c++)
        {
            var x = _xs[c] - HorizontalOffset;
            if (point.X >= x && point.X < x + _ws[c])
            {
                return c;
            }
        }
        return -1;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        if (!IsHeader(at) || Columns is not { } columns || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        var edge = EdgeAt(at);
        if (edge >= 0)
        {
            _dragging = true;
            _resizeKey = columns[edge].Key;
            _dragStartX = at.X;
            _dragStartWidth = _resizeWidth = _ws[edge];
            _pressedHeader = -1;
        }
        else
        {
            _pressedHeader = HeaderColumnAt(at);
        }
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_dragging && Columns is { } columns)
        {
            var index = IndexOfKey(columns, _resizeKey);
            if (index >= 0)
            {
                _resizeWidth = Math.Max(Math.Max(columns[index].MinWidth, ColumnFloor), Math.Round(_dragStartWidth + at.X - _dragStartX));
                UpdateScrollRange();
            }
            e.Handled = true;
            return;
        }
        Cursor = EdgeAt(at) >= 0 ? _resizeCursor ??= new Cursor(StandardCursorType.SizeWestEast) : null;
        Hover(HitTest(at));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(null);
    }

    private void Hover(FileItemViewModel? item)
    {
        if (!ReferenceEquals(_hot, item))
        {
            _hot = item;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pressed = _pressedHeader;
        _pressedHeader = -1;
        if (_dragging)
        {
            _dragging = false;
            e.Pointer.Capture(null);
            if (_resizeKey is { } key)
            {
                ColumnResized?.Invoke(this, (key, _resizeWidth));
            }
            e.Handled = true;
        }
        else if (pressed >= 0 && Columns is { } columns)
        {
            e.Pointer.Capture(null);
            if (pressed < columns.Count && HeaderColumnAt(e.GetPosition(this)) == pressed)
            {
                HeaderClicked?.Invoke(this, columns[pressed].Key);
            }
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressedHeader = -1;
        if (_dragging)
        {
            _dragging = false;
            _resizeKey = null;
            UpdateScrollRange();
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y != 0 && e.KeyModifiers == KeyModifiers.None)
        {
            FirstRow -= (int)Math.Round(e.Delta.Y * 3);
            e.Handled = true;
        }
        else if (e.Delta.X != 0 || (e.Delta.Y != 0 && e.KeyModifiers == KeyModifiers.Shift))
        {
            HorizontalOffset -= (e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * 48;
            e.Handled = true;
        }
    }

    internal int WatchedItems => _rendered.WatchedCount;

    public override void Render(DrawingContext context)
    {
        _rendered.BeginFrame();
        _headers.NextFrame();
        try
        {
            RenderRows(context);
        }
        finally
        {
            _rendered.EndFrame();
        }
    }

    private void RenderRows(DrawingContext context)
    {
        var bounds = Bounds;
        var theme = ActualThemeVariant;
        context.FillRectangle(Resource("FmListBackgroundBrush", theme) ?? Brushes.Transparent, new Rect(bounds.Size));
        var columns = Columns;
        if (columns is null || columns.Count == 0 || _xs.Length != columns.Count)
        {
            return;
        }

        var family = this.TryFindResource("FmPanelFontFamily", theme, out var f) && f is FontFamily ff ? ff : BriefListControl.Font.FontFamily;
        var size = this.TryFindResource("FmPanelFontSize", theme, out var s) && s is double fs ? fs : BriefListControl.PanelFontSize;
        var normal = new Typeface(family);
        var bold = new Typeface(family, FontStyle.Normal, FontWeight.SemiBold);
        var mono = new Typeface(new FontFamily(DetailColumns.MonoFamily));
        var foreground = Resource("FmListTextBrush", theme) ?? Resource("TextControlForeground", theme) ?? Brushes.Black;
        var marked = Resource("FmMarkedBrush", theme) ?? Brushes.Red;
        var hidden = Resource("FmHiddenBrush", theme) ?? Brushes.Gray;
        var alternate = Resource("FmListBackground2Brush", theme);
        var accent = Resource("SystemControlHighlightAccentBrush", theme) ?? Brushes.SteelBlue;
        var muted = Resource("NcMutedBrush", theme) ?? Brushes.Gray;
        var groupLine = Resource("NcMwStrokeBrush", theme) ?? muted;
        var onMark = Resource("SystemControlBackgroundAltHighBrush", theme) ?? Brushes.White;
        var highContrast = Services.ColorThemes.Current?.HighContrast == true;
        var cursorText = highContrast && IsActivePanel ? Resource("FmCursorTextBrush", theme) : null;
        var cursorFill = Resource(IsActivePanel ? "NcMwCursorBrush" : "NcMwCursorInactiveBrush", theme);
        var cursorLine = Resource(IsActivePanel ? "NcMwCursorLineBrush" : "NcMwCursorInactiveLineBrush", theme);
        var (iconSize, iconMargin) = IconMetrics();
        var cursor = CursorItem;
        var offset = HorizontalOffset;
        var macLook = Services.MacLook.On && !highContrast;
        if (macLook)
        {
            // Finder's list: stripes always, the cursor a rounded strip, accent with white text in the focused list
            var dark = theme == Avalonia.Styling.ThemeVariant.Dark;
            alternate ??= dark ? s_macStripeDark : s_macStripeLight;
            if (IsActivePanel)
            {
                cursorFill = accent;
                cursorText = Brushes.White;
            }
            else
            {
                cursorFill = dark ? s_macInactiveDark : s_macInactiveLight;
            }
            cursorLine = null;
        }

        if (ShowHeaders)
        {
            RenderHeader(context, columns, theme);
        }
        if (Items is not { Count: > 0 } items)
        {
            return;
        }

        var rowHeight = RowHeight;
        var y = HeaderHeight;
        for (var index = FirstRow; index < items.Count && y < bounds.Height; index++)
        {
            var item = items[index];
            var isCursor = ReferenceEquals(item, cursor);
            if (item.IsGroupHeader)
            {
                var headerRow = new Rect(0, y + GroupGap, bounds.Width, rowHeight);
                if (isCursor)
                {
                    DrawCursor(context, headerRow, cursorFill, cursorLine);
                }
                var headerBrush = isCursor ? cursorText ?? foreground : accent;
                GroupHeaderDrawing.DrawChevron(context, 0, headerRow, item.IsCollapsed, isCursor ? headerBrush : muted);
                var title = _rendered.Text(item, 0, item.BriefName, normal, size + GroupHeaderDrawing.FontBoost, headerBrush,
                    Math.Max(1, bounds.Width - GroupHeaderDrawing.TextLeft - 12));
                title.Draw(context, new Point(GroupHeaderDrawing.TextLeft, headerRow.Y + ((rowHeight - title.Height) / 2)));
                GroupHeaderDrawing.DrawLine(context, GroupHeaderDrawing.TextLeft + title.WidthIncludingTrailingWhitespace + 10, bounds.Width - 8,
                    headerRow.Y + (rowHeight / 2), groupLine);
                y += rowHeight + GroupGap;
                continue;
            }
            var rowRect = new Rect(0, y, bounds.Width, rowHeight);

            if (index % 2 == 1 && alternate is not null)
            {
                context.FillRectangle(alternate, rowRect);
            }
            if (ReferenceEquals(item, _hot) && !isCursor && HoverBrush(theme) is { } hover)
            {
                context.FillRectangle(hover, rowRect);
            }
            if (isCursor)
            {
                DrawCursor(context, macLook ? rowRect.Deflate(new Thickness(MacCursorInset, 0)) : rowRect, cursorFill, cursorLine);
            }

            var brush = isCursor && cursorText is not null ? cursorText
                : item.IsMarked ? marked : item.IsDimmed ? hidden : item.RuleBrush ?? foreground;
            var emphasized = item.IsMarked;
            var invert = InvertedSelection && item.IsMarked && !(isCursor && cursorText is not null);
            if (invert)
            {
                brush = onMark;
            }

            for (var c = 0; c < columns.Count; c++)
            {
                var x = _xs[c] - offset;
                var width = _ws[c];
                if (x + width <= 0 || x >= bounds.Width)
                {
                    continue;
                }
                var column = columns[c];
                var textX = x + CellPadding;
                if (c == 0 && item.ShowIcon)
                {
                    var icon = new Rect(x + iconMargin.Left, y + ((rowHeight - iconSize) / 2), iconSize, iconSize);
                    FileIconControl.Draw(context, item, icon, this, ActualThemeVariant, ref _mark, ref _markBrush);
                }
                if (c == 0)
                {
                    textX = x + NameTextOffset(item);
                }
                var available = Math.Max(1, x + width - textX - CellPadding);
                var typeface = column.Monospaced ? mono : emphasized ? bold : normal;
                // Finder: the columns after the name in the secondary text color
                var cellBrush = macLook && c > 0 && ReferenceEquals(brush, foreground) ? muted : brush;
                var text = _rendered.Text(item, c, column.Text(item), typeface, column.Monospaced ? 12 : size, cellBrush, available,
                    column.RightAligned ? TextAlignment.Right : TextAlignment.Left);
                var textY = y + ((rowHeight - text.Height) / 2);
                if (invert && item.IsMarked)
                {
                    var shown = Math.Min(available, text.WidthIncludingTrailingWhitespace);
                    context.FillRectangle(marked, new Rect(column.RightAligned ? textX + available - shown : textX, textY, column.RightAligned ? shown : available, text.Height));
                }
                text.Draw(context, new Point(textX, textY));
            }
            y += rowHeight;
        }
    }

    private const double MacCursorInset = 5;

    private static readonly IBrush s_macStripeLight = new SolidColorBrush(Color.FromArgb(0x0A, 0, 0, 0));

    private static readonly IBrush s_macStripeDark = new SolidColorBrush(Color.FromArgb(0x0D, 0xFF, 0xFF, 0xFF));

    private static readonly IBrush s_macInactiveLight = new SolidColorBrush(Color.FromRgb(0xDC, 0xDC, 0xDC));

    private static readonly IBrush s_macInactiveDark = new SolidColorBrush(Color.FromRgb(0x46, 0x46, 0x46));

    private IBrush? HoverBrush(Avalonia.Styling.ThemeVariant theme)
    {
        // the color theme's "Row under the mouse" (FileList.HoverBackground), else the Fluent list color
        Color? color = this.TryFindResource("DataGridRowHoveredBackgroundColor", theme, out var value)
            ? value switch { Color c => c, ISolidColorBrush b => b.Color, _ => null }
            : null;
        if (color is null)
        {
            return Resource("NcMwHoverBrush", theme);
        }
        if (_hoverColor != color)
        {
            _hoverColor = color;
            _hoverBrush = new SolidColorBrush(color.Value);
        }
        return _hoverBrush;
    }

    private void RenderHeader(DrawingContext context, IReadOnlyList<DetailColumn> columns, Avalonia.Styling.ThemeVariant theme)
    {
        var muted = Resource("NcMutedBrush", theme) ?? Brushes.Gray;
        var face = new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold);
        for (var c = 0; c < columns.Count; c++)
        {
            var x = _xs[c] - HorizontalOffset;
            if (x + _ws[c] <= 0 || x >= Bounds.Width)
            {
                continue;
            }
            var text = _headers.Get(HeaderText(c), face, 12, muted, Math.Max(1, _ws[c] - 16), trim: true);
            text.Draw(context, new Point(x + 8, (HeaderRowHeight - text.Height) / 2));
        }
        if (Resource("NcMwStrokeBrush", theme) is { } line)
        {
            context.FillRectangle(line, new Rect(0, HeaderRowHeight - 1, Bounds.Width, 1));
        }
    }

    private void DrawCursor(DrawingContext context, Rect row, IBrush? fill, IBrush? line)
    {
        if (fill is null)
        {
            using (context.PushOpacity(IsActivePanel ? 0.45 : 0.2))
            {
                context.DrawRectangle(Resource("SystemControlHighlightAccentBrush", ActualThemeVariant) ?? Brushes.SteelBlue, null, row.Deflate(new Thickness(1, 0)), 4, 4);
            }
            return;
        }
        context.DrawRectangle(fill, line is null ? null : new Pen(line, 1), line is null ? row : row.Deflate(0.5), 4, 4);
    }

    private double NameTextOffset(FileItemViewModel item)
    {
        if (!item.ShowIcon)
        {
            return CellPadding;
        }
        var (size, margin) = IconMetrics();
        return margin.Left + size + margin.Right + CellPadding;
    }

    private (double Size, Thickness Margin) IconMetrics()
    {
        var theme = ActualThemeVariant;
        var size = this.TryFindResource("FmIconSize", theme, out var s) && s is double d ? d : BriefListControl.IconSize;
        var margin = this.TryFindResource("FmIconMargin", theme, out var m) && m is Thickness t ? t : new Thickness(4, 0, 0, 0);
        return (size, margin);
    }

    private IBrush? Resource(string key, Avalonia.Styling.ThemeVariant theme) =>
        this.TryFindResource(key, theme, out var value) ? value as IBrush : null;

    private void UpdateScrollRange()
    {
        var count = Items?.Count ?? 0;
        PageRows = Math.Max(1, (int)Math.Floor(ViewHeight / RowHeight));
        MaxFirstRow = count == 0 ? 0 : FirstShowing(count - 1);
        if (FirstRow > MaxFirstRow)
        {
            FirstRow = MaxFirstRow;
        }
        var columns = Columns;
        var count2 = columns?.Count ?? 0;
        var xs = new double[count2];
        var ws = new double[count2];
        var fixedSum = 0.0;
        var starMin = 0.0;
        for (var i = 0; i < count2; i++)
        {
            if (columns![i].Key == _resizeKey)
            {
                fixedSum += _resizeWidth;
            }
            else if (columns[i].IsStar)
            {
                starMin += columns[i].MinWidth;
            }
            else
            {
                fixedSum += columns[i].Width;
            }
        }
        var star = Math.Max(starMin, Bounds.Width - fixedSum);
        var x = 0.0;
        for (var i = 0; i < count2; i++)
        {
            xs[i] = x;
            ws[i] = columns![i].Key == _resizeKey ? _resizeWidth : columns[i].IsStar ? star : columns[i].Width;
            x += ws[i];
        }
        _xs = xs;
        _ws = ws;
        _total = x;
        MaxHorizontalOffset = Math.Max(0, x - Bounds.Width);
        if (HorizontalOffset > MaxHorizontalOffset)
        {
            HorizontalOffset = MaxHorizontalOffset;
        }
        InvalidateVisual();
    }

    private static int IndexOfKey(IReadOnlyList<DetailColumn> columns, string? key)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            if (columns[i].Key == key)
            {
                return i;
            }
        }
        return -1;
    }

    private static int IndexOf(IReadOnlyList<FileItemViewModel> items, FileItemViewModel item)
    {
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], item))
            {
                return i;
            }
        }
        return -1;
    }
}
