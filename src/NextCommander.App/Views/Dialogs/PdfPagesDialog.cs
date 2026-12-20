using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NextCommander.Core.Documents;

using Nc = NextCommander.App.Services.Design.Nc;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What the PDF page picker does with the chosen pages.</summary>
public enum PdfPagesMode
{
    Split,
    Rotate,
    Delete,
}

/// <summary>What the PDF page picker shows.</summary>
/// <param name="Mode">Split, rotate or delete.</param>
/// <param name="FileName">The PDF whose pages are shown.</param>
/// <param name="PageCount">Its pages.</param>
/// <param name="Render">Draws a page (0-based) about the given pixels wide; null when it cannot be drawn.</param>
/// <param name="Files">How many PDFs the choice applies to (the first is shown).</param>
public sealed record PdfPagesRequest(PdfPagesMode Mode, string FileName, int PageCount, Func<int, int, Task<Bitmap?>> Render, int Files = 1)
{
    /// <summary>The names of every PDF the choice applies to, to look at another one's pages (null: only the first).</summary>
    public IReadOnlyList<string>? FileNames { get; init; }

    /// <summary>Opens the PDF at an index of <see cref="FileNames"/>: its pages and their drawing (null: it cannot be shown).</summary>
    public Func<int, Task<PdfPagesFile?>>? OpenFile { get; init; }
}

/// <summary>One PDF's pages in the picker.</summary>
public sealed record PdfPagesFile(int PageCount, Func<int, int, Task<Bitmap?>> Render);

/// <summary>The pages chosen ("1-3, 7"; empty: every page) and, to rotate, the quarter turns clockwise.</summary>
public sealed record PdfPagesChoice(string Pages, int QuarterTurns);

/// <summary>
/// The PDF page picker (user's request, 20 December 2026): the pages of a PDF as thumbnails to click instead of typing
/// "1-3, 7"; a click toggles a page, Shift+click a range, Ctrl+A all; the box and the pages follow each other. To rotate,
/// the turn is chosen here and the chosen pages are shown turned.
/// </summary>
public sealed class PdfPagesDialog : DialogWindow
{
    private const int TileWidth = 104;
    private const int ImageHeight = 132;

    private readonly PdfPagesRequest _request;
    private readonly HashSet<int> _chosen = [];
    private readonly List<(Border Tile, Image Image, Border Check)> _tiles = [];
    private bool[] _drawn;
    private int _pageCount;
    private Func<int, int, Task<Bitmap?>> _render;
    private int _generation;
    private readonly WrapPanel _grid = new() { Orientation = Orientation.Horizontal };
    private readonly ComboBox? _files;
    private readonly TextBox _box = new() { Classes = { "noloc" }, MinWidth = 260 };
    private readonly TextBlock _summary = new() { Classes = { "nc-hint" }, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer _scroll;
    private readonly RadioButton[]? _turns;
    private readonly Button _confirm;
    private int? _anchor;
    private bool _syncing;

    public PdfPagesDialog(PdfPagesRequest request)
        : base(TitleOf(request.Mode), 720)
    {
        _request = request;
        _pageCount = request.PageCount;
        _render = request.Render;
        _drawn = new bool[request.PageCount];
        SetHeader(request.Mode == PdfPagesMode.Delete ? Nc.Icons.Trash : request.Mode == PdfPagesMode.Rotate ? Nc.Icons.Reset : Nc.Icons.File,
            TitleOf(request.Mode), MetaOf(request), request.Mode == PdfPagesMode.Delete ? DialogTone.Bad : DialogTone.Info, translateMeta: false);

        if (request.Mode == PdfPagesMode.Rotate)
        {
            var (turns, options) = Nc.Segmented(["90° counterclockwise", "180°", "90° clockwise"], 2);
            _turns = options;
            foreach (var option in options)
            {
                option.IsCheckedChanged += (_, _) => ShowTurns();
            }
            Body.Children.Add(turns);
        }

        if (request.FileNames is { Count: > 1 } names && request.OpenFile is not null)
        {
            // several PDFs (user's request, 20 December 2026): the pages of any of them can be looked at; the choice
            // applies to all of them
            var filesRow = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            var filesLabel = new TextBlock { Text = "Shown", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(filesLabel, Dock.Left);
            filesRow.Children.Add(filesLabel);
            _files = new ComboBox { Classes = { "noloc" }, ItemsSource = names, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
            Avalonia.Automation.AutomationProperties.SetName(_files, "Shown");
            _files.SelectionChanged += (_, _) => _ = ShowFileAsync(_files.SelectedIndex);
            filesRow.Children.Add(_files);
            Body.Children.Add(filesRow);
        }

        var row = new DockPanel();
        var label = new TextBlock { Text = "Pages", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(label, Dock.Left);
        row.Children.Add(label);
        _box.PlaceholderText = request.Mode switch
        {
            PdfPagesMode.Split => "Empty: a file for each page",
            PdfPagesMode.Rotate => "Empty: every page",
            _ => "Click the pages to delete",
        };
        Avalonia.Automation.AutomationProperties.SetName(_box, "Pages");
        _box.TextChanged += (_, _) => FromBox();
        row.Children.Add(_box);
        Body.Children.Add(row);

        for (var page = 0; page < request.PageCount; page++)
        {
            _grid.Children.Add(MakeTile(page));
        }
        _scroll = new ScrollViewer { Content = _grid, Height = 430, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _scroll.ScrollChanged += (_, _) => DrawVisible();
        Body.Children.Add(_scroll);
        Body.Children.Add(_summary);

        _confirm = AddButton(ConfirmOf(request.Mode), Accept, isDefault: true, danger: request.Mode == PdfPagesMode.Delete);
        AddButton("Cancel", Close, isCancel: true);
        AddHandler(KeyDownEvent, OnKeys, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) => Dispatcher.UIThread.Post(DrawVisible, DispatcherPriority.Background);
        ShowChosen();
    }

    /// <summary>The answer (null: cancelled).</summary>
    public PdfPagesChoice? Result { get; private set; }

    /// <summary>The pages as written in the box.</summary>
    public string PagesText
    {
        get => _box.Text ?? string.Empty;
        set
        {
            _box.Text = value;
            FromBox(); // TextChanged comes later
        }
    }

    /// <summary>The chosen pages (0-based, in order).</summary>
    public IReadOnlyList<int> Chosen => [.. _chosen.Order()];

    /// <summary>Quarter turns clockwise chosen (rotate).</summary>
    public int QuarterTurns => _turns is null ? 0 : _turns[0].IsChecked == true ? -1 : _turns[1].IsChecked == true ? 2 : 1;

    /// <summary>Why the choice cannot be taken (null: it can).</summary>
    public string? Problem { get; private set; }

    /// <summary>The line under the pages: what will happen.</summary>
    public string SummaryText => _summary.Text ?? string.Empty;

    /// <summary>The index of the PDF whose pages are shown (several PDFs).</summary>
    public int ShownFile { get; private set; }

    /// <summary>The pages of the PDF shown.</summary>
    public int ShownPageCount => _pageCount;

    /// <summary>Shows the pages of another of the PDFs (the file box, tests); the chosen pages stay.</summary>
    public async Task ShowFileAsync(int index)
    {
        if (_request.OpenFile is null || index < 0 || index == ShownFile || _request.FileNames is not { } names || index >= names.Count)
        {
            return;
        }
        var generation = ++_generation;
        var file = await _request.OpenFile(index);
        if (generation != _generation)
        {
            return; // another file was chosen meanwhile
        }
        if (file is null)
        {
            if (_files is not null)
            {
                _files.SelectedIndex = ShownFile; // it cannot be shown: back to the one shown
            }
            return;
        }
        ShownFile = index;
        if (_files is not null && _files.SelectedIndex != index)
        {
            _files.SelectedIndex = index;
        }
        _pageCount = file.PageCount;
        _render = file.Render;
        _drawn = new bool[file.PageCount];
        _tiles.Clear();
        _grid.Children.Clear();
        for (var page = 0; page < file.PageCount; page++)
        {
            _grid.Children.Add(MakeTile(page));
        }
        _anchor = null;
        _scroll.Offset = default;
        FromBox(); // the box's pages read again against this file's pages
        ShowTurns();
        Dispatcher.UIThread.Post(DrawVisible, DispatcherPriority.Background);
    }

    /// <summary>How many pages are drawn so far (tests).</summary>
    public int DrawnPages => _drawn.Count(d => d);

    /// <summary>Tests: a click on a page (Shift: the range from the last click).</summary>
    public void Click(int page, bool shift = false)
    {
        if (shift && _anchor is { } from)
        {
            for (var p = Math.Min(from, page); p <= Math.Max(from, page); p++)
            {
                _chosen.Add(p);
            }
        }
        else if (!_chosen.Remove(page))
        {
            _chosen.Add(page);
        }
        _anchor = page;
        ToBox();
    }

    /// <summary>Tests: choose the turn (-1, 1, 2).</summary>
    public void Turn(int quarterTurns)
    {
        if (_turns is not null)
        {
            _turns[quarterTurns switch { -1 => 0, 2 => 1, _ => 2 }].IsChecked = true;
        }
    }

    /// <summary>Takes the choice when there is no problem (Enter, the button, tests).</summary>
    public void Accept()
    {
        Check();
        if (Problem is not null)
        {
            return;
        }
        Result = new PdfPagesChoice(PagesText.Trim(), QuarterTurns);
        Close();
    }

    private static string TitleOf(PdfPagesMode mode) => mode switch
    {
        PdfPagesMode.Split => "Split PDF files",
        PdfPagesMode.Rotate => "Rotate PDF pages",
        _ => "Delete PDF pages",
    };

    private static string ConfirmOf(PdfPagesMode mode) => mode switch
    {
        PdfPagesMode.Split => "Split",
        PdfPagesMode.Rotate => "Rotate",
        _ => "Delete",
    };

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string MetaOf(PdfPagesRequest request)
    {
        var pages = string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T("{0} pages"), request.PageCount);
        if (request.FileNames is { Count: > 1 } && request.OpenFile is not null)
        {
            // the file box names the one shown
            return string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T("the same pages of all {0} files"), request.Files);
        }
        var more = request.Files > 1
            ? " · " + string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T("the same pages of all {0} files"), request.Files)
            : string.Empty;
        return request.FileName + " · " + pages + more;
    }

    private static string Count(string pattern, int count) =>
        string.Format(System.Globalization.CultureInfo.CurrentCulture, Core.Localization.Localizer.T(pattern), count);
#pragma warning restore CA1863

    private Border MakeTile(int page)
    {
        var image = new Image { Width = TileWidth - 12, Height = ImageHeight, Stretch = Stretch.Uniform, RenderTransformOrigin = RelativePoint.Center };
        var check = new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(10),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 4, 0),
            IsVisible = false,
            Child = Nc.Icon(Nc.Icons.Check, 12, null, 2),
        };
        check.SetValue(Avalonia.Controls.Documents.TextElement.ForegroundProperty, Brushes.White);
        check.Bind(Border.BackgroundProperty, check.GetResourceObservable("NcAccentBrush"));
        var number = new TextBlock { Text = (page + 1).ToString(System.Globalization.CultureInfo.CurrentCulture), Classes = { "noloc" }, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center };
        number.Bind(TextBlock.ForegroundProperty, number.GetResourceObservable("NcMutedBrush"));
        // the page's outline: a white page on a white dialog is seen by its edge
        var sheet = new Border { BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = image };
        sheet.Bind(Border.BorderBrushProperty, sheet.GetResourceObservable("NcLineBrush"));
        image.Width = double.NaN;
        image.Height = double.NaN;
        image.MaxWidth = TileWidth - 14;
        image.MaxHeight = ImageHeight;
        var stack = new StackPanel { Spacing = 4 };
        stack.Children.Add(new Panel { Height = ImageHeight, Children = { sheet, check } });
        stack.Children.Add(number);
        var tile = new Border
        {
            Width = TileWidth,
            Padding = new Thickness(6),
            Margin = new Thickness(4),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2),
            BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = stack,
        };
        tile.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(tile).Properties.IsLeftButtonPressed)
            {
                Click(page, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                e.Handled = true;
            }
        };
        _tiles.Add((tile, image, check));
        return tile;
    }

    private void OnKeys(object? sender, KeyEventArgs e)
    {
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.A && e.KeyModifiers == command && !_box.IsFocused)
        {
            _chosen.UnionWith(Enumerable.Range(0, _pageCount));
            ToBox();
            e.Handled = true;
        }
    }

    /// <summary>The chosen pages into the box.</summary>
    private void ToBox()
    {
        _syncing = true;
        _box.Text = PdfPages.Text(_chosen);
        _syncing = false;
        ShowChosen();
    }

    /// <summary>The box's pages onto the thumbnails (when it can be read).</summary>
    private void FromBox()
    {
        if (_syncing)
        {
            return;
        }
        var pages = PdfPages.Parse(_box.Text, _pageCount, out var error);
        if (error is null)
        {
            _chosen.Clear();
            if ((_box.Text ?? string.Empty).Trim().Length > 0)
            {
                _chosen.UnionWith(pages);
            }
        }
        ShowChosen();
    }

    private void ShowChosen()
    {
        for (var page = 0; page < _tiles.Count; page++)
        {
            var (tile, _, check) = _tiles[page];
            var chosen = _chosen.Contains(page);
            check.IsVisible = chosen;
            if (chosen)
            {
                tile.Bind(Border.BorderBrushProperty, tile.GetResourceObservable("NcAccentBrush"));
                tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable("NcAccentSoftBrush"));
            }
            else
            {
                tile.BorderBrush = Brushes.Transparent;
                tile.Background = Brushes.Transparent;
            }
        }
        ShowTurns();
        Check();
    }

    /// <summary>To rotate: the pages that turn shown turned (every page while none is chosen).</summary>
    private void ShowTurns()
    {
        if (_turns is null)
        {
            return;
        }
        var angle = QuarterTurns * 90;
        var everyPage = PagesText.Trim().Length == 0;
        for (var page = 0; page < _tiles.Count; page++)
        {
            _tiles[page].Image.RenderTransform = everyPage || _chosen.Contains(page) ? new RotateTransform(angle) : null;
        }
        Check();
    }

    /// <summary>The problem of the choice and the line saying what will happen.</summary>
    private void Check()
    {
        var text = PagesText.Trim();
        var groups = PdfPages.ParseGroups(text, _pageCount, out var error);
        var pages = groups.SelectMany(g => g).Distinct().Count();
        Problem = error;
        string summary;
        switch (_request.Mode)
        {
            case PdfPagesMode.Split:
                summary = text.Length == 0 ? Count("A file for each of the {0} pages", _pageCount) : Count("{0} files, one for each range", groups.Count);
                break;
            case PdfPagesMode.Rotate:
                summary = Count("{0} pages turned", text.Length == 0 ? _pageCount : pages);
                break;
            default:
                if (text.Length == 0)
                {
                    Problem ??= Core.Localization.Localizer.T("Choose the pages to delete.");
                }
                else if (error is null && pages >= _pageCount)
                {
                    Problem = Core.Localization.Localizer.T("A PDF cannot be left without pages.");
                }
                summary = Count("{0} pages deleted; the original goes to the Recycle Bin", pages);
                break;
        }
        _summary.Text = Problem ?? summary;
        _summary.Classes.Set("bad", Problem is not null);
        if (_confirm is not null)
        {
            _confirm.IsEnabled = Problem is null;
        }
    }

    /// <summary>Draws the thumbnails in view (and a row around them) that are not drawn yet.</summary>
    private void DrawVisible()
    {
        if (_tiles.Count == 0)
        {
            return;
        }
        var top = _scroll.Offset.Y - ImageHeight;
        var bottom = _scroll.Offset.Y + _scroll.Viewport.Height + ImageHeight;
        for (var page = 0; page < _tiles.Count; page++)
        {
            if (_drawn[page])
            {
                continue;
            }
            var tile = _tiles[page].Tile;
            var y = tile.Bounds.Y;
            if (tile.Bounds.Height > 0 && (y + tile.Bounds.Height < top || y > bottom))
            {
                continue;
            }
            _drawn[page] = true;
            _ = DrawAsync(page);
        }
    }

    private async Task DrawAsync(int page)
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var generation = _generation;
        try
        {
            if (await _render(page, (int)Math.Ceiling((TileWidth - 12) * scale)) is { } bitmap && generation == _generation && page < _tiles.Count)
            {
                _tiles[page].Image.Source = bitmap;
            }
        }
        catch (IOException)
        {
            // a page that cannot be drawn keeps its empty place
        }
    }
}
