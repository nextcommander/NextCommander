using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using NextCommander.App.Services.Design;
using NextCommander.App.Services.Pictures;
using NextCommander.Core.Imaging;
using NextCommander.Core.Operations;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using SkiaSharp;

namespace NextCommander.App.Views.Tools;

/// <summary>What the picture tool works on and what it can do in the main window.</summary>
public sealed record PictureToolRequest(IReadOnlyList<VfsEntry> Pictures, int LeftOut, PictureOptions Options, VfsPath? OtherFolder, ProviderRegistry Registry)
{
    /// <summary>Where originals replaced in place go (null: deleted for good).</summary>
    public ITrashService? Trash { get; init; }

    /// <summary>The questions of the job (an error: retry / skip).</summary>
    public IJobInteraction? Interaction { get; init; }

    /// <summary>The settings are kept for the next time.</summary>
    public Action<PictureOptions>? Save { get; init; }

    /// <summary>The job ended (the main window keeps it for Ctrl+Z, writes the log and reads the panels again).</summary>
    public Action<FileJob>? JobDone { get; init; }

    /// <summary>Ctrl+Z of the main window (after replacing in place).</summary>
    public Func<Task>? Undo { get; init; }

    /// <summary>Shows a folder in the active panel.</summary>
    public Func<VfsPath, Task>? OpenFolder { get; init; }
}

/// <summary>A picture of the tool: its file, what was read of it, its small picture, how its making went.</summary>
public sealed class PictureItem(VfsEntry entry)
{
    public VfsEntry Entry { get; } = entry;

    public PictureInfo? Info { get; set; }

    public bool HasGps { get; set; }

    /// <summary>What the picture's data says (camera, date taken ..., every tag); null until it is read.</summary>
    public NextCommander.Columns.PhotoDetails? Details { get; set; }

    /// <summary>The small picture as the camera stored it.</summary>
    public SKBitmap? Stored { get; set; }

    /// <summary>"", "run", "ok" or "fail".</summary>
    public string Status { get; set; } = string.Empty;
}

/// <summary>
/// Tools > Picture tool after the user's template (6 December 2026): the picture before / after on the left with its
/// notes, the strip of pictures below it (× takes one out), the settings in cards on the right (size presets and
/// modes, format and quality, turn and the camera's orientation, the photo data, where to save and what to do with a
/// name that is taken), the estimated sizes in the footer; the job runs in the window (Stop), then Undo / Open folder.
/// </summary>
public sealed class PictureToolView : UserControl, IPanelTool
{
    private const string IconSize = "M15 3h6v6M9 21H3v-6M21 3l-7 7M3 21l7-7";
    private const string IconFormat = "M14 3H6a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V9zM14 3v6h6";
    private const string IconTurn = "M20 11a8 8 0 1 0-2.3 5.7M20 4v7h-7";
    private const string IconTurnLeft = "M4 11a8 8 0 1 1 2.3 5.7M4 4v7h7";
    private const string IconHalf = "M12 4a8 8 0 1 1-8 8M4 4v8h8";
    private const string IconAngle = "M4 20h16M4 20 17 7M10 20a6 6 0 0 0-1.8-4.2";
    private const string IconNone = "M20 12a8 8 0 1 1-16 0a8 8 0 1 1 16 0zM6.5 6.5l11 11";
    private const string IconTag = "M20 12 12 20 4 12V4h8zM9.5 8a1.5 1.5 0 1 1-3 0a1.5 1.5 0 1 1 3 0z";
    private const string IconFolder = "M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z";
    private const string IconPin = "M12 21s7-6.5 7-12a7 7 0 0 0-14 0c0 5.5 7 12 7 12zM14.5 9a2.5 2.5 0 1 1-5 0a2.5 2.5 0 1 1 5 0z";
    private const string IconAlert = "M12 4 2 20h20zM12 10v4M12 17h.01";
    private const string IconInfo = "M21 12a9 9 0 1 1-18 0a9 9 0 1 1 18 0zM12 11v5M12 8h.01";
    private const string IconCopy = "M9 9h11v11H9zM5 15H4V4h11v1";
    private const string IconExport = "M12 3v12M7 8l5-5 5 5M5 15v4a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2v-4";
    private const string IconCheck = "m5 12 5 5 9-10";
    private const string IconMinus = "M5 12h14";
    private const string IconX = "M6 6l12 12M18 6 6 18";
    private const string IconLeft = "m15 6-6 6 6 6";
    private const string IconRight = "m9 6 6 6-6 6";

    private static readonly (PictureResize Mode, string Name)[] s_modes =
    [
        (PictureResize.LongestSide, "Longest side"), (PictureResize.ShortestSide, "Shortest side"), (PictureResize.Width, "Width"),
        (PictureResize.Height, "Height"), (PictureResize.Percent, "Percent"), (PictureResize.Fit, "Fit in a box"),
    ];

    private static readonly (PictureFormat Format, string Name)[] s_formats =
        [(PictureFormat.Keep, "Keep"), (PictureFormat.Jpeg, "JPEG"), (PictureFormat.Png, "PNG"), (PictureFormat.Webp, "WebP"), (PictureFormat.Avif, "AVIF")];

    private static readonly (PictureRotation Rotation, string Icon, string Name)[] s_turns =
    [
        (PictureRotation.None, IconNone, "No turn"), (PictureRotation.Left, IconTurnLeft, "90° left"),
        (PictureRotation.Half, IconHalf, "180°"), (PictureRotation.Right, IconTurn, "90° right"),
        (PictureRotation.Custom, IconAngle, "Any angle"),
    ];

    private enum RunState
    {
        Idle,
        Running,
        Done,
    }

    private readonly PictureToolRequest _request;
    private readonly PictureOptions _o;
    private readonly List<PictureItem> _items;
    private readonly HashSet<string> _existing = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<PictureItem, SKBitmap> _previews = [];
    private int _current;
    private bool _after = true;
    private bool _updating;
    private RunState _state;
    private PictureJob? _job;

    // the stage
    private readonly Image _stageImage = new() { Stretch = Stretch.Uniform, Margin = new Thickness(24, 30, 24, 40) };
    private readonly WrapPanel _tags = new() { Margin = new Thickness(14, 12, 180, 0), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly RadioButton[] _views;
    private readonly Border _viewBox;
    private readonly Button _prev;
    private readonly Button _next;
    private readonly TextBlock _dims = new() { Foreground = Brushes.White, FontSize = 12.5, Classes = { "noloc" } };
    private readonly Border _dimsBox;
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private readonly ScrollViewer _stripScroll;

    // the settings
    private readonly TextBlock _sizeSummary = Small();
    private readonly List<(string Key, ToggleButton Chip)> _presetChips = [];
    private readonly ComboBox _mode = new() { ItemsSource = s_modes.Select(m => m.Name).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _pixels = Number();
    private readonly TextBox _boxWidth = Number();
    private readonly TextBox _boxHeight = Number();
    private readonly TextBlock _pixelsUnit = Unit("px");
    private readonly StackPanel _sizeValues = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _sizeRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border _sizeNote = Note(IconAlert, "bad");
    private readonly CheckBox _enlarge = new();
    private readonly TextBlock _enlargeHint = Small();
    private readonly StackPanel _enlargeRow;
    private readonly TextBlock _formatSummary = Small();
    private readonly List<(PictureFormat Format, ToggleButton Chip)> _formatChips = [];
    private readonly Slider _quality = new() { Minimum = 40, Maximum = 100, SmallChange = 1, LargeChange = 5, IsSnapToTickEnabled = true, TickFrequency = 1 };
    private readonly TextBlock _qualityValue = new() { FontWeight = FontWeight.SemiBold, MinWidth = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
    private readonly TextBlock _qualityHint = Small();
    private readonly StackPanel _qualityRows;
    private readonly Border _losslessNote = Note(IconInfo, "", "PNG is lossless; it has no quality setting.");
    private readonly Border _pngNote = Note(IconAlert, "warn", "Photos usually grow when they become PNG.");
    private readonly List<(PictureRotation Rotation, ToggleButton Button)> _turnButtons = [];
    private readonly TextBlock _turnLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), FontSize = 12.5 };
    private readonly TextBox _angle = new() { Width = 76, TextAlignment = TextAlignment.Right, Classes = { "noloc" } };
    private readonly Slider _angleSlider = new() { Minimum = -45, Maximum = 45, SmallChange = 0.5, LargeChange = 5, TickFrequency = 0.5, IsSnapToTickEnabled = true };
    private readonly Border _angleNote = Note(IconAlert, "bad");
    private readonly CheckBox _cropAngle = new();
    private readonly StackPanel _angleRows = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly CheckBox _autoOrient = new();
    private readonly TextBlock _autoOrientHint = Small();
    private readonly CheckBox _keepExif = new();
    private readonly CheckBox _removeGps = new();
    private readonly TextBlock _gpsHint = Small();
    private readonly StackPanel _facts = new() { Spacing = 3, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock _factsTitle = Small();
    private readonly Expander _allData = new() { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(8, 6) };
    private readonly StackPanel _allDataList = new() { Spacing = 2 };
    private PictureItem? _detailsShown;
    private readonly Button _copyData = Nc.Button("Copy", "sm", icon: IconCopy);
    private readonly Button _exportData = Nc.Button("Export…", "sm", icon: IconExport);
    private readonly Button _exportAllData = Nc.Button("Export all…", "sm", icon: IconExport);
    private readonly TextBox _author = DataBox("Author");
    private readonly TextBox _copyright = DataBox("Copyright");
    private readonly TextBox _description = DataBox("Description");
    private readonly TextBox _shift = new() { Width = 110, PlaceholderText = "+0", Classes = { "noloc", "nc-mono" } };
    private readonly Border _shiftNote = Note(IconAlert, "bad");
    private readonly Button _writeOriginals = Nc.Button("Write into the originals…", "sm");
    private readonly TextBlock _originalsText = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly Button _originalsYes = Nc.Button("Write", "sm primary");
    private readonly Button _originalsNo = Nc.Button("Cancel", "sm");
    private readonly Button _originalsUndo = Nc.Button("Undo", "sm");
    private readonly Border _originalsBox = new() { IsVisible = false, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 8, 0, 0) };
    private List<(PictureItem Item, byte[] Before)>? _originalsDone;
    private bool _writingOriginals;
    private readonly WrapPanel _dataButtons = new() { Margin = new Thickness(0, 8, 0, 0), ItemSpacing = 6, LineSpacing = 6 };
    private readonly RadioButton _toOther = new() { GroupName = "pictureDest" };
    private readonly RadioButton _toSame = new() { GroupName = "pictureDest" };
    private readonly RadioButton _toPlace = new() { GroupName = "pictureDest" };
    private readonly Border _otherBox;
    private readonly Border _sameBox;
    private readonly Border _placeBox;
    private readonly TextBox _suffix = new() { Width = 130, Classes = { "noloc", "nc-mono" } };
    private readonly TextBlock _suffixSample = Small();
    private readonly StackPanel _suffixRow;
    private readonly Border _suffixNote = Note(IconAlert, "bad");
    private readonly Grid _conflictRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border _conflictNote = Note(IconAlert, "warn");
    private readonly ComboBox _conflict = new() { ItemsSource = new[] { "New name: “… (2)”", "Overwrite", "Skip" } };
    private readonly Border _replaceNote = Note(IconAlert, "warn");
    private readonly TextBlock _nameFrom = Mono();
    private readonly TextBlock _nameTo = Mono();
    private readonly List<Control> _settingsInputs = [];

    // the footer
    private readonly TextBlock _summary = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _saving = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBlock _summaryDetail = Small();
    private readonly ProgressBar _progress = new() { Height = 4, MinHeight = 4, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    private readonly StackPanel _footerButtons = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _cancel = Nc.Button("Cancel", key: "Esc");
    private readonly Button _start = Nc.Button("Save", "primary", "Ctrl+Enter");
    private readonly Button _stop = Nc.Button("Stop");
    private readonly Button _undo = Nc.Button("Undo");
    private readonly Button _openFolder = Nc.Button("Open folder");
    private readonly Button _close = Nc.Button("Close", "primary");
    private readonly Border _toast = new() { IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 80), Padding = new Thickness(14, 8), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1) };
    private readonly TextBlock _toastText = new() { FontSize = 13 };
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.4) };

    public PictureToolView(PictureToolRequest request)
    {
        _request = request;
        _o = request.Options.Clone();
        // these belong to one batch: never carried over from the last use
        _o.Description = string.Empty;
        _o.DateShiftMinutes = 0;
        if (_o.Output == PictureOutput.OtherPanel && request.OtherFolder is null)
        {
            _o.Output = PictureOutput.SameFolder;
        }
        if (_o.Format == PictureFormat.Avif && !SystemPictureConverter.CanWriteAvif)
        {
            _o.Format = PictureFormat.Jpeg; // AVIF chosen on a computer that could write it
        }
        _items = [.. request.Pictures.Select(p => new PictureItem(p))];
        Focusable = true;
        this[!BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        this[!ForegroundProperty] = new DynamicResourceExtension("NcTextBrush");

        (_viewBox, _views) = Nc.Segmented(["Before", "After"], 1);
        _prev = StageButton(IconLeft, "Previous", HorizontalAlignment.Left);
        _next = StageButton(IconRight, "Next", HorizontalAlignment.Right);
        _dimsBox = new Border
        {
            Child = _dims,
            Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 4),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 0, 12),
        };
        _stripScroll = new ScrollViewer { Content = _strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _enlargeRow = Toggle(_enlarge, "Enlarge small pictures", _enlargeHint);
        _qualityRows = new StackPanel();
        _suffixRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { _suffix, _suffixSample } };
        _otherBox = Destination(_toOther, "To the other panel", request.OtherFolder?.ToDisplayString() ?? string.Empty);
        _sameBox = Destination(_toSame, "Next to the original, with a suffix", FolderOfPictures(), _suffixRow, _suffixNote);
        _placeBox = Destination(_toPlace, "In place of the originals", "The originals go to the Recycle Bin", danger: true);
        _sizeSummary.Classes.Add("noloc");
        _formatSummary.Classes.Add("noloc");
        _toast.Child = _toastText;
        _toast[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        _toast[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineStrongBrush");
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            _toast.IsVisible = false;
        };

        Content = new Panel { Children = { BuildLayout(), _toast } };
        Wire();
        ShowOptions();
        Update();
        AttachedToVisualTree += async (_, _) =>
        {
            if (!_loading)
            {
                _loading = true; // once: moving between the panel and its page attaches it again
                await LoadAsync();
            }
        };
        SizeChanged += (_, e) => FitColumns(e.NewSize.Width, e.NewSize.Height);
    }

    private bool _loading;
    private bool _released;
    private Grid? _main;
    private Border? _settingsSide;
    private bool? _stacked;

    /// <summary>Raised by Close, Cancel, Esc and Open folder: the main window takes the view away and calls <see cref="Release"/>.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>What the tool was opened with.</summary>
    public PictureToolRequest Request => _request;

    object IPanelTool.Request => _request;

    public string ToolName => "Picture tool";

    public string ToolCommand => "nc_PictureTool";

    /// <summary>The tool is busy saving (closing it stops the job).</summary>
    public bool IsRunning => _state == RunState.Running;

    /// <summary>The tip of its page's tab: the folder of the pictures.</summary>
    public string PageText => FolderOfPictures();

    private void RequestClose() => CloseRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Done with the tool: reading and a running job stop, the pictures in memory go.</summary>
    public void Release()
    {
        if (_released)
        {
            return;
        }
        _released = true;
        _cts.Cancel();
        _job?.Cancel();
        foreach (var item in _items)
        {
            item.Stored?.Dispose();
            item.Stored = null;
        }
        foreach (var preview in _previews.Values)
        {
            preview.Dispose();
        }
        _previews.Clear();
    }

    /// <summary>
    /// Over a panel the room is smaller: the settings column gets narrower, and below 760 pixels the settings go under
    /// the picture so it keeps the whole width (when there is the height for both).
    /// </summary>
    private void FitColumns(double width, double height)
    {
        if (_main is not { } main || _settingsSide is not { } right || width <= 0)
        {
            return;
        }
        var stacked = width < 760 && height >= 640;
        if (stacked != _stacked)
        {
            _stacked = stacked;
            main.ColumnDefinitions = stacked ? new ColumnDefinitions("*") : new ColumnDefinitions("*,410");
            main.RowDefinitions = stacked ? new RowDefinitions("5*,6*") : new RowDefinitions("*");
            Grid.SetColumn(right, stacked ? 0 : 1);
            Grid.SetRow(right, stacked ? 1 : 0);
            right.BorderThickness = stacked ? new Thickness(0, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        }
        if (!stacked)
        {
            main.ColumnDefinitions[1].Width = new GridLength(width < 760 ? 330 : width < 980 ? 360 : 410);
        }
    }

    /// <summary>Whether the settings are under the picture (a narrow panel).</summary>
    internal bool IsStacked => _stacked == true;

    /// <summary>The settings as the window shows them.</summary>
    public PictureOptions Options => _o.Clone();

    /// <summary>The pictures in the list (× takes them out).</summary>
    public IReadOnlyList<PictureItem> Items => _items;

    /// <summary>The picture shown on the stage.</summary>
    public PictureItem? Current => _current >= 0 && _current < _items.Count ? _items[_current] : null;

    /// <summary>Done reading the pictures (tests).</summary>
    public Task PicturesRead => _read.Task;

    private readonly TaskCompletionSource _read = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The job running or run last (tests).</summary>
    internal PictureJob? Job => _job;

    internal string SummaryText => (_summary.Text ?? string.Empty) + (_saving.IsVisible ? " " + _saving.Text : string.Empty);

    internal string DimsText => _dims.Text ?? string.Empty;

    internal IEnumerable<string> TagTexts => _tags.Children.OfType<Border>().Select(b => (b.Child as StackPanel)?.Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? string.Empty);

    internal Button StartButton => _start;

    // ---------- layout ----------

    private Control BuildLayout()
    {
        // left: the stage and the strip
        var stage = new Grid { ClipToBounds = true, Children = { _stageImage, _tags, _prev, _next, _dimsBox } };
        stage[!Panel.BackgroundProperty] = new DynamicResourceExtension("NcSurface3Brush");
        var viewHolder = new Border { Child = _viewBox, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 14, 0) };
        stage.Children.Add(viewHolder);
        var stripBar = new Border { Child = _stripScroll, Padding = new Thickness(12, 10), BorderThickness = new Thickness(0, 1, 0, 0) };
        stripBar[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        stripBar[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");
        var left = new DockPanel();
        DockPanel.SetDock(stripBar, Dock.Bottom);
        left.Children.AddRange([stripBar, stage]);

        // right: the cards
        var cards = new StackPanel { Spacing = 10, Margin = new Thickness(16, 14, 16, 18) };
        cards.Children.Add(SizeCard());
        cards.Children.Add(FormatCard());
        cards.Children.Add(TurnCard());
        cards.Children.Add(ExifCard());
        cards.Children.Add(DestinationCard());
        var right = new Border { Child = new ScrollViewer { Content = cards }, BorderThickness = new Thickness(1, 0, 0, 0) };
        right[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("*,410") };
        _main = main;
        _settingsSide = right;
        Grid.SetColumn(right, 1);
        main.Children.AddRange([left, right]);

        // the footer
        var sum = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new WrapPanel { Children = { _summary, _saving } }, _summaryDetail, _progress },
        };
        var footer = new DockPanel();
        DockPanel.SetDock(_footerButtons, Dock.Right);
        footer.Children.AddRange([_footerButtons, sum]);
        var footerBar = new Border { Child = footer, Padding = new Thickness(16, 12), BorderThickness = new Thickness(0, 1, 0, 0) };
        footerBar[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        footerBar[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        var root = new DockPanel();
        DockPanel.SetDock(footerBar, Dock.Bottom);
        root.Children.AddRange([footerBar, main]);
        return root;
    }

    private Border SizeCard()
    {
        var chips = new WrapPanel();
        foreach (var preset in PictureOptions.Presets)
        {
            var chip = Chip(preset.Name, preset.Pixels > 0 ? preset.Pixels.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
            _presetChips.Add((preset.Key, chip));
            chips.Children.Add(chip);
        }
        var custom = Chip("Custom", null);
        _presetChips.Add(("custom", custom));
        chips.Children.Add(custom);
        Grid.SetColumn(_sizeValues, 1);
        _sizeRow.Children.AddRange([_mode, _sizeValues]);
        _settingsInputs.AddRange([_mode, _pixels, _boxWidth, _boxHeight, _enlarge]);
        return Card(IconSize, "Size", _sizeSummary, chips, _sizeRow, _sizeNote, _enlargeRow);
    }

    private Border FormatCard()
    {
        var chips = new WrapPanel();
        foreach (var (format, name) in s_formats.Where(f => f.Format != PictureFormat.Avif || SystemPictureConverter.CanWriteAvif))
        {
            var chip = Chip(name, null, translate: format == PictureFormat.Keep);
            _formatChips.Add((format, chip));
            chips.Children.Add(chip);
        }
        var label = new TextBlock { Text = "Quality", FontSize = 12.5, MinWidth = 52, VerticalAlignment = VerticalAlignment.Center };
        label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        var range = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        Grid.SetColumn(_quality, 1);
        Grid.SetColumn(_qualityValue, 2);
        range.Children.AddRange([label, _quality, _qualityValue]);
        var hints = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Margin = new Thickness(62, 0, 44, 0) };
        var small = Small("Smaller file");
        var best = Small("Best quality");
        best.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(_qualityHint, 1);
        Grid.SetColumn(best, 2);
        hints.Children.AddRange([small, _qualityHint, best]);
        _qualityRows.Children.AddRange([range, hints]);
        _settingsInputs.Add(_quality);
        return Card(IconFormat, "Format", _formatSummary, chips, _qualityRows, _losslessNote, _pngNote);
    }

    private Border TurnCard()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var (rotation, icon, name) in s_turns)
        {
            var button = new ToggleButton { Content = Glyph(icon, 16), Width = 40, Height = 34, Classes = { "nc-chip" }, Padding = new Thickness(0) };
            ToolTip.SetTip(button, name);
            Avalonia.Automation.AutomationProperties.SetName(button, name);
            _turnButtons.Add((rotation, button));
            row.Children.Add(button);
        }
        row.Children.Add(_turnLabel);
        // any angle (user's request, 7 December 2026): typed, or with the slider for a few degrees of a crooked horizon
        var angleLabel = new TextBlock { Text = "Angle", FontSize = 12.5, MinWidth = 52, VerticalAlignment = VerticalAlignment.Center };
        angleLabel[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        var angleBox = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { _angle, Unit("°") } };
        var angleRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 10 };
        Grid.SetColumn(_angleSlider, 1);
        Grid.SetColumn(angleBox, 2);
        angleRow.Children.AddRange([angleLabel, _angleSlider, angleBox]);
        Avalonia.Automation.AutomationProperties.SetName(_angle, "Angle");
        var angleHint = Small("Clockwise; a negative angle turns to the left.");
        angleHint.Margin = new Thickness(62, 0, 0, 0);
        _angleRows.Children.AddRange([angleRow, angleHint, _angleNote,
            Toggle(_cropAngle, "Cut off the empty corners", Small("Off: the whole picture is kept; the corners are white in a JPEG, transparent otherwise."))]);
        _settingsInputs.AddRange([_angle, _angleSlider, _cropAngle, _autoOrient]);
        return Card(IconTurn, "Turn", null, row, _angleRows, Toggle(_autoOrient, "Straighten photos taken sideways", _autoOrientHint));
    }

    private Border ExifCard()
    {
        // the data of the picture on the stage (user's request, 7 December 2026), then what goes into the new one
        _allData.Header = "All data";
        _allData.Content = new ScrollViewer { MaxHeight = 280, Content = _allDataList };
        _allData.Expanding += (_, _) => FillAllData();
        // copied as text, or exported as text, CSV or JSON (user's request, 7 December 2026)
        _dataButtons.Children.AddRange([_copyData, _exportData, _exportAllData]);
        ToolTip.SetTip(_copyData, "Copy the photo data of this picture as text");
        ToolTip.SetTip(_exportAllData, "One file with the photo data of every picture in the list");
        _copyData.Click += async (_, _) => await CopyDataAsync();
        _exportData.Click += async (_, _) => await ExportDataAsync(all: false);
        _exportAllData.Click += async (_, _) => await ExportDataAsync(all: true);
        var keep = Toggle(_keepExif, "Carry the photo data into the new picture", Small("Date taken, camera, settings, author (EXIF and XMP); kept in JPEG, PNG, WebP and AVIF."));
        _settingsInputs.AddRange([_keepExif, _removeGps]);
        // changed in the new pictures (user's request, 7 December 2026): empty fields leave the picture's own values
        var change = new TextBlock { Text = "Change in the new pictures", FontSize = 13, FontWeight = FontWeight.Medium, Margin = new Thickness(0, 14, 0, 2) };
        var changeHint = Small("Empty fields keep each picture's own; the author and copyright are kept for the next time.");
        var fields = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10, RowSpacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        var shiftBox = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _shift, Unit("h:mm") } };
        Avalonia.Automation.AutomationProperties.SetName(_shift, "Shift the date taken");
        var rows = new (string Label, Control Field)[] { ("Author", _author), ("Copyright", _copyright), ("Description", _description), ("Shift the date taken", shiftBox) };
        for (var i = 0; i < rows.Length; i++)
        {
            fields.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Text = rows[i].Label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
            Grid.SetRow(label, i);
            Grid.SetRow(rows[i].Field, i);
            Grid.SetColumn(rows[i].Field, 1);
            fields.Children.AddRange([label, rows[i].Field]);
        }
        var shiftHint = Small("Hours, or hours:minutes, such as +2 or -1:30: for a camera whose clock was wrong.");
        _settingsInputs.AddRange([_author, _copyright, _description, _shift]);
        // the same changes written into the originals themselves, without making new pictures (lossless; 7 December 2026)
        _writeOriginals.Margin = new Thickness(0, 10, 0, 0);
        ToolTip.SetTip(_writeOriginals, "Only the data is written: the pictures are not encoded again (JPEG, PNG and WebP)");
        var originalsButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0), Children = { _originalsYes, _originalsNo, _originalsUndo } };
        _originalsBox.Child = new StackPanel { Children = { _originalsText, originalsButtons } };
        _originalsBox[!Border.BackgroundProperty] = new DynamicResourceExtension("NcMwHoverBrush");
        _writeOriginals.Click += (_, _) => AskWriteOriginals();
        _originalsNo.Click += (_, _) => _originalsBox.IsVisible = false;
        _originalsYes.Click += async (_, _) => await WriteOriginalsAsync();
        _originalsUndo.Click += async (_, _) => await UndoOriginalsAsync();
        return Card(IconTag, "Photo data", _factsTitle, _facts, _allData, _dataButtons, keep, Toggle(_removeGps, "Remove the location", _gpsHint),
            change, changeHint, fields, shiftHint, _shiftNote, _writeOriginals, _originalsBox);
    }

    private Border DestinationCard()
    {
        Grid.SetColumn(_conflict, 1);
        _conflictRow.Children.AddRange([_conflictNote, _conflict]);
        var names = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), ColumnSpacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var arrow = Mono();
        arrow.Text = "→";
        Grid.SetColumn(arrow, 1);
        Grid.SetColumn(_nameTo, 2);
        names.Children.AddRange([_nameFrom, arrow, _nameTo]);
        var namesBox = new Border { Child = names, Padding = new Thickness(10, 7), CornerRadius = new CornerRadius(6) };
        namesBox[!Border.BackgroundProperty] = new DynamicResourceExtension("NcMwHoverBrush");
        _nameTo[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcTextBrush");
        _settingsInputs.AddRange([_toOther, _toSame, _toPlace, _suffix, _conflict]);
        var options = new StackPanel { Spacing = 6, Children = { _otherBox, _sameBox, _placeBox } };
        return Card(IconFolder, "Save to", null, options, _conflictRow, _replaceNote, namesBox);
    }

    private static Border Card(string icon, string title, TextBlock? summary, params Control[] children)
    {
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var name = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { Glyph(icon, 16, "NcMutedBrush"), new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center } },
        };
        if (summary is not null)
        {
            summary.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(summary, Dock.Right);
            head.Children.Add(summary);
        }
        head.Children.Add(name);
        var stack = new StackPanel { Children = { head } };
        stack.Children.AddRange(children);
        var card = new Border { Child = stack, Padding = new Thickness(14, 12), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1) };
        card[!Border.BackgroundProperty] = new DynamicResourceExtension("NcMwCardBrush");
        card[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");
        return card;
    }

    private Border Destination(RadioButton radio, string title, string detail, params Control[] below) => Destination(radio, title, detail, false, below);

    private Border Destination(RadioButton radio, string title, string detail, bool danger, params Control[] below)
    {
        var texts = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeight.Medium } } };
        var path = Small(detail);
        path.Classes.Add("noloc");
        if (!danger)
        {
            path.Classes.Add("nc-mono");
        }
        path.TextTrimming = TextTrimming.PrefixCharacterEllipsis;
        texts.Children.Add(path);
        texts.Children.AddRange(below);
        radio.VerticalAlignment = VerticalAlignment.Top;
        radio.Margin = new Thickness(0, 1, 0, 0);
        var row = new DockPanel { Children = { radio, texts } };
        DockPanel.SetDock(radio, Dock.Left);
        var box = new Border { Child = row, Padding = new Thickness(10, 9), CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Cursor = new Cursor(StandardCursorType.Hand), Tag = danger };
        box[!Border.BackgroundProperty] = new DynamicResourceExtension("NcFieldBrush");
        box.PointerReleased += (_, e) =>
        {
            if (radio.IsEnabled && e.InitialPressMouseButton == MouseButton.Left && e.Source is not TextBox)
            {
                radio.IsChecked = true;
            }
        };
        return box;
    }

    private static StackPanel Toggle(CheckBox check, string title, TextBlock hint)
    {
        check.VerticalAlignment = VerticalAlignment.Top;
        check.Content = null;
        check.MinWidth = 0;
        var texts = new StackPanel { Children = { new TextBlock { Text = title, FontSize = 13, TextWrapping = TextWrapping.Wrap }, hint } };
        var row = new DockPanel { Children = { check, texts } };
        DockPanel.SetDock(check, Dock.Left);
        check.Margin = new Thickness(0, 0, 10, 0);
        Avalonia.Automation.AutomationProperties.SetName(check, title);
        var holder = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { row } };
        texts.PointerReleased += (_, e) =>
        {
            if (check.IsEnabled && e.InitialPressMouseButton == MouseButton.Left)
            {
                check.IsChecked = check.IsChecked != true;
            }
        };
        return holder;
    }

    private static ToggleButton Chip(string text, string? small, bool translate = true)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var label = new TextBlock { Text = text };
        if (!translate)
        {
            label.Classes.Add("noloc");
        }
        content.Children.Add(label);
        if (small is not null)
        {
            var value = new TextBlock { Text = small, FontSize = 11, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
            content.Children.Add(value);
        }
        return new ToggleButton { Content = content, Classes = { "nc-chip" }, Margin = new Thickness(0, 0, 5, 5) };
    }

    private static Control Glyph(string data, double size, string? brushKey = null)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = 1.75,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
        };
        if (brushKey is null)
        {
            path.Bind(Shape.StrokeProperty, path.GetObservable(TextElement.ForegroundProperty));
        }
        else
        {
            path[!Shape.StrokeProperty] = new DynamicResourceExtension(brushKey);
        }
        return new Viewbox { Width = size, Height = size, Child = new Canvas { Width = 24, Height = 24, Children = { path } }, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    }

    private static Button StageButton(string icon, string tip, HorizontalAlignment side)
    {
        var button = new Button
        {
            Content = Glyph(icon, 16),
            Width = 34,
            Height = 34,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(17),
            Background = new SolidColorBrush(Color.FromArgb(0x73, 0, 0, 0)),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = side,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    private static TextBlock Small(string? text = null)
    {
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        return block;
    }

    private static TextBlock Mono()
    {
        var block = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc", "nc-mono" }, VerticalAlignment = VerticalAlignment.Center };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        return block;
    }

    private static TextBox DataBox(string name)
    {
        var box = new TextBox { PlaceholderText = "Unchanged", HorizontalAlignment = HorizontalAlignment.Stretch, Classes = { "noloc" } };
        Avalonia.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private static TextBox Number() => new() { Width = 96, TextAlignment = TextAlignment.Right, Classes = { "noloc" } };

    private static TextBlock Unit(string text)
    {
        var block = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        return block;
    }

    /// <summary>A note line with an icon: kind "" (faint), "warn", "bad", "ok".</summary>
    private static Border Note(string icon, string kind, string? text = null)
    {
        var brush = kind switch
        {
            "warn" => "NcWarnBrush",
            "bad" => "NcBadBrush",
            "ok" => "NcOkBrush",
            _ => "NcFaintBrush",
        };
        var block = new TextBlock { Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension(brush);
        var row = new DockPanel { Children = { Glyph(icon, 14, brush), block } };
        DockPanel.SetDock(row.Children[0], Dock.Left);
        row.Children[0].Margin = new Thickness(0, 1, 6, 0);
        row.Children[0].VerticalAlignment = VerticalAlignment.Top;
        return new Border { Child = row, Margin = new Thickness(0, 8, 0, 0) };
    }

    private static void SetNote(Border note, string? text)
    {
        note.IsVisible = text is not null;
        if (note.Child is DockPanel { Children: [_, TextBlock block] })
        {
            block.Text = text;
        }
    }

    private string FolderOfPictures() =>
        _request.Pictures.Count > 0 && _request.Pictures[0].Path.Parent is { } parent ? parent.ToDisplayString() : string.Empty;

    // ---------- events ----------

    private void Wire()
    {
        foreach (var (key, chip) in _presetChips)
        {
            chip.Click += (_, _) =>
            {
                if (key == "custom")
                {
                    if (_o.Resize == PictureResize.None)
                    {
                        _o.Resize = PictureResize.LongestSide;
                    }
                    _customChosen = true;
                }
                else
                {
                    _o.UsePreset(key);
                    _customChosen = false;
                }
                ShowOptions();
                Update();
            };
        }
        _mode.SelectionChanged += (_, _) =>
        {
            if (_updating || _mode.SelectedIndex < 0)
            {
                return;
            }
            var mode = s_modes[_mode.SelectedIndex].Mode;
            if (mode == PictureResize.Percent && _o.Resize != PictureResize.Percent)
            {
                _o.Percent = 50;
            }
            _o.Resize = mode;
            _customChosen = mode != PictureResize.LongestSide || _o.PresetKey == "custom";
            ShowOptions();
            Update();
        };
        void NumberChanged(TextBox box, Action<int> set)
        {
            box.TextChanged += (_, _) =>
            {
                if (_updating)
                {
                    return;
                }
                set(int.TryParse(box.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.CurrentCulture, out var value) ? value : -1);
                _customChosen = _o.PresetKey == "custom";
                ShowChips();
                Update();
            };
        }
        NumberChanged(_pixels, v =>
        {
            if (_o.Resize == PictureResize.Percent)
            {
                _o.Percent = v;
            }
            else
            {
                _o.Pixels = v;
            }
        });
        NumberChanged(_boxWidth, v => _o.BoxWidth = v);
        NumberChanged(_boxHeight, v => _o.BoxHeight = v);
        _enlarge.IsCheckedChanged += (_, _) => Changed(() => _o.Enlarge = _enlarge.IsChecked == true);
        foreach (var (format, chip) in _formatChips)
        {
            chip.Click += (_, _) => Changed(() => _o.Format = format, options: true);
        }
        _quality.ValueChanged += (_, _) => Changed(() => _o.Quality = (int)_quality.Value);
        foreach (var (rotation, button) in _turnButtons)
        {
            button.Click += (_, _) => Changed(() => _o.Rotation = rotation, options: true, pictures: true);
        }
        _angle.TextChanged += (_, _) =>
        {
            if (_updating)
            {
                return;
            }
            var text = (_angle.Text ?? string.Empty).Trim().Replace("°", string.Empty, StringComparison.Ordinal);
            _o.Angle = double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var value)
                || double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value) ? value : double.NaN;
            if (!double.IsNaN(_o.Angle))
            {
                _updating = true;
                _angleSlider.Value = Math.Clamp(_o.Angle, _angleSlider.Minimum, _angleSlider.Maximum);
                _updating = false;
            }
            RefreshPictures();
            Update();
        };
        _angleSlider.ValueChanged += (_, _) => Changed(() =>
        {
            _o.Angle = Math.Round(_angleSlider.Value, 1);
            _updating = true;
            SetText(_angle, AngleText(_o.Angle));
            _updating = false;
        }, pictures: true);
        _author.TextChanged += (_, _) => Changed(() => _o.Author = _author.Text ?? string.Empty);
        _copyright.TextChanged += (_, _) => Changed(() => _o.Copyright = _copyright.Text ?? string.Empty);
        _description.TextChanged += (_, _) => Changed(() => _o.Description = _description.Text ?? string.Empty);
        _shift.TextChanged += (_, _) => Changed(() => _o.DateShiftMinutes = PictureOptions.ParseShift(_shift.Text) ?? PictureOptions.InvalidShift);
        _cropAngle.IsCheckedChanged += (_, _) => Changed(() => _o.CropAngle = _cropAngle.IsChecked == true, pictures: true);
        _autoOrient.IsCheckedChanged += (_, _) => Changed(() => _o.AutoOrient = _autoOrient.IsChecked == true, pictures: true);
        _keepExif.IsCheckedChanged += (_, _) => Changed(() =>
        {
            _o.KeepMetadata = _keepExif.IsChecked == true;
            if (!_o.KeepMetadata)
            {
                _o.RemoveLocation = true;
            }
        }, options: true);
        _removeGps.IsCheckedChanged += (_, _) => Changed(() => _o.RemoveLocation = _removeGps.IsChecked == true);
        _toOther.IsCheckedChanged += (_, _) => Destination(PictureOutput.OtherPanel, _toOther);
        _toSame.IsCheckedChanged += (_, _) => Destination(PictureOutput.SameFolder, _toSame);
        _toPlace.IsCheckedChanged += (_, _) => Destination(PictureOutput.Replace, _toPlace);
        _suffix.TextChanged += (_, _) => Changed(() => _o.Suffix = _suffix.Text ?? string.Empty);
        _conflict.SelectionChanged += (_, _) => Changed(() => _o.Conflict = (PictureConflict)Math.Max(0, _conflict.SelectedIndex));
        _views[0].IsCheckedChanged += (_, _) =>
        {
            _after = _views[1].IsChecked == true;
            ShowStage();
        };
        _views[1].IsCheckedChanged += (_, _) =>
        {
            _after = _views[1].IsChecked == true;
            ShowStage();
        };
        _prev.Click += (_, _) => Go(-1);
        _next.Click += (_, _) => Go(1);
        _cancel.Click += (_, _) => RequestClose();
        _start.Click += async (_, _) => await StartAsync();
        _stop.Click += (_, _) => _job?.Cancel();
        _undo.Click += async (_, _) => await UndoAsync();
        _openFolder.Click += async (_, _) =>
        {
            if (_request.OpenFolder is { } open && OutputFolder() is { } folder)
            {
                await open(folder);
            }
            RequestClose();
        };
        _close.Click += (_, _) => RequestClose();
    }

    private bool _customChosen;

    private void Changed(Action change, bool options = false, bool pictures = false)
    {
        if (_updating)
        {
            return;
        }
        change();
        if (options)
        {
            ShowOptions();
        }
        if (pictures)
        {
            RefreshPictures();
        }
        Update();
    }

    private void Destination(PictureOutput output, RadioButton radio)
    {
        if (!_updating && radio.IsChecked == true)
        {
            Changed(() => _o.Output = output, options: true);
        }
    }

    // ---------- showing the settings ----------

    /// <summary>Puts the settings into the controls (without their change events).</summary>
    private void ShowOptions()
    {
        _updating = true;
        ShowChips();
        _mode.SelectedIndex = Math.Max(0, Array.FindIndex(s_modes, m => m.Mode == _o.Resize));
        _sizeRow.IsVisible = _o.Resize != PictureResize.None;
        _enlargeRow.IsVisible = _o.Resize != PictureResize.None;
        _sizeValues.Children.Clear();
        string Text(int value) => value > 0 ? value.ToString(System.Globalization.CultureInfo.CurrentCulture) : string.Empty;
        if (_o.Resize == PictureResize.Fit)
        {
            SetText(_boxWidth, Text(_o.BoxWidth));
            SetText(_boxHeight, Text(_o.BoxHeight));
            _sizeValues.Children.AddRange([_boxWidth, Unit("×"), _boxHeight, Unit("px")]);
        }
        else
        {
            SetText(_pixels, Text(_o.Resize == PictureResize.Percent ? _o.Percent : _o.Pixels));
            _pixelsUnit.Text = _o.Resize == PictureResize.Percent ? "%" : "px";
            _sizeValues.Children.AddRange([_pixels, _pixelsUnit]);
        }
        _enlarge.IsChecked = _o.Enlarge;
        foreach (var (format, chip) in _formatChips)
        {
            chip.IsChecked = _o.Format == format;
        }
        _quality.Value = Math.Clamp(_o.Quality, 40, 100);
        foreach (var (rotation, button) in _turnButtons)
        {
            button.IsChecked = _o.Rotation == rotation;
        }
        _angleRows.IsVisible = _o.Rotation == PictureRotation.Custom;
        if (!double.IsNaN(_o.Angle))
        {
            SetText(_angle, AngleText(_o.Angle));
            _angleSlider.Value = Math.Clamp(_o.Angle, _angleSlider.Minimum, _angleSlider.Maximum);
        }
        _cropAngle.IsChecked = _o.CropAngle;
        SetText(_author, _o.Author);
        SetText(_copyright, _o.Copyright);
        SetText(_description, _o.Description);
        if (_o.DateShiftMinutes != PictureOptions.InvalidShift && PictureOptions.ParseShift(_shift.Text) != _o.DateShiftMinutes)
        {
            _shift.Text = PictureOptions.ShiftText(_o.DateShiftMinutes);
        }
        _autoOrient.IsChecked = _o.AutoOrient;
        _keepExif.IsChecked = _o.KeepMetadata;
        _removeGps.IsChecked = _o.RemoveLocation || !_o.KeepMetadata;
        _toOther.IsChecked = _o.Output == PictureOutput.OtherPanel;
        _toSame.IsChecked = _o.Output == PictureOutput.SameFolder;
        _toPlace.IsChecked = _o.Output == PictureOutput.Replace;
        _toOther.IsEnabled = _request.OtherFolder is not null;
        if (_suffix.Text != _o.Suffix)
        {
            _suffix.Text = _o.Suffix;
        }
        _conflict.SelectedIndex = (int)_o.Conflict;
        _updating = false;
    }

    private static string AngleText(double angle) => angle.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture);

    private void ShowChips()
    {
        var key = _customChosen && _o.Resize != PictureResize.None ? "custom" : _o.PresetKey;
        foreach (var (chipKey, chip) in _presetChips)
        {
            chip.IsChecked = chipKey == key;
        }
    }

    private static void SetText(TextBox box, string text)
    {
        if (box.Text != text)
        {
            box.Text = text;
        }
    }

    // ---------- the state of everything ----------

    private IEnumerable<PictureItem> Read => _items.Where(i => i.Info is not null);

    private (int Width, int Height) UprightOf(PictureItem item) =>
        item.Info is { } info ? _o.Upright(info.Width, info.Height, info.Sideways) : (0, 0);

    private (int Width, int Height, bool Kept) TargetOf(PictureItem item)
    {
        var (w, h) = UprightOf(item);
        return _o.TargetSize(w, h);
    }

    private long EstimateOf(PictureItem item)
    {
        if (item.Info is not { } info)
        {
            return item.Entry.Size;
        }
        var (w, h, _) = TargetOf(item);
        return _o.EstimateBytes(item.Entry.Extension, item.Entry.Size, info.Width, info.Height, w, h);
    }

    /// <summary>The folder the pictures are written into (the first picture's for the ones next to or in place of it).</summary>
    private VfsPath? OutputFolder() => _o.Output == PictureOutput.OtherPanel ? _request.OtherFolder : Current?.Entry.Path.Parent ?? _items.FirstOrDefault()?.Entry.Path.Parent;

    private int Conflicts => _o.Output == PictureOutput.OtherPanel ? _items.Count(i => _existing.Contains(_o.TargetName(i.Entry.Name))) : 0;

    /// <summary>Everything that follows the settings and the state: texts, notes, enabled controls, the footer, the strip's badges, the stage.</summary>
    private void Update()
    {
        _updating = true;
        var idle = _state == RunState.Idle;
        foreach (var input in _settingsInputs)
        {
            input.IsEnabled = idle;
        }
        foreach (var (_, chip) in _presetChips)
        {
            chip.IsEnabled = idle;
        }
        foreach (var (_, chip) in _formatChips)
        {
            chip.IsEnabled = idle;
        }
        foreach (var (_, button) in _turnButtons)
        {
            button.IsEnabled = idle;
        }
        _toOther.IsEnabled = idle && _request.OtherFolder is not null;
        _removeGps.IsEnabled = idle && _o.KeepMetadata;

        // size
        var unit = _o.Resize == PictureResize.Percent ? "%" : "px";
        var modeName = s_modes.FirstOrDefault(m => m.Mode == _o.Resize).Name ?? string.Empty;
        _sizeSummary.Text = _o.Resize switch
        {
            PictureResize.None => Core.Localization.Localizer.T("unchanged"),
            PictureResize.Fit => $"{Core.Localization.Localizer.T(modeName).ToLower(System.Globalization.CultureInfo.CurrentCulture)} {_o.BoxWidth}×{_o.BoxHeight}",
            PictureResize.Percent => $"{Core.Localization.Localizer.T(modeName).ToLower(System.Globalization.CultureInfo.CurrentCulture)} {_o.Percent} %",
            _ => $"{Core.Localization.Localizer.T(modeName).ToLower(System.Globalization.CultureInfo.CurrentCulture)} {_o.Pixels:N0} {unit}",
        };
        var sizeProblem = _o.Resize == PictureResize.None ? null : _o.Problem is { } p && p != _o.SuffixProblem && p != _o.AngleProblem && p != _o.ShiftProblem ? p : null;
        SetNote(_sizeNote, sizeProblem);
        _pixels.Classes.Set("error", sizeProblem is not null && _o.Resize != PictureResize.Fit);
        _boxWidth.Classes.Set("error", sizeProblem is not null && _o.Resize == PictureResize.Fit && _o.BoxWidth is < PictureOptions.MinPixels or > PictureOptions.MaxPixelsValue);
        _boxHeight.Classes.Set("error", sizeProblem is not null && _o.Resize == PictureResize.Fit && _o.BoxHeight is < PictureOptions.MinPixels or > PictureOptions.MaxPixelsValue);
        var kept = Read.Count(i => TargetOf(i).Kept);
        _enlargeHint.Text = kept > 0 && !_o.Enlarge
            ? kept == 1 ? "1 picture is already smaller; it stays as it is." : $"{kept} pictures are already smaller; they stay as they are."
            : "Enlarging can make a picture blurry.";

        // format
        var sourceFormats = _items.Select(i => (PictureOptions.FormatOf(i.Entry.Extension) ?? PictureFormat.Png).ToString().ToUpperInvariant().Replace("JPEG", "JPEG", StringComparison.Ordinal)).Distinct().ToList();
        _formatSummary.Text = _o.Format == PictureFormat.Keep ? string.Join(", ", sourceFormats) : s_formats.First(f => f.Format == _o.Format).Name;
        var lossy = _items.Any(i => _o.IsLossy(i.Entry.Extension));
        _qualityRows.IsVisible = lossy;
        _losslessNote.IsVisible = !lossy;
        _qualityValue.Text = _o.Quality.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _qualityHint.Text = _o.Quality >= 90 ? "Nearly lossless" : _o.Quality >= 75 ? "Recommended" : "Loss may show";
        _pngNote.IsVisible = _o.Format == PictureFormat.Png && _items.Any(i => PictureOptions.FormatOf(i.Entry.Extension) == PictureFormat.Jpeg);

        // turn
        _turnLabel.Text = _o.Rotation switch
        {
            PictureRotation.Left => "All 90° left",
            PictureRotation.Half => "All 180°",
            PictureRotation.Right => "All 90° right",
            PictureRotation.Custom => $"All {AngleText(_o.Angle)}°",
            _ => "No turn",
        };
        _writeOriginals.IsEnabled = idle && !_writingOriginals && _o.ChangesData && _o.ShiftProblem is null && InPlaceItems.Count > 0;
        SetNote(_shiftNote, _o.ShiftProblem);
        _shift.Classes.Set("error", _o.ShiftProblem is not null);
        SetNote(_angleNote, _o.AngleProblem);
        _angle.Classes.Set("error", _o.AngleProblem is not null);
        var sideways = Read.Count(i => i.Info!.Turned);
        _autoOrientHint.Text = sideways switch
        {
            0 => "No photo was taken sideways.",
            1 => "1 photo was taken with the phone held sideways (EXIF orientation).",
            _ => $"{sideways} photos were taken with the phone held sideways (EXIF orientation).",
        };

        // photo data
        var gps = _items.Count(i => i.HasGps);
        _gpsHint.Text = gps switch
        {
            0 => "No photo holds a location.",
            1 => "1 photo holds the coordinates of where it was taken. Removing them before sharing is a good idea.",
            _ => $"{gps} photos hold the coordinates of where they were taken. Removing them before sharing is a good idea.",
        };

        // destination
        foreach (var box in new[] { _otherBox, _sameBox, _placeBox })
        {
            var on = (box == _otherBox && _o.Output == PictureOutput.OtherPanel) || (box == _sameBox && _o.Output == PictureOutput.SameFolder)
                || (box == _placeBox && _o.Output == PictureOutput.Replace);
            box[!Border.BorderBrushProperty] = new DynamicResourceExtension(on ? (box.Tag is true ? "NcBadBrush" : "NcAccentBrush") : "NcLineBrush");
            box.BorderThickness = new Thickness(on ? 2 : 1);
        }
        _suffixRow.IsVisible = _o.Output == PictureOutput.SameFolder;
        _suffixSample.Text = $"e.g. photo{_o.Suffix}.jpg";
        SetNote(_suffixNote, _o.SuffixProblem);
        _suffix.Classes.Set("error", _o.SuffixProblem is not null);
        var conflicts = Conflicts;
        _conflictRow.IsVisible = conflicts > 0;
        SetNote(_conflictNote, conflicts == 1 ? "1 file is already there" : $"{conflicts} files are already there");
        _replaceNote.IsVisible = _o.Output == PictureOutput.Replace;
        SetNote(_replaceNote, _o.Output != PictureOutput.Replace ? null
            : _items.Any(i => _o.FormatFor(i.Entry.Extension) != PictureOptions.FormatOf(i.Entry.Extension))
                ? "Pictures whose format changes are saved with the new extension; their originals go to the Recycle Bin."
                : "The new pictures are saved under the same names.");
        if (Current is { } current)
        {
            var target = _o.TargetName(current.Entry.Name);
            _nameFrom.Text = current.Entry.Name;
            _nameTo.Text = _o.Output == PictureOutput.OtherPanel && _existing.Contains(target) && _o.Conflict == PictureConflict.Rename
                ? $"{target} → {System.IO.Path.GetFileNameWithoutExtension(target)} (2){System.IO.Path.GetExtension(target)}"
                : target;
        }

        UpdateFooter();
        UpdateStrip();
        ShowStage();
        _updating = false;
    }

    private void UpdateFooter()
    {
        var before = _items.Sum(i => i.Entry.Size);
        var after = _items.Sum(EstimateOf);
        _footerButtons.Children.Clear();
        _progress.IsVisible = false;
        _saving.IsVisible = false;
        switch (_state)
        {
            case RunState.Running:
                var done = _items.Count(i => i.Status is "ok" or "fail");
                _summary.Text = $"{done} / {_items.Count} pictures done";
                _summaryDetail.Text = _items.FirstOrDefault(i => i.Status == "run")?.Entry.Name ?? string.Empty;
                _summaryDetail.Classes.Set("noloc", true);
                _progress.IsVisible = true;
                _progress.Value = _items.Count == 0 ? 0 : (double)done / _items.Count;
                _footerButtons.Children.Add(_stop);
                break;
            case RunState.Done:
                var written = (_job?.Created.Count ?? 0) + (_job?.Overwritten.Count ?? 0);
                _summary.Text = written == 1 ? "✓ 1 picture saved" : $"✓ {written} pictures saved";
                _summary[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcOkBrush");
                var failed = _job?.Errors.Count ?? 0;
                _summaryDetail.Text = $"{FileSize(before)} → {FileSize(_job?.WrittenBytes ?? 0)} · {OutputFolder()?.ToDisplayString()}"
                    + (failed > 0 ? " · " + Core.Localization.Localizer.T(failed == 1 ? "1 picture could not be made" : "{0} pictures could not be made").Replace("{0}", failed.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal) : string.Empty);
                _summaryDetail.Classes.Set("noloc", true);
                if (_o.Output == PictureOutput.Replace && _request.Undo is not null)
                {
                    _footerButtons.Children.Add(_undo);
                }
                if (_request.OpenFolder is not null)
                {
                    _footerButtons.Children.Add(_openFolder);
                }
                _footerButtons.Children.Add(_close);
                break;
            default:
                _summary.ClearValue(TextBlock.ForegroundProperty);
                _summary.Text = _items.Count == 1 ? $"1 picture · {FileSize(before)} → ~{FileSize(after)}" : $"{_items.Count} pictures · {FileSize(before)} → ~{FileSize(after)}";
                var percent = before > 0 ? (int)Math.Round((1 - ((double)after / before)) * 100) : 0;
                _saving.IsVisible = percent != 0;
                _saving.Text = percent > 0 ? $"{percent}% smaller" : $"{-percent}% larger";
                _saving[!TextBlock.ForegroundProperty] = new DynamicResourceExtension(percent > 0 ? "NcOkBrush" : "NcWarnBrush");
                _summaryDetail.Classes.Set("noloc", false);
                _summaryDetail.Text = "Estimated size; the result depends on the photo.";
                _start.IsEnabled = _o.Problem is null && _items.Count > 0;
                SetButtonText(_start, (_o.Output == PictureOutput.Replace, _items.Count == 1) switch
                {
                    (true, true) => "Replace 1 picture",
                    (true, false) => $"Replace {_items.Count} pictures",
                    (false, true) => "Save 1 picture",
                    _ => $"Save {_items.Count} pictures",
                });
                _footerButtons.Children.AddRange([_cancel, _start]);
                break;
        }
    }

    private static void SetButtonText(Button button, string text)
    {
        if (button.Content is StackPanel row && row.Children.OfType<TextBlock>().FirstOrDefault() is { } block)
        {
            block.Text = text;
        }
        else
        {
            button.Content = text;
        }
    }

    internal static string FileSize(long bytes) => bytes < 1024 * 1024
        ? $"{Math.Max(0, bytes) / 1024.0:N0} KB"
        : (bytes / (1024.0 * 1024)).ToString(bytes < 10L * 1024 * 1024 ? "N1" : "N0", System.Globalization.CultureInfo.CurrentCulture) + " MB";

    // ---------- the strip ----------

    private void UpdateStrip()
    {
        _strip.Children.Clear();
        for (var i = 0; i < _items.Count; i++)
        {
            _strip.Children.Add(Thumb(_items[i], i));
        }
    }

    private Control Thumb(PictureItem item, int index)
    {
        var picture = new Border { Width = 92, Height = 68, CornerRadius = new CornerRadius(6), ClipToBounds = true, BorderThickness = new Thickness(2) };
        picture[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface3Brush");
        picture[!Border.BorderBrushProperty] = new DynamicResourceExtension(index == _current ? "NcAccentBrush" : "NcSurface3Brush");
        if (_thumbs.TryGetValue(item, out var shown))
        {
            picture.Child = new Image { Source = shown, Stretch = Stretch.Uniform };
        }
        var (w, h, keptSize) = TargetOf(item);
        var name = new TextBlock { Text = item.Entry.Name, FontSize = 11, Width = 92, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0), Classes = { "noloc" } };
        name[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        var dims = new TextBlock { Text = item.Info is null ? string.Empty : $"{w:N0}×{h:N0}", FontSize = 10.5, Classes = { "noloc" } };
        dims[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        var cell = new Grid { Children = { new StackPanel { Children = { picture, name, dims } } } };

        Control? badge = item.Status switch
        {
            "ok" => Badge(IconCheck, Color.FromRgb(0x0F, 0x7B, 0x0F), "Saved"),
            "fail" => Badge(IconX, Color.FromRgb(0xC4, 0x2B, 0x1C), "Could not be made"),
            "run" => Badge(IconTurn, Color.FromArgb(0x8C, 0, 0, 0), "Working"),
            _ when _state == RunState.Idle && item.Info?.Turned == true && _o.AutoOrient => Badge(IconTurn, Color.FromRgb(0xB4, 0x6B, 0x00), "Taken sideways, will be straightened"),
            _ when _state == RunState.Idle && keptSize && _o.Resize != PictureResize.None => Badge(IconMinus, Color.FromArgb(0x80, 0, 0, 0), "Its size does not change"),
            _ => null,
        };
        if (badge is not null)
        {
            cell.Children.Add(badge);
        }
        if (_state == RunState.Idle && _items.Count > 1)
        {
            var remove = new Button
            {
                Content = Glyph(IconX, 10),
                Width = 18,
                Height = 18,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4),
                IsVisible = false,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(remove, "Take out of the list");
            Avalonia.Automation.AutomationProperties.SetName(remove, "Take out of the list");
            remove.Click += (_, e) =>
            {
                e.Handled = true;
                Remove(item);
            };
            cell.Children.Add(remove);
            cell.PointerEntered += (_, _) => remove.IsVisible = true;
            cell.PointerExited += (_, _) => remove.IsVisible = false;
        }
        var button = new Button { Content = cell, Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Tag = item };
        ToolTip.SetTip(button, item.Entry.Name);
        button.Click += (_, _) =>
        {
            _current = _items.IndexOf(item);
            Update();
        };
        return button;
    }

    private static Border Badge(string icon, Color color, string tip)
    {
        var badge = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(color),
            Child = new ContentControl { Content = Glyph(icon, 11), Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4),
        };
        ToolTip.SetTip(badge, tip);
        return badge;
    }

    private void Remove(PictureItem item)
    {
        var index = _items.IndexOf(item);
        if (index < 0 || _items.Count <= 1)
        {
            return;
        }
        _items.RemoveAt(index);
        _thumbs.Remove(item);
        if (_current >= _items.Count || _current > index || (_current == index && _current >= _items.Count))
        {
            _current = Math.Max(0, Math.Min(_items.Count - 1, _current > index ? _current - 1 : _current));
        }
        Toast($"{item.Entry.Name} taken out of the list");
        Update();
    }

    private void Go(int step)
    {
        if (_items.Count < 2)
        {
            return;
        }
        _current = ((_current + step) % _items.Count + _items.Count) % _items.Count;
        Update();
    }

    // ---------- the stage ----------

    private readonly Dictionary<PictureItem, Bitmap> _thumbs = [];
    private (PictureItem Item, bool After, double Turn, bool Crop, bool Orient)? _shownKey;

    private void ShowStage()
    {
        _tags.Children.Clear();
        _prev.IsVisible = _next.IsVisible = _items.Count > 1;
        if (Current is not { } item)
        {
            _stageImage.Source = null;
            _dims.Text = Core.Localization.Localizer.T("No pictures left");
            return;
        }
        if (_views[1].IsChecked != _after)
        {
            _views[1].IsChecked = _after;
            _views[0].IsChecked = !_after;
        }
        var (uw, uh) = UprightOf(item);
        var (w, h, keptSize) = TargetOf(item);
        if (item.Info is { } info)
        {
            if (info.Turned)
            {
                _tags.Children.Add(_o.AutoOrient ? StageTag(IconTurn, "Taken sideways — will be straightened", "ok") : StageTag(IconAlert, "Taken sideways", "warn"));
            }
            if (keptSize && _o.Resize != PictureResize.None)
            {
                _tags.Children.Add(StageTag(IconInfo, "Already small — its size does not change", ""));
            }
            if (_o.ChangesData)
            {
                _tags.Children.Add(StageTag(IconTag, "The photo data will be changed", "ok"));
            }
            if (item.HasGps)
            {
                _tags.Children.Add(StageTag(IconPin, _o.KeepMetadata && !_o.RemoveLocation ? "Holds a location" : "The location will be removed", _o.KeepMetadata && !_o.RemoveLocation ? "" : "ok"));
            }
            var position = $"{_current + 1}/{_items.Count}";
            if (_o.Rotation == PictureRotation.Custom && !PictureOptions.IsRightAngle(_o.TurnDegrees))
            {
                // a typed angle changes the size itself: from the picture as it stands
                (uw, uh) = info.Sideways && _o.AutoOrient ? (info.Height, info.Width) : (info.Width, info.Height);
            }
            _dims.Text = _after
                ? (w == uw && h == uh ? $"{item.Entry.Name} · {w:N0}×{h:N0} ({Core.Localization.Localizer.T("same")}) · {FileSize(item.Entry.Size)} → ~{FileSize(EstimateOf(item))} · {position}"
                    : $"{item.Entry.Name} · {uw:N0}×{uh:N0} → {w:N0}×{h:N0} · {FileSize(item.Entry.Size)} → ~{FileSize(EstimateOf(item))} · {position}")
                : $"{item.Entry.Name} · {info.Width:N0}×{info.Height:N0} · {FileSize(item.Entry.Size)} · {position}";
        }
        else
        {
            _dims.Text = item.Entry.Name;
        }
        ShowDetails(item);
        var key = (item, _after, _o.AngleProblem is null ? _o.TurnDegrees : 0, _o.CropAngle, _o.AutoOrient);
        if (_shownKey != key)
        {
            _shownKey = key;
            _ = ShowPreviewAsync(item, _after);
        }
    }

    /// <summary>The data of the picture on the stage in the Photo data card (built again only for another picture).</summary>
    private void ShowDetails(PictureItem item)
    {
        // the other pictures are read after the one on the stage: "all" follows them
        _exportAllData.IsVisible = Read.Count(i => i.Details is { Tags.Count: > 0 }) > 1;
        if (ReferenceEquals(_detailsShown, item) && item.Details is not null)
        {
            return;
        }
        _detailsShown = item.Details is null ? null : item;
        _facts.Children.Clear();
        _allDataList.Children.Clear();
        _allData.IsExpanded = false;
        var details = item.Details;
        var kinds = new List<string>();
        if (details?.HasExif == true)
        {
            kinds.Add("EXIF");
        }
        if (details?.HasXmp == true)
        {
            kinds.Add("XMP");
        }
        _factsTitle.Text = string.Join(" · ", kinds);
        _factsTitle.Classes.Set("noloc", true);
        if (details is null)
        {
            _facts.Children.Add(Small("Reading…"));
            _allData.IsVisible = false;
            _copyData.IsEnabled = _exportData.IsEnabled = false;
            return;
        }
        _copyData.IsEnabled = _exportData.IsEnabled = details.Tags.Count > 0;
        if (details.Summary.Count == 0)
        {
            _facts.Children.Add(Small(details.Tags.Count == 0 ? "This picture holds no photo data." : "No camera data; see all data below."));
        }
        foreach (var fact in details.Summary)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("96,*"), ColumnSpacing = 8 };
            var label = new TextBlock { Text = fact.Label, FontSize = 12.5 };
            label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
            var value = new TextBlock { Text = fact.Value, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } };
            Grid.SetColumn(value, 1);
            row.Children.AddRange([label, value]);
            _facts.Children.Add(row);
        }
        _allData.IsVisible = details.Tags.Count > 0;
        _allData.Header = $"All data ({details.Tags.Count})";
    }

    /// <summary>The pictures whose data can be changed in place (JPEG, PNG, WebP).</summary>
    private List<PictureItem> InPlaceItems => [.. Read.Where(i => PictureOptions.FormatOf(i.Entry.Extension) is PictureFormat.Jpeg or PictureFormat.Png or PictureFormat.Webp)];

    private void AskWriteOriginals()
    {
        var count = InPlaceItems.Count;
        var others = Read.Count() - count;
        _originalsText.Text = Counted(count, "Change the data of 1 original? Only the data is written; the picture stays as it is.",
                "Change the data of {0} originals? Only the data is written; the pictures stay as they are.")
            + (others > 0 ? " " + Counted(others, "1 picture of another format is left.", "{0} pictures of other formats are left.") : string.Empty);
        _originalsYes.IsVisible = _originalsNo.IsVisible = true;
        _originalsUndo.IsVisible = false;
        _originalsBox.IsVisible = true;
    }

    /// <summary>The translated text for one or for <paramref name="count"/> ("{0}").</summary>
    private static string Counted(int count, string one, string many)
        => count == 1 ? Core.Localization.Localizer.T(one)
            : Core.Localization.Localizer.T(many).Replace("{0}", count.ToString(System.Globalization.CultureInfo.CurrentCulture), StringComparison.Ordinal);

    /// <summary>The changes of the fields written into the originals (through a temp file next to each, then moved over it); the old bytes kept for Undo.</summary>
    private async Task WriteOriginalsAsync()
    {
        _originalsYes.IsVisible = _originalsNo.IsVisible = false;
        _writingOriginals = true;
        Update();
        var done = new List<(PictureItem Item, byte[] Before)>();
        var failed = new List<string>();
        foreach (var item in InPlaceItems)
        {
            try
            {
                var before = await ReadAsync(item.Entry);
                if (await Task.Run(() => PhotoMetadata.ChangeInPlace(before, _o)) is not { } after)
                {
                    continue;
                }
                await ReplaceBytesAsync(item, after);
                done.Add((item, before));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
            {
                failed.Add($"{item.Entry.Name}: {ex.Message}");
            }
        }
        _writingOriginals = false;
        _originalsDone = done;
        _originalsText.Text = Counted(done.Count, "The data of 1 original was changed.", "The data of {0} originals was changed.")
            + (failed.Count > 0 ? Environment.NewLine + string.Join(Environment.NewLine, failed) : string.Empty);
        _originalsUndo.IsVisible = done.Count > 0;
        Update();
    }

    private async Task UndoOriginalsAsync()
    {
        if (_originalsDone is not { } done)
        {
            return;
        }
        _originalsUndo.IsVisible = false;
        _originalsDone = null;
        foreach (var (item, before) in done)
        {
            try
            {
                await ReplaceBytesAsync(item, before);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Toast($"{item.Entry.Name}: {ex.Message}");
            }
        }
        _originalsText.Text = Counted(done.Count, "The data of 1 original was put back.", "The data of {0} originals was put back.");
        Update();
    }

    /// <summary>Writes <paramref name="data"/> over a picture (a temp file first, so a failure leaves the original) and reads its data again.</summary>
    private async Task ReplaceBytesAsync(PictureItem item, byte[] data)
    {
        var path = item.Entry.Path;
        var provider = _request.Registry.Resolve(path);
        var temp = path.Parent!.Combine($".{item.Entry.Name}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var output = await provider.OpenWriteAsync(temp, false, _cts.Token))
            {
                await output.WriteAsync(data, _cts.Token);
            }
            await provider.MoveAsync(temp, path, overwrite: true, _cts.Token);
        }
        catch
        {
            try
            {
                await provider.DeleteAsync(temp, recursive: false, CancellationToken.None);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // the temp file was not made
            }
            throw;
        }
        using var memory = new MemoryStream(data, writable: false);
        item.Details = NextCommander.Columns.PhotoDetails.Read(memory);
        if (ReferenceEquals(_detailsShown, item))
        {
            _detailsShown = null; // the card shows the new data
        }
    }

    /// <summary>Puts text on the clipboard (tests set it to see what is copied).</summary>
    internal Func<string, Task>? CopyText { get; set; }

    /// <summary>Asks where to export (tests set it); null: not exported.</summary>
    internal Func<string, Task<string?>>? AskExportPath { get; set; }

    /// <summary>The photo data of the picture on the stage as text on the clipboard.</summary>
    private async Task CopyDataAsync()
    {
        if (Current is not { Details: { } details } item)
        {
            return;
        }
        var text = NextCommander.Columns.PhotoDetailsExport.Text([(item.Entry.Name, details)], Core.Localization.Localizer.T);
        if (CopyText is { } copy)
        {
            await copy(text);
        }
        else if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
        Toast("Photo data copied");
    }

    /// <summary>The photo data of the picture on the stage, or of every picture, into a text, CSV or JSON file.</summary>
    private async Task ExportDataAsync(bool all)
    {
        var pictures = (all ? Read.Where(i => i.Details is { Tags.Count: > 0 }) : Current is { Details: not null } c ? [c] : [])
            .Select(i => (i.Entry.Name, i.Details!)).ToList();
        if (pictures.Count == 0)
        {
            return;
        }
        var suggested = (all ? "photo-data" : System.IO.Path.GetFileNameWithoutExtension(pictures[0].Name) + "-data") + ".txt";
        string? path;
        if (AskExportPath is { } ask)
        {
            path = await ask(suggested);
        }
        else
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
            {
                return;
            }
            var start = Current?.Entry.Path.Parent is { IsLocal: true } parent ? await storage.TryGetFolderFromPathAsync(new Uri(parent.Path)) : null;
            var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Export the photo data",
                SuggestedFileName = suggested,
                SuggestedStartLocation = start,
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("Text (*.txt)") { Patterns = ["*.txt"] },
                    new Avalonia.Platform.Storage.FilePickerFileType("Table for a spreadsheet (*.csv)") { Patterns = ["*.csv"] },
                    new Avalonia.Platform.Storage.FilePickerFileType("JSON (*.json)") { Patterns = ["*.json"] },
                ],
            });
            path = file?.TryGetLocalPath();
        }
        if (path is null)
        {
            return;
        }
        try
        {
            var format = NextCommander.Columns.PhotoDetailsExport.FormatOf(path);
            var text = format == NextCommander.Columns.PhotoDataFormat.Text
                ? NextCommander.Columns.PhotoDetailsExport.Text(pictures, Core.Localization.Localizer.T)
                : NextCommander.Columns.PhotoDetailsExport.Write(pictures, format);
            // a BOM so spreadsheets read the letters of every language in a CSV
            await File.WriteAllTextAsync(path, text, new System.Text.UTF8Encoding(format == NextCommander.Columns.PhotoDataFormat.Csv));
            Toast($"Photo data exported: {System.IO.Path.GetFileName(path)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Toast($"The photo data could not be written: {ex.Message}");
        }
    }

    /// <summary>Every tag of the picture on the stage, by group (built when the list is opened).</summary>
    private void FillAllData()
    {
        if (_allDataList.Children.Count > 0 || _detailsShown?.Details is not { } details)
        {
            return;
        }
        string? group = null;
        foreach (var tag in details.Tags)
        {
            if (tag.Group != group)
            {
                group = tag.Group;
                _allDataList.Children.Add(new TextBlock { Text = group, FontSize = 12, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, group == details.Tags[0].Group ? 0 : 6, 0, 1), Classes = { "noloc" } });
            }
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("140,*"), ColumnSpacing = 8 };
            var name = new TextBlock { Text = tag.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
            name[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
            ToolTip.SetTip(name, tag.Name);
            var value = new SelectableTextBlock { Text = tag.Value, FontSize = 12, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } };
            Grid.SetColumn(value, 1);
            row.Children.AddRange([name, value]);
            _allDataList.Children.Add(row);
        }
    }

    private static Border StageTag(string icon, string text, string kind)
    {
        var background = kind switch
        {
            "ok" => Color.FromArgb(0xCC, 0x0F, 0x7B, 0x0F),
            "warn" => Color.FromArgb(0xD9, 0x9D, 0x5D, 0x00),
            _ => Color.FromArgb(0x8C, 0, 0, 0),
        };
        var label = new TextBlock { Text = text, FontSize = 12, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        content.Children.Add(label);
        content.Children.Insert(0, new ContentControl { Content = Glyph(icon, 13), Foreground = Brushes.White });
        return new Border { Child = content, Background = new SolidColorBrush(background), CornerRadius = new CornerRadius(12), Padding = new Thickness(9, 3), Margin = new Thickness(0, 0, 6, 6) };
    }

    private async Task ShowPreviewAsync(PictureItem item, bool after)
    {
        try
        {
            if (!_previews.TryGetValue(item, out var stored))
            {
                var data = await ReadAsync(item.Entry);
                stored = await Task.Run(() => PictureProcessor.Preview(data, 1400, _o, applied: false), _cts.Token);
                if (_previews.Count >= 4)
                {
                    var oldest = _previews.Keys.First(k => k != item);
                    _previews[oldest].Dispose();
                    _previews.Remove(oldest);
                }
                _previews[item] = stored;
            }
            if (_shownKey is not { } key || key.Item != item || key.After != after)
            {
                return; // another picture or view was asked for meanwhile
            }
            var options = _o.Clone();
            var origin = item.Info?.Origin ?? SKEncodedOrigin.TopLeft;
            using var shown = after ? await Task.Run(() => PictureProcessor.Turned(stored, origin, options), _cts.Token) : stored.Copy();
            if (_shownKey == key)
            {
                _stageImage.Source = ToBitmap(shown);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException or NotSupportedException)
        {
            if (!_cts.IsCancellationRequested && _shownKey is { } key && key.Item == item)
            {
                _stageImage.Source = null;
                _dims.Text = item.Entry.Name + " · " + ex.Message;
            }
        }
    }

    /// <summary>The thumbnails follow the turn and the camera's orientation (made again from the small pictures read once).</summary>
    private void RefreshPictures()
    {
        foreach (var item in _items.Where(i => i.Stored is not null))
        {
            using var turned = PictureProcessor.Turned(item.Stored!, item.Info?.Origin ?? SKEncodedOrigin.TopLeft, _o);
            _thumbs[item] = ToBitmap(turned);
        }
        _shownKey = null;
    }

    private async Task<byte[]> ReadAsync(VfsEntry entry)
    {
        byte[] data;
        await using (var stream = await _request.Registry.Resolve(entry.Path).OpenReadAsync(entry.Path, _cts.Token))
        {
            data = await LimitedRead.ReadAllAsync(stream, PictureProcessor.MaxFileBytes, entry.Name, _cts.Token);
        }
        // HEIC and RAW: read as the JPEG a program of the system makes of it
        return SystemPictureConverter.Handles(entry.Extension) ? await SystemPictureConverter.ToJpegAsync(data, entry.Extension, _cts.Token) : data;
    }

    /// <summary>An Avalonia picture of a SkiaSharp one (pixels copied row by row).</summary>
    internal static WriteableBitmap ToBitmap(SKBitmap bitmap)
    {
        var source = bitmap.ColorType == SKColorType.Rgba8888 ? bitmap : bitmap.Copy(SKColorType.Rgba8888);
        try
        {
            var result = new WriteableBitmap(new PixelSize(source.Width, source.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Premul);
            using var frame = result.Lock();
            var bytes = source.Bytes;
            var row = source.Width * 4;
            for (var y = 0; y < source.Height; y++)
            {
                Marshal.Copy(bytes, y * source.RowBytes, frame.Address + (y * frame.RowBytes), row);
            }
            return result;
        }
        finally
        {
            if (!ReferenceEquals(source, bitmap))
            {
                source.Dispose();
            }
        }
    }

    // ---------- reading the pictures ----------

    private async Task LoadAsync()
    {
        try
        {
            if (_request.OtherFolder is { } other)
            {
                try
                {
                    foreach (var entry in await _request.Registry.Resolve(other).ListListableAsync(other, _cts.Token))
                    {
                        _existing.Add(entry.Name);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // the names taken are found while saving
                }
            }
            Update();
            if (_request.LeftOut > 0)
            {
                Toast($"{_request.LeftOut} other files are left out (not pictures the tool reads).");
            }
            using var gate = new SemaphoreSlim(3);
            var order = _items.ToList();
            var current = Current;
            if (current is not null)
            {
                order.Remove(current);
                order.Insert(0, current); // the one on the stage first
            }
            await Task.WhenAll(order.Select(async item =>
            {
                await gate.WaitAsync(_cts.Token);
                try
                {
                    var data = await ReadAsync(item.Entry);
                    var (info, gps, small, details) = await Task.Run(() =>
                    {
                        var info = PictureProcessor.Info(data);
                        using var memory = new MemoryStream(data, writable: false);
                        var details = NextCommander.Columns.PhotoDetails.Read(memory);
                        var gps = details.Summary.Any(f => f.Label == "Location");
                        var small = info is null ? null : PictureProcessor.Preview(data, 184, _o, applied: false);
                        return (info, gps, small, details);
                    }, _cts.Token);
                    item.Info = info;
                    item.HasGps = gps;
                    item.Details = details;
                    item.Stored = small;
                    if (small is not null)
                    {
                        using var turned = PictureProcessor.Turned(small, info!.Origin, _o);
                        _thumbs[item] = ToBitmap(turned);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
                {
                    item.Status = "fail";
                }
                finally
                {
                    gate.Release();
                }
                if (_state == RunState.Idle)
                {
                    Update();
                }
            }));
        }
        catch (OperationCanceledException)
        {
            // the window was closed
        }
        finally
        {
            _read.TrySetResult();
        }
    }

    // ---------- running ----------

    public async Task StartAsync()
    {
        if (_state != RunState.Idle || _o.Problem is not null || _items.Count == 0)
        {
            return;
        }
        _request.Save?.Invoke(_o.Clone());
        foreach (var item in _items)
        {
            item.Status = string.Empty;
        }
        var job = new PictureJob(_request.Registry, [.. _items.Select(i => i.Entry)], _o, _o.Output == PictureOutput.OtherPanel ? _request.OtherFolder : null, _request.Trash)
        {
            Interaction = _request.Interaction ?? new AutoInteraction(),
        };
        _job = job;
        job.ItemStarted += (_, entry) => Dispatcher.UIThread.Post(() => SetStatus(entry, "run"));
        job.ItemFinished += (_, done) => Dispatcher.UIThread.Post(() => SetStatus(done.Entry, done.Written ? "ok" : "fail"));
        _state = RunState.Running;
        Update();
        await job.RunAsync();
        Dispatcher.UIThread.RunJobs();
        _request.JobDone?.Invoke(job);
        if (job.State == JobState.Cancelled)
        {
            _state = RunState.Idle;
            foreach (var item in _items)
            {
                item.Status = string.Empty;
            }
            Toast("Stopped — what was saved stays where it is");
        }
        else
        {
            _state = RunState.Done;
        }
        Update();
    }

    private void SetStatus(VfsEntry entry, string status)
    {
        if (_items.FirstOrDefault(i => i.Entry == entry) is { } item)
        {
            item.Status = status;
            if (status == "run")
            {
                _current = _items.IndexOf(item);
            }
            Update();
        }
    }

    private async Task UndoAsync()
    {
        if (_request.Undo is { } undo)
        {
            await undo();
        }
        _state = RunState.Idle;
        foreach (var item in _items)
        {
            item.Status = string.Empty;
        }
        Update();
    }

    private void Toast(string text)
    {
        _toastText.Text = text;
        _toast.IsVisible = true;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var inField = e.Source is TextBox or Slider or ComboBox;
        if (e.Key == Key.Escape)
        {
            if (_state == RunState.Running)
            {
                _job?.Cancel();
            }
            else
            {
                RequestClose();
            }
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
        {
            _ = StartAsync();
            e.Handled = true;
            return;
        }
        if (!inField && e.KeyModifiers == KeyModifiers.None)
        {
            switch (e.Key)
            {
                case Key.Left or Key.Right when _state == RunState.Idle || _state == RunState.Done:
                    Go(e.Key == Key.Right ? 1 : -1);
                    e.Handled = true;
                    return;
                case Key.Space when e.Source is not Button and not ToggleButton and not CheckBox and not RadioButton:
                    _after = !_after;
                    ShowStage();
                    e.Handled = true;
                    return;
            }
        }
        base.OnKeyDown(e);
    }
}
