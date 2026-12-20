using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NextCommander.App.Services;
using NextCommander.App.Services.Icons;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views.Lister;
using NextCommander.Columns;
using NextCommander.Core.Documents;
using NextCommander.Core.Imaging;
using NextCommander.Core.Tags;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>What the gallery shows and what it can do in the main window (nc_Gallery).</summary>
public sealed record GalleryRequest(IReadOnlyList<VfsEntry> Items, int Start, ProviderRegistry Registry)
{
    /// <summary>The panel's thumbnails (the strip).</summary>
    public ThumbnailService? Thumbnails { get; init; }

    /// <summary>The tags in the order of Mark > Tags: keys 1-7 toggle the first seven.</summary>
    public IReadOnlyList<TagDefinition> TagList { get; init; } = [];

    public TagStore? Tags { get; init; }

    /// <summary>Whether the item is marked in the panel.</summary>
    public Func<VfsEntry, bool>? IsMarked { get; init; }

    /// <summary>Marks the item in the panel, or takes its mark off.</summary>
    public Action<VfsEntry>? ToggleMark { get; init; }

    /// <summary>Moves the item to the trash: its undo step, or why it was not moved.</summary>
    public Func<VfsEntry, Task<GalleryTrashResult>>? Trash { get; init; }

    /// <summary>Runs an undo step <see cref="Trash"/> gave.</summary>
    public Func<UndoStep, Task<UndoResult>>? Undo { get; init; }

    /// <summary>Asks the password of a protected PDF (its name; true: the one tried was wrong); null: not given.</summary>
    public Func<string, bool, Task<string?>>? AskPassword { get; init; }

    /// <summary>Several <see cref="Trash"/> steps made into one (the main window's history keeps that one instead).</summary>
    public Func<IReadOnlyList<UndoStep>, UndoStep>? CombineUndo { get; init; }

    /// <summary>The gallery closed: the item shown last (null: none left) and whether files were changed.</summary>
    public Action<VfsEntry?, bool>? Closed { get; init; }
}

/// <summary>What moving an item to the trash did: its undo step (null: cannot be undone) or the problem.</summary>
public sealed record GalleryTrashResult(bool Moved, UndoStep? Undo, string? Problem);

/// <summary>What the gallery shows an item as.</summary>
public enum GalleryKind
{
    Picture,
    Video,
    Pdf,
}

/// <summary>
/// The gallery (nc_Gallery, user's request, 20 December 2026): the pictures, videos and PDFs of a folder or of the
/// selection, one large in the middle with a strip of thumbnails below, for sorting photos by keys: ← / → (the wheel),
/// Home / End, Delete to the trash (Ctrl+Z here brings it back), 1-7 toggle a tag, 0 removes the tags, M marks the item
/// in the panel, R / Shift+R turn a JPEG without loss, I the info strip, F fit / 100%, Space plays a video (VLC),
/// PgUp / PgDn a PDF's pages, Esc closes and puts the panel's cursor on the last item. Pictures are decoded scaled to the
/// screen in the background, the two before and after the shown one kept ready (<see cref="Preloaded"/>), no more.
/// </summary>
public sealed partial class GalleryView : UserControl, IDisposable
{
    /// <summary>How many items before and after the shown one are decoded ahead.</summary>
    public const int Preloaded = 2;

    /// <summary>The largest side decoded for 100% (a larger picture is shown at this size).</summary>
    public const int MaxActualSide = 8192;

    private const long MaxPdfBytes = 256L * 1024 * 1024;

    private const int StripReach = 12;

    private readonly GalleryRequest _request;
    private readonly List<VfsEntry> _items;
    private readonly Dictionary<string, (CancellationTokenSource Cts, Task<Decoded> Task)> _cache = new(StringComparer.Ordinal);
    private readonly Stack<(UndoStep Step, IReadOnlyList<(VfsEntry Entry, int Index)> Entries)> _undo = new();
    private readonly SemaphoreSlim _decoding = new(2);
    private readonly CancellationTokenSource _cts = new();

    private readonly Grid _stage = new() { ClipToBounds = true };
    private readonly ScrollViewer _scroll = new();
    private readonly Image _image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private readonly StackPanel _placeholder = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Spacing = 10 };
    private readonly TextBlock _glyph = new() { FontSize = 72, HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brushes.Gray };
    private readonly TextBlock _placeholderText = new() { HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Foreground = Brushes.LightGray, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 };
    private readonly ContentControl _mediaHost = new() { IsVisible = false };
    private readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _position = new() { Foreground = Brushes.LightGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly WrapPanel _chips = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _info = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly Border _infoStrip;
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _noteText = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly Border _note;
    private readonly TextBlock _hint = new() { Foreground = Brushes.Gray, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap };

    private int _index;
    private int _version;
    private bool _actualSize;
    private bool _changed;
    private bool _closed;
    private Decoded? _shown;
    private Decoded? _actual;
    private PdfDocument? _pdf;

    /// <summary>The passwords of protected PDFs given while the gallery is open, by path (asked once each).</summary>
    private readonly Dictionary<string, string> _pdfPasswords = new(StringComparer.Ordinal);
    private int _pdfPage;
    private MediaView? _media;
    private string? _playing;
    private IDisposable? _noteTimer;
    private Bitmap? _pdfBitmap;

    public GalleryView(GalleryRequest request)
    {
        _request = request;
        _items = [.. request.Items];
        _index = Math.Clamp(request.Start, 0, Math.Max(0, _items.Count - 1));
        Background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x14));
        Focusable = true;

        _scroll.Content = _image;
        _placeholder.Children.AddRange([_glyph, _placeholderText]);
        _stage.Children.AddRange([_scroll, _placeholder, _mediaHost, _compareHost]);
        _stage.PointerWheelChanged += OnWheel;
        _stage.AddHandler(PointerWheelChangedEvent, OnCompareWheel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        BuildCompare();
        BuildAsk();

        var close = new Button
        {
            Content = "✕",
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            Width = 36,
            Height = 32,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        ToolTip.SetTip(close, "Close");
        close.Click += (_, _) => Close();
        _title.Classes.Add("noloc");
        _position.Classes.Add("noloc");
        // the name fills the row, the position and the button at its end
        var titleRow = new DockPanel { Margin = new Thickness(16, 8, 8, 4) };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(_position, Dock.Right);
        var tools = ToolButtons();
        DockPanel.SetDock(tools, Dock.Right);
        titleRow.Children.AddRange([close, _position, tools, _title]);

        _infoStrip = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x20, 0x20, 0x24)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8),
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _info,
            IsVisible = false,
        };
        _note = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x30, 0x30, 0x36)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 8),
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _noteText,
            IsVisible = false,
            MaxWidth = 700,
        };
        _hint.Text = "← → move · Delete to the trash · Ctrl+Z undo · 1-7 tags · 0 no tags · M mark · R turn · I info · F fit / 100% · Space play · C compare · S group similar · G keep the best of a group · B next blurry · Shift+B mark the blurry ones · Esc close";

        var stageArea = new Grid();
        stageArea.Children.AddRange([_stage, _note, _ask]);
        var stripScroll = new ScrollViewer
        {
            Content = _strip,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Margin = new Thickness(8, 6, 8, 4),
        };
        var bottom = new StackPanel { Spacing = 2, Margin = new Thickness(0, 0, 0, 6) };
        bottom.Children.AddRange([_chips, _infoStrip, stripScroll, _hint]);
        var root = new DockPanel();
        DockPanel.SetDock(titleRow, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.AddRange([titleRow, bottom, stageArea]);
        Content = root;
        ApplyFit();
    }

    /// <summary>Raised when the gallery wants to close (Esc, ✕); the window closes then.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The items shown, in their order (items moved to the trash are left out).</summary>
    public IReadOnlyList<VfsEntry> Items => _items;

    /// <summary>The index of the item shown.</summary>
    public int Index => _index;

    /// <summary>The item shown (null: none left).</summary>
    public VfsEntry? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;

    /// <summary>The note shown last (tests).</summary>
    public string? LastNote { get; private set; }

    /// <summary>The last action a key started (tests wait for it).</summary>
    public Task Working { get; private set; } = Task.CompletedTask;

    /// <summary>The picture on the stage (null: a video, a PDF page not drawn yet, a problem).</summary>
    public IImage? ShownImage => _image.Source;

    /// <summary>Whether the info strip is shown.</summary>
    public bool InfoShown => _infoStrip.IsVisible;

    /// <summary>The text of the info strip.</summary>
    public string InfoText => _info.Text ?? string.Empty;

    /// <summary>Whether pictures are shown at their size (else fitted).</summary>
    public bool ActualSize => _actualSize;

    /// <summary>The names of the tags shown for the item (its chips).</summary>
    public IReadOnlyList<string> ShownTags { get; private set; } = [];

    /// <summary>The text shown instead of the item (null: the item is shown).</summary>
    public string? PlaceholderText => _placeholder.IsVisible ? _placeholderText.Text : null;

    /// <summary>The page of the PDF shown (0 based).</summary>
    public int PdfPage => _pdfPage;

    /// <summary>How many decoded pictures are kept (shown one and the ones read ahead).</summary>
    public int KeptPictures => _cache.Count;

    /// <summary>The item's kind in the gallery; null: not shown there.</summary>
    public static GalleryKind? KindOf(VfsEntry entry)
    {
        if (entry.IsDirectory)
        {
            return null;
        }
        if (PictureProcessor.CanRead(entry.Extension) || ThumbnailService.DecodableExtensions.Contains(entry.Extension))
        {
            return GalleryKind.Picture;
        }
        if (entry.Extension.Equals("pdf", StringComparison.OrdinalIgnoreCase))
        {
            return PdfDocument.IsAvailable ? GalleryKind.Pdf : null;
        }
        return FileKinds.Classify(entry) == FileKind.Video ? GalleryKind.Video : null;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_version == 0)
        {
            Show(_index);
            StartAnalysis();
        }
    }

    // ---------------------------------------------------------------- keys

    /// <summary>A key pressed in the gallery; whether it was used.</summary>
    public bool HandleKey(Key key, KeyModifiers modifiers)
    {
        if (HandleAskKey(key) || HandleCompareKey(key, modifiers))
        {
            return true;
        }
        var command = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta);
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        switch (key)
        {
            case Key.Escape:
                Close();
                return true;
            case Key.Right or Key.Down when !command:
                Move(_index + 1);
                return true;
            case Key.Left or Key.Up when !command:
                Move(_index - 1);
                return true;
            case Key.Home:
                Move(0);
                return true;
            case Key.End:
                Move(_items.Count - 1);
                return true;
            case Key.PageDown:
                TurnPdfPage(1);
                return true;
            case Key.PageUp:
                TurnPdfPage(-1);
                return true;
            case Key.Delete or Key.Back when !command:
                Working = TrashAsync();
                return true;
            case Key.Z when command:
                Working = UndoAsync();
                return true;
            case >= Key.D1 and <= Key.D7 when !command:
                ToggleTag(key - Key.D1);
                return true;
            case >= Key.NumPad1 and <= Key.NumPad7 when !command:
                ToggleTag(key - Key.NumPad1);
                return true;
            case Key.D0 or Key.NumPad0 when !command:
                ClearTags();
                return true;
            case Key.M when !command:
                ToggleMark();
                return true;
            case Key.R when !command:
                Working = TurnAsync(clockwise: !shift);
                return true;
            case Key.I when !command:
                _infoStrip.IsVisible = !_infoStrip.IsVisible;
                UpdateInfo();
                return true;
            case Key.F when !command:
                ToggleActualSize();
                return true;
            case Key.Space:
                PlayOrPause();
                return true;
            case Key.C when !command:
                StartCompare();
                return true;
            case Key.G when !command:
                AskKeepBest();
                return true;
            case Key.S when !command:
                ToggleGroupAlike();
                return true;
            case Key.B when !command && shift:
                Working = MarkBlurryAsync();
                return true;
            case Key.B when !command:
                NextBlurry();
                return true;
            default:
                return false;
        }
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_comparing || _actualSize || _playing is not null || e.Delta.Y == 0)
        {
            return; // at 100% the wheel scrolls the picture
        }
        Move(_index + (e.Delta.Y < 0 ? 1 : -1));
        e.Handled = true;
    }

    /// <summary>Closes the gallery (once): the main window puts the panel's cursor on the item shown last.</summary>
    public void Close()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        StopMedia();
        _request.Closed?.Invoke(Current, _changed);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- showing an item

    private void Move(int index)
    {
        if (_items.Count == 0)
        {
            return;
        }
        index = Math.Clamp(index, 0, _items.Count - 1);
        if (index != _index || _version == 0)
        {
            Show(index);
        }
    }

    /// <summary>Shows the item at <paramref name="index"/>.</summary>
    public void Show(int index)
    {
        var version = ++_version;
        LeaveCompare();
        CancelAsk();
        StopMedia();
        _pdf?.Dispose();
        _pdf = null;
        _pdfPage = 0;
        _image.Source = null;
        _pdfBitmap?.Dispose();
        _pdfBitmap = null;
        _actual?.Dispose();
        _actual = null;
        _shown = null;
        _image.Source = null;
        if (_items.Count == 0)
        {
            _index = 0;
            _title.Text = string.Empty;
            _position.Text = string.Empty;
            ShowPlaceholder("—", "Nothing is left to show.");
            UpdateChips();
            UpdateStrip();
            UpdateInfo();
            return;
        }
        _index = Math.Clamp(index, 0, _items.Count - 1);
        var entry = _items[_index];
        _title.Text = entry.Name;
        _position.Text = string.Format(CultureInfo.CurrentCulture, "{0} / {1}", _index + 1, _items.Count);
        UpdateChips();
        UpdateStrip();
        UpdateInfo();
        switch (KindOf(entry))
        {
            case GalleryKind.Video:
                ShowVideo(entry);
                break;
            case GalleryKind.Pdf:
                ShowPlaceholder("📄", "Loading...");
                Working = ShowPdfAsync(entry, version);
                break;
            default:
                ShowPlaceholder(string.Empty, "Loading...");
                Working = ShowPictureAsync(entry, version);
                break;
        }
        Trim();
        Preload();
    }

    private void ShowPlaceholder(string glyph, string text)
    {
        _glyph.Text = glyph;
        _glyph.IsVisible = glyph.Length > 0;
        _placeholderText.Text = text;
        _placeholder.IsVisible = true;
        _scroll.IsVisible = false;
        _mediaHost.IsVisible = false;
    }

    private void ShowImage(IImage? image, double width, double height)
    {
        _image.Source = image;
        _placeholder.IsVisible = false;
        _scroll.IsVisible = true;
        _mediaHost.IsVisible = false;
        if (_actualSize && image is not null)
        {
            var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            _image.Width = width / scale;
            _image.Height = height / scale;
        }
        else
        {
            _image.Width = double.NaN;
            _image.Height = double.NaN;
        }
    }

    private async Task ShowPictureAsync(VfsEntry entry, int version)
    {
        var decoded = await Get(entry).ConfigureAwait(true);
        if (version != _version)
        {
            return;
        }
        _shown = decoded;
        if (decoded.Problem is { } problem)
        {
            ShowPlaceholder("⚠", problem);
            UpdateInfo();
            return;
        }
        if (_actualSize)
        {
            await ShowActualAsync(entry, version).ConfigureAwait(true);
            return;
        }
        ShowImage(decoded.Bitmap, decoded.Bitmap?.PixelSize.Width ?? 0, decoded.Bitmap?.PixelSize.Height ?? 0);
        UpdateInfo();
    }

    /// <summary>The picture at its own size (decoded for it alone, let go when another item is shown).</summary>
    private async Task ShowActualAsync(VfsEntry entry, int version)
    {
        _actual ??= await DecodeAsync(entry, MaxActualSide, _cts.Token).ConfigureAwait(true);
        if (version != _version)
        {
            return;
        }
        if (_actual.Bitmap is { } bitmap)
        {
            ShowImage(bitmap, bitmap.PixelSize.Width, bitmap.PixelSize.Height);
        }
        UpdateInfo();
    }

    private void ToggleActualSize()
    {
        if (Current is not { } entry || KindOf(entry) != GalleryKind.Picture)
        {
            return;
        }
        _actualSize = !_actualSize;
        ApplyFit();
        Working = _actualSize ? ShowActualAsync(entry, _version) : ShowPictureAsync(entry, _version);
    }

    private void ApplyFit()
    {
        var bars = _actualSize ? Avalonia.Controls.Primitives.ScrollBarVisibility.Auto : Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        _scroll.HorizontalScrollBarVisibility = bars;
        _scroll.VerticalScrollBarVisibility = bars;
        _image.Stretch = _actualSize ? Stretch.None : Stretch.Uniform;
        _image.HorizontalAlignment = HorizontalAlignment.Center;
        _image.VerticalAlignment = VerticalAlignment.Center;
    }

    // ---------------------------------------------------------------- decoding

    /// <summary>A picture read for the stage: the bitmap, its upright size and its photo data, or the problem.</summary>
    private sealed class Decoded : IDisposable
    {
        public Bitmap? Bitmap { get; init; }

        public int Width { get; init; }

        public int Height { get; init; }

        public IReadOnlyList<PhotoFact> Facts { get; init; } = [];

        public string? Problem { get; init; }

        public void Dispose() => Bitmap?.Dispose();
    }

    private static string CacheKey(VfsEntry entry) => entry.Path.ToString();

    /// <summary>The measuring of the last turned picture (tests wait for it).</summary>
    internal Task MeasuredAgain { get; private set; } = Task.CompletedTask;

    private Task<Decoded> Get(VfsEntry entry)
    {
        var key = CacheKey(entry);
        if (_cache.TryGetValue(key, out var kept))
        {
            return kept.Task;
        }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        var task = DecodeAsync(entry, ScreenSide(), cts.Token);
        _cache[key] = (cts, task);
        return task;
    }

    /// <summary>The next and previous pictures decoded ahead.</summary>
    private void Preload()
    {
        for (var step = 1; step <= Preloaded; step++)
        {
            foreach (var at in new[] { _index + step, _index - step })
            {
                if (at >= 0 && at < _items.Count && KindOf(_items[at]) == GalleryKind.Picture)
                {
                    _ = Get(_items[at]);
                }
            }
        }
    }

    /// <summary>Pictures further than <see cref="Preloaded"/> from the shown one are let go.</summary>
    private void Trim()
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        for (var at = Math.Max(0, _index - Preloaded); at <= Math.Min(_items.Count - 1, _index + Preloaded); at++)
        {
            keep.Add(CacheKey(_items[at]));
        }
        foreach (var key in _cache.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            Forget(key);
        }
    }

    private void Forget(string key)
    {
        if (!_cache.Remove(key, out var kept))
        {
            return;
        }
        kept.Cts.Cancel();
        _ = DisposeLaterAsync(kept.Task, kept.Cts);
    }

    private static async Task DisposeLaterAsync(Task<Decoded> task, CancellationTokenSource cts)
    {
        try
        {
            (await task.ConfigureAwait(true)).Dispose();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    /// <summary>The longest side of the screen in pixels: pictures are decoded no larger.</summary>
    private int ScreenSide()
    {
        var top = TopLevel.GetTopLevel(this);
        var screen = top?.Screens?.ScreenFromVisual(this) ?? top?.Screens?.Primary;
        var side = screen is { } s ? Math.Max(s.Bounds.Width, s.Bounds.Height) : 1920;
        return Math.Clamp(side, 640, 4096);
    }

    private async Task<Decoded> DecodeAsync(VfsEntry entry, int maxSide, CancellationToken cancellationToken)
    {
        await _decoding.WaitAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            byte[] data;
            await using (var stream = await _request.Registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(true))
            {
                data = await LimitedRead.ReadAllAsync(stream, PictureProcessor.MaxFileBytes, entry.Name, cancellationToken).ConfigureAwait(true);
            }
            if (SystemPictureConverter.Handles(entry.Extension))
            {
                data = await SystemPictureConverter.ToJpegAsync(data, entry.Extension, cancellationToken).ConfigureAwait(true);
            }
            var (picture, info, facts) = await Task.Run(() =>
            {
                var info = PictureProcessor.Info(data);
                var picture = PictureProcessor.Preview(data, maxSide, new PictureOptions(), applied: true);
                using var stream = new MemoryStream(data, writable: false);
                return (picture, info, PhotoDetails.Read(stream).Summary);
            }, cancellationToken).ConfigureAwait(true);
            using (picture)
            {
                var (width, height) = info is null ? (picture.Width, picture.Height) : info.Sideways ? (info.Height, info.Width) : (info.Width, info.Height);
                return new Decoded { Bitmap = PictureToolView.ToBitmap(picture), Width = width, Height = height, Facts = facts };
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return new Decoded { Problem = ex.Message };
        }
        finally
        {
            _decoding.Release();
        }
    }

    // ---------------------------------------------------------------- videos

    private void ShowVideo(VfsEntry entry)
    {
        var playable = MediaSupport.IsAvailable;
        ShowPlaceholder("▶", playable ? "Space plays the video." : MediaSupport.Error ?? "VLC is not installed: videos are not played here.");
        if (_request.Thumbnails?.Get(entry, 512, () =>
            {
                if (ReferenceEquals(Current, entry) && _playing is null)
                {
                    ShowVideo(entry);
                }
            }) is { } thumbnail)
        {
            ShowImage(thumbnail.Bitmap, thumbnail.Bitmap.PixelSize.Width, thumbnail.Bitmap.PixelSize.Height);
        }
    }

    private void PlayOrPause()
    {
        if (Current is not { } entry || KindOf(entry) != GalleryKind.Video)
        {
            return;
        }
        if (MediaSupport.LibVlc is not { } vlc)
        {
            Note(MediaSupport.Error ?? "VLC is not installed: videos are not played here.");
            return;
        }
        var key = CacheKey(entry);
        if (_media is not null && _playing == key)
        {
            _media.TogglePause();
            return;
        }
        _media ??= new MediaView(vlc, MediaSupport.Positions);
        var registry = _request.Registry;
        _media.Play(entry.Path.ToDisplayString(), entry.Path.IsLocal ? entry.Path.Path : null,
            () => registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None).GetAwaiter().GetResult());
        _playing = key;
        _mediaHost.Content = _media;
        _mediaHost.IsVisible = true;
        _placeholder.IsVisible = false;
        _scroll.IsVisible = false;
    }

    private void StopMedia()
    {
        if (_playing is null)
        {
            return;
        }
        _media?.Stop();
        _playing = null;
        _mediaHost.IsVisible = false;
    }

    // ---------------------------------------------------------------- PDFs

    private async Task ShowPdfAsync(VfsEntry entry, int version)
    {
        PdfDocument? document = null;
        try
        {
            byte[] data;
            await using (var stream = await _request.Registry.Resolve(entry.Path).OpenReadAsync(entry.Path, _cts.Token).ConfigureAwait(true))
            {
                data = await LimitedRead.ReadAllAsync(stream, MaxPdfBytes, entry.Name, _cts.Token).ConfigureAwait(true);
            }
            document = await OpenPdfAsync(entry, data, version).ConfigureAwait(true);
            if (document is null)
            {
                return;
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (IOException ex)
        {
            if (version == _version)
            {
                ShowPlaceholder("⚠", ex.Message);
            }
            return;
        }
        if (version != _version)
        {
            document.Dispose();
            return;
        }
        _pdf = document;
        _pdfPage = 0;
        await DrawPdfPageAsync(version).ConfigureAwait(true);
    }

    /// <summary>
    /// Opens a PDF, asking its password when it is protected (user's request, 20 December 2026: the gallery refused
    /// protected PDFs): three tries, the password kept while the gallery is open. Null: not given or another item shown.
    /// </summary>
    private async Task<PdfDocument?> OpenPdfAsync(VfsEntry entry, byte[] data, int version)
    {
        var key = entry.Path.ToString();
        var password = _pdfPasswords.GetValueOrDefault(key);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var tried = password;
                var document = await Task.Run(() => PdfDocument.Open(data, tried), _cts.Token).ConfigureAwait(true);
                if (tried is not null)
                {
                    _pdfPasswords[key] = tried;
                }
                return document;
            }
            catch (PdfPasswordException ex) when (attempt <= 3 && _request.AskPassword is { } ask && version == _version)
            {
                _pdfPasswords.Remove(key);
                password = await ask(entry.Name, ex.Wrong).ConfigureAwait(true);
                if (string.IsNullOrEmpty(password))
                {
                    if (version == _version)
                    {
                        ShowPlaceholder("🔒", Core.Localization.Localizer.T("The PDF is protected by a password."));
                    }
                    return null;
                }
                if (version != _version)
                {
                    return null;
                }
            }
        }
    }

    private void TurnPdfPage(int delta)
    {
        if (_pdf is not { } pdf)
        {
            return;
        }
        var page = Math.Clamp(_pdfPage + delta, 0, pdf.PageCount - 1);
        if (page != _pdfPage)
        {
            _pdfPage = page;
            Working = DrawPdfPageAsync(_version);
        }
    }

    private async Task DrawPdfPageAsync(int version)
    {
        if (_pdf is not { } pdf || pdf.PageCount == 0)
        {
            return;
        }
        var page = _pdfPage;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var area = _stage.Bounds.Size is { Width: > 10, Height: > 10 } size ? size : new Size(1200, 800);
        var (pageWidth, pageHeight) = pdf.PageSize(page);
        var fit = Math.Min(area.Width / pageWidth, area.Height / pageHeight) * scale;
        var (width, height) = PdfView.PagePixels(pageWidth * fit, pageWidth, pageHeight);
        var pixels = await Task.Run(() => pdf.Render(page, width, height)).ConfigureAwait(true);
        if (version != _version || !ReferenceEquals(pdf, _pdf) || page != _pdfPage)
        {
            return;
        }
        var previous = _pdfBitmap;
        _pdfBitmap = PdfView.ToBitmap(pixels, width, height);
        ShowImage(_pdfBitmap, width, height);
        previous?.Dispose();
        _position.Text = string.Format(CultureInfo.CurrentCulture, "{0} / {1}", _index + 1, _items.Count)
            + " · " + string.Format(CultureInfo.CurrentCulture, "Page {0} of {1}", page + 1, pdf.PageCount);
        UpdateInfo();
    }

    // ---------------------------------------------------------------- sorting keys

    private async Task TrashAsync()
    {
        if (Current is not { } entry || _request.Trash is not { } trash)
        {
            return;
        }
        StopMedia();
        var result = await trash(entry).ConfigureAwait(true);
        if (!result.Moved)
        {
            Note(result.Problem ?? "The file was not moved to the trash.");
            return;
        }
        _changed = true;
        var index = _items.IndexOf(entry);
        if (index < 0)
        {
            return;
        }
        _items.RemoveAt(index);
        Forget(CacheKey(entry));
        if (result.Undo is { } step)
        {
            _undo.Push((step, [(entry, index)]));
            Note(string.Format(CultureInfo.CurrentCulture, entry.Path.IsLocal ? "“{0}” is in the trash. Ctrl+Z brings it back."
                : "“{0}” was deleted. Ctrl+Z brings it back.", entry.Name));
        }
        else
        {
            Note(string.Format(CultureInfo.CurrentCulture, entry.Path.IsLocal ? "“{0}” is in the trash." : "“{0}” was deleted.", entry.Name));
        }
        Show(Math.Min(index, _items.Count - 1));
        var showing = Working;
        await showing.ConfigureAwait(true);
    }

    private async Task UndoAsync()
    {
        if (_undo.Count == 0 || _request.Undo is not { } undo)
        {
            Note("Nothing to undo in the gallery.");
            return;
        }
        var (step, entries) = _undo.Pop();
        var result = await undo(step).ConfigureAwait(true);
        if (result.Problems.Count > 0 && result.Done == 0)
        {
            Note(result.Problems[0]);
            return;
        }
        _changed = true;
        var index = 0;
        foreach (var (entry, at) in entries.OrderBy(e => e.Index))
        {
            index = Math.Clamp(at, 0, _items.Count);
            _items.Insert(index, entry);
        }
        Note(result.Problems.Count > 0 ? result.Problems[0]
            : entries.Count == 1 ? string.Format(CultureInfo.CurrentCulture, "“{0}” is back.", entries[0].Entry.Name)
            : string.Format(CultureInfo.CurrentCulture, "{0} pictures are back.", entries.Count));
        Show(entries.Count == 1 ? index : Math.Clamp(entries.Min(e => e.Index), 0, _items.Count - 1));
        var showing = Working;
        await showing.ConfigureAwait(true);
    }

    private void ToggleTag(int position)
    {
        if (Current is not { } entry || _request.Tags is not { } tags)
        {
            return;
        }
        if (position >= _request.TagList.Count)
        {
            Note(string.Format(CultureInfo.CurrentCulture, "There is no tag {0}. Mark > Tags > Edit tags... adds tags.", position + 1));
            return;
        }
        tags.Toggle([entry.Path], _request.TagList[position].Name);
        UpdateChips();
        UpdateStrip();
    }

    private void ClearTags()
    {
        if (Current is { } entry && _request.Tags is { } tags)
        {
            tags.Clear([entry.Path]);
            UpdateChips();
            UpdateStrip();
        }
    }

    private void ToggleMark()
    {
        if (Current is { } entry && _request.ToggleMark is { } toggle)
        {
            toggle(entry);
            UpdateChips();
            UpdateStrip();
        }
    }

    private async Task TurnAsync(bool clockwise)
    {
        if (Current is not { } entry || KindOf(entry) != GalleryKind.Picture)
        {
            return;
        }
        var jpeg = entry.Extension.ToLowerInvariant() is "jpg" or "jpeg" or "jpe" or "jfif";
        if (!jpeg)
        {
            Note("Only JPEG files are turned (without loss).");
            return;
        }
        if (!entry.Path.IsLocal && ReadOnlyPlaces.ReasonFor(_request.Registry, entry.Path) is { } reason)
        {
            Note(reason);
            return;
        }
        VfsEntry turnedEntry;
        try
        {
            turnedEntry = entry.Path.IsLocal
                ? await Task.Run(() =>
                {
                    JpegOrientation.Turn(entry.Path.Path, clockwise);
                    var file = new FileInfo(entry.Path.Path);
                    return entry with { LastWriteTime = file.LastWriteTime, Size = file.Length };
                }).ConfigureAwait(true)
                : await TurnElsewhereAsync(entry, clockwise).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Note(ex.Message);
            return;
        }
        _changed = true;
        Forget(CacheKey(entry));
        var index = _items.IndexOf(entry);
        if (index >= 0)
        {
            _items[index] = turnedEntry;
            MeasuredAgain = MeasureAgainAsync(_items[index]); // the hash and the sharpness of the turned picture
        }
        Show(_index);
        var showing = Working;
        await showing.ConfigureAwait(true);
    }

    /// <summary>A JPEG of a server turned through a copy on this computer, written back.</summary>
    private async Task<VfsEntry> TurnElsewhereAsync(VfsEntry entry, bool clockwise)
    {
        var provider = _request.Registry.Resolve(entry.Path);
        var folder = Path.Combine(Core.Config.PrivateTemp.Folder("NextCommander-gallery-turn"), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var copy = Path.Combine(folder, "picture.jpg");
        try
        {
            await using (var source = await provider.OpenReadAsync(entry.Path, CancellationToken.None).ConfigureAwait(false))
            await using (var output = File.Create(copy))
            {
                await source.CopyToAsync(output).ConfigureAwait(false);
            }
            JpegOrientation.Turn(copy, clockwise);
            await using (var source = File.OpenRead(copy))
            await using (var output = await provider.OpenWriteAsync(entry.Path, overwrite: true, CancellationToken.None).ConfigureAwait(false))
            {
                await source.CopyToAsync(output).ConfigureAwait(false);
            }
            return await provider.GetEntryAsync(entry.Path, CancellationToken.None).ConfigureAwait(false)
                ?? entry with { Size = new FileInfo(copy).Length };
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // left for the temp folder's cleaning
            }
        }
    }

    // ---------------------------------------------------------------- chips, strip, info

    private void UpdateChips()
    {
        _chips.Children.Clear();
        if (Current is not { } entry)
        {
            ShownTags = [];
            return;
        }
        var names = _request.Tags?.TagsOf(entry.Path) ?? [];
        ShownTags = names;
        foreach (var name in names)
        {
            var color = _request.TagList.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Color;
            var position = _request.TagList.ToList().FindIndex(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            _chips.Children.Add(Chip(position is >= 0 and < 7 ? $"{position + 1}  {name}" : name, ParseColor(color)));
        }
        if (_request.IsMarked?.Invoke(entry) == true)
        {
            _chips.Children.Add(Chip("Marked", Color.FromRgb(0x3B, 0x82, 0xF6), noloc: false));
        }
    }

    private static Border Chip(string text, Color color, bool noloc = true)
    {
        var label = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        if (noloc)
        {
            label.Classes.Add("noloc"); // the tag's own name
        }
        return new Border
        {
            Background = new SolidColorBrush(color),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            Margin = new Thickness(3, 2),
            Child = label,
        };
    }

    private static Color ParseColor(string? text) => text is not null && Color.TryParse(text, out var color) ? color : Colors.Gray;

    private void UpdateStrip()
    {
        _strip.Children.Clear();
        if (_items.Count == 0)
        {
            return;
        }
        RecomputeRuns();
        var first = Math.Max(0, _index - StripReach);
        var last = Math.Min(_items.Count - 1, _index + StripReach);
        for (var at = first; at <= last; at++)
        {
            _strip.Children.Add(StripCell(at, Tile(at)));
        }
    }

    private Border Tile(int at)
    {
        var entry = _items[at];
        Control content;
        if (_request.Thumbnails?.Get(entry, 128, RefreshStripLater) is { } thumbnail)
        {
            content = new Image
            {
                Source = thumbnail.Bitmap,
                Stretch = Stretch.UniformToFill,
                RenderTransform = thumbnail.RotationDegrees == 0 ? null : new RotateTransform(thumbnail.RotationDegrees),
            };
        }
        else
        {
            content = new TextBlock
            {
                Text = KindOf(entry) switch { GalleryKind.Video => "▶", GalleryKind.Pdf => "PDF", _ => "🖼" },
                Foreground = Brushes.Gray,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 18,
            };
        }
        var marks = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(3) };
        foreach (var name in _request.Tags?.TagsOf(entry.Path) ?? [])
        {
            var color = _request.TagList.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))?.Color;
            marks.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(ParseColor(color)) });
        }
        if (_request.IsMarked?.Invoke(entry) == true)
        {
            marks.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = Brushes.DodgerBlue });
        }
        var tile = new Border
        {
            Width = 88,
            Height = 66,
            CornerRadius = new CornerRadius(4),
            ClipToBounds = true,
            Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2E)),
            BorderThickness = new Thickness(at == _index ? 2 : 0),
            BorderBrush = Brushes.White,
            Opacity = at == _index ? 1 : 0.7,
            Child = new Grid { Children = { content, marks, BlurBadge(entry) } },
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        MarkKeepChoice(tile, at);
        ToolTip.SetTip(tile, entry.Name);
        tile.PointerPressed += (_, e) =>
        {
            var index = _items.IndexOf(entry);
            if (index >= 0)
            {
                Move(index);
            }
            e.Handled = true;
        };
        return tile;
    }

    private bool _stripPosted;

    private void RefreshStripLater()
    {
        if (_stripPosted || _closed)
        {
            return;
        }
        _stripPosted = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _stripPosted = false;
            UpdateStrip();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void UpdateInfo()
    {
        if (!_infoStrip.IsVisible || Current is not { } entry)
        {
            _info.Text = string.Empty;
            return;
        }
        var parts = new List<string> { entry.Name, PictureToolView.FileSize(entry.Size), entry.LastWriteTime.ToString("g", CultureInfo.CurrentCulture) };
        var decoded = _actual ?? _shown;
        if (decoded is { Problem: null, Width: > 0 })
        {
            parts.Add(string.Format(CultureInfo.CurrentCulture, "{0} × {1}", decoded.Width, decoded.Height));
        }
        if (_pdf is { } pdf)
        {
            parts.Add(string.Format(CultureInfo.CurrentCulture, "Page {0} of {1}", _pdfPage + 1, pdf.PageCount));
        }
        var lines = new List<string> { string.Join("  ·  ", parts) };
        if (QualityLine(entry) is { } quality)
        {
            lines.Add(quality);
        }
        if (decoded is not null)
        {
            var facts = decoded.Facts.Where(f => f.Label is "Date taken" or "Camera" or "Lens" or "Exposure")
                .Select(f => Core.Localization.Localizer.T(f.Label) + ": " + f.Value).ToList();
            if (facts.Count > 0)
            {
                lines.Add(string.Join("  ·  ", facts));
            }
        }
        _info.Text = string.Join(Environment.NewLine, lines);
    }

    private void Note(string text)
    {
        LastNote = text;
        _noteText.Text = text;
        _note.IsVisible = true;
        _noteTimer?.Dispose();
        _noteTimer = Avalonia.Threading.DispatcherTimer.RunOnce(() => _note.IsVisible = false, TimeSpan.FromSeconds(3));
    }

    public void Dispose()
    {
        ReleaseCompare();
        StopMedia();
        _noteTimer?.Dispose();
        _cts.Cancel();
        foreach (var key in _cache.Keys.ToList())
        {
            Forget(key);
        }
        _actual?.Dispose();
        _actual = null;
        _pdf?.Dispose();
        _pdf = null;
        _pdfBitmap?.Dispose();
        _pdfBitmap = null;
        _media?.Dispose();
        _media = null;
    }
}
