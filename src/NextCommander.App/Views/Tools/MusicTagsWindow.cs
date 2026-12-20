using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.Services.Design;
using NextCommander.Columns;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.Views.Tools;

/// <summary>What the music tag editor works with (made by <see cref="ViewModels.MainWindowViewModel.EditMusicTagsAsync"/>).</summary>
/// <param name="Songs">The songs, in the panel's order.</param>
/// <param name="Read">Reads a song's tags (null: it could not be read).</param>
/// <param name="Save">Writes the changes as one job of the queue (Ctrl+Z undoes it) and returns the job.</param>
public sealed record MusicTagsRequest(
    IReadOnlyList<VfsEntry> Songs,
    Func<VfsPath, CancellationToken, Task<MusicTagValues?>> Read,
    Func<IReadOnlyList<MusicTagEdit>, Task<MusicTagJob>> Save);

/// <summary>
/// Tools > Edit music tags... (user's request, 20 December 2026; the look after the user's HTML template, same day): the songs on the left (cover, title over the file name, artist, album,
/// track; a dot on songs with changes), the helpers above them (number the tracks, fill from the file name in a panel
/// over the list with placeholders to click and a preview, title case), the form of the chosen songs on the right in
/// sections (Song: title, artist with Swap; Album: album, album artist with "Artist", year, track, of, disc; Details:
/// genre with chips, comment, the cover as a drop square). With several songs chosen a field whose values differ says
/// "Mixed — leave empty to keep" and stays as it is unless something is typed into it; a field with a change has a dot.
/// Changes are kept until Save (or Revert), which writes them through the job queue; what a helper did is told by a toast.
/// </summary>
public sealed class MusicTagsWindow : Window
{
    private const string MixedText = "Mixed — leave empty to keep";
    private const string MusicIcon = "M6,12.25 L6,3.25 L14,1.75 L14,10.75 M6,12.25 A2,2 0 1 1 2,12.25 A2,2 0 1 1 6,12.25 Z M14,10.75 A2,2 0 1 1 10,10.75 A2,2 0 1 1 14,10.75 Z";
    private const string HashIcon = "M2.5,6 L13.5,6 M2.5,10 L13.5,10 M6.75,2.5 L5.25,13.5 M10.75,2.5 L9.25,13.5";
    private const string NameIcon = "M9.25,1.75 L4,1.75 L4,14.25 L12,14.25 L12,4.5 Z M9.25,1.75 L9.25,4.5 L12,4.5 M6,8.75 L10,8.75 M6,11.25 L8.75,11.25";
    private const string CaseIcon = "M1.5,12.5 L4.75,3.5 L8,12.5 M2.7,9.5 L6.8,9.5 M14.25,8 L14.25,12.5 M14.25,10.25 A2.1,2.1 0 1 1 10.05,10.25 A2.1,2.1 0 1 1 14.25,10.25 Z";
    private const string SwapIcon = "M5,2.5 L2.5,5 L5,7.5 M2.5,5 L12,5 M11,8.5 L13.5,11 L11,13.5 M13.5,11 L4,11";
    private const string CopyIcon = "M5.75,5.75 L13.25,5.75 L13.25,13.25 L5.75,13.25 Z M10.25,5.75 L10.25,2.75 L2.75,2.75 L2.75,10.25 L5.75,10.25";
    private const string ImagePlusIcon = "M13.75,8 L13.75,12.25 A1.5,1.5 0 0 1 12.25,13.75 L3.75,13.75 A1.5,1.5 0 0 1 2.25,12.25 L2.25,3.75 A1.5,1.5 0 0 1 3.75,2.25 L8,2.25 M6,6.25 A1,1 0 1 1 6,6.24 M13.75,10.5 L10.75,7.5 L4.5,13.75 M12,1.75 L12,5.75 M10,3.75 L14,3.75";

    private static readonly MusicTagField[] s_fields =
    [
        MusicTagField.Title, MusicTagField.Artist, MusicTagField.Album, MusicTagField.AlbumArtist, MusicTagField.Year,
        MusicTagField.Track, MusicTagField.TrackCount, MusicTagField.Disc, MusicTagField.Genre, MusicTagField.Comment,
    ];

    /// <summary>The genres the chips offer after the ones the songs have.</summary>
    private static readonly string[] s_chipGenres = ["Pop", "Rock", "Jazz", "Classical", "Electronic", "Hip-Hop"];

    private readonly MusicTagsRequest _request;
    private readonly List<Row> _rows;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Classes = { "nc-songs" } };
    private readonly TextBlock _selected = new() { Classes = { "nc-meta", "noloc" }, Margin = new Thickness(8, 0, 4, 0) };
    private readonly Dictionary<MusicTagField, Control> _boxes = [];
    private readonly Dictionary<MusicTagField, Control> _fieldViews = [];
    private readonly Dictionary<MusicTagField, string> _loaded = [];
    private readonly Dictionary<Row, Dictionary<MusicTagField, string>> _formBase = [];
    private readonly WrapPanel _genreChips = new();
    private readonly TextBlock _commentCount = new() { Classes = { "nc-hint" }, VerticalAlignment = VerticalAlignment.Bottom };

    private readonly Panel _drop = new() { Width = 116, Height = 116, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent };
    private readonly Border _dropFrame = new() { CornerRadius = new CornerRadius(12), ClipToBounds = true };
    private readonly Rectangle _dropDashes = new() { RadiusX = 12, RadiusY = 12, StrokeThickness = 1.5, StrokeDashArray = [4, 3] };
    private readonly Control _dropIcon = Nc.Icon(ImagePlusIcon, 22, "NcFaintBrush");
    private readonly Image _cover = new() { Stretch = Stretch.UniformToFill };
    private readonly TextBlock _coverTitle = new() { FontWeight = FontWeight.Medium };
    private readonly TextBlock _coverNote = new() { Classes = { "nc-hint", "noloc" } };
    private readonly Button _coverSaveAs = Nc.Button("Save as...", "sm");
    private readonly Button _coverRemove = Nc.Button("Remove", "sm", icon: Nc.Icons.Trash);

    private readonly Border _fillPanel = new() { IsVisible = false, Classes = { "nc-popover" } };
    private readonly Button _fillButton;
    private readonly TextBox _pattern = new() { Text = "[Track] - [Artist] - [Title]", Classes = { "nc-mono", "noloc" } };
    private readonly StackPanel _fillPreview = new() { Spacing = 3 };
    private readonly Button _fillApply = Nc.Button("Apply", "primary sm");

    private readonly Control _noteInfo;
    private readonly StackPanel _noteDirty = new() { Orientation = Orientation.Horizontal, Spacing = 7, IsVisible = false };
    private readonly TextBlock _dirtyText = new() { Classes = { "noloc" }, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _problem = new() { Classes = { "nc-hint", "bad", "noloc" }, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _revert = Nc.Button("Revert", "ghost", icon: Nc.Icons.Undo);
    private readonly Button _save;

    private readonly Border _toast = new() { Classes = { "nc-toast" }, Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock _toastText = new() { Classes = { "noloc" } };
    private IDisposable? _toastTimer;
    private bool _closeAsked;
    private bool _editing;

    /// <summary>Tests: the picture file chosen for the cover instead of the file dialog (null: cancelled).</summary>
    internal static Func<Task<string?>>? PickPictureOverride { get; set; }

    /// <summary>Tests: where the cover is saved instead of the file dialog (the suggested name in; null: cancelled).</summary>
    internal static Func<string, Task<string?>>? PickSavePathOverride { get; set; }

    public MusicTagsWindow(MusicTagsRequest request)
    {
        _request = request;
        _rows = [.. request.Songs.Select(s => new Row(s))];
        Title = "Edit music tags";
        Width = 1080;
        Height = 780;
        MinWidth = 800;
        MinHeight = 520;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Nc.Apply(this);
        var mac = OperatingSystem.IsMacOS();

        // ---- header: the badge, the title, how many songs
        var badge = new Border { Classes = { "nc-dlg-badge" }, Width = 42, Height = 42, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center, Child = Nc.Icon(MusicIcon, 20, null, 1.6) };
        var titles = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Edit music tags", FontSize = 16, FontWeight = FontWeight.SemiBold });
        titles.Children.Add(Nc.Text(_rows.Count == 1 ? "1 song" : string.Format(CultureInfo.InvariantCulture, "{0} songs", _rows.Count), "nc-meta"));
        var header = new Border
        {
            Padding = new Thickness(20, 16),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { badge, titles } },
        };
        header[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        // ---- the songs: the helpers, the column names, the list, the keys
        _fillButton = Tool("Fill from the file name...", NameIcon, () => { if (_fillPanel.IsVisible) { HideFillFromName(); } else { ShowFillFromName(); } });
        var tools = new DockPanel { Margin = new Thickness(16, 12) };
        DockPanel.SetDock(_selected, Dock.Right);
        tools.Children.Add(_selected);
        tools.Children.Add(new WrapPanel
        {
            Children = { Tool("Number the tracks", HashIcon, NumberTracks), _fillButton, Tool("Title case", CaseIcon, TitleCase) },
        });
        var toolsBar = Lined(tools, bottom: true);

        var columns = new Grid { ColumnDefinitions = RowColumns(), ColumnSpacing = 12, Margin = new Thickness(16, 10, 16, 6) };
        foreach (var (text, column) in new[] { ("Title", 1), ("Artist", 2), ("Album", 3), ("#", 4) })
        {
            var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.Medium, Classes = { "nc-label" } };
            if (column == 4)
            {
                label.HorizontalAlignment = HorizontalAlignment.Right;
                label.Classes.Add("noloc");
            }
            Grid.SetColumn(label, column);
            columns.Children.Add(label);
        }
        foreach (var row in _rows)
        {
            _list.Items.Add(row.View);
        }
        _list.Padding = new Thickness(8, 0, 8, 8);
        _list.SelectionChanged += (_, _) => LoadForm();

        var cmd = mac ? "⌘" : "Ctrl";
        var keys = new WrapPanel { Margin = new Thickness(16, 9) };
        keys.Children.Add(Hint("click to add to selection", Nc.Kbd(cmd)));
        keys.Children.Add(Hint("click for a range", Nc.Kbd(mac ? "⇧" : "Shift")));
        keys.Children.Add(Hint("select all", Nc.Kbd(cmd), Nc.Kbd("A")));
        var keysBar = Lined(keys, bottom: false);

        BuildFillPanel();
        var listArea = new Panel { Children = { _list, _fillPanel } };
        var songs = new DockPanel();
        DockPanel.SetDock(toolsBar, Dock.Top);
        DockPanel.SetDock(columns, Dock.Top);
        DockPanel.SetDock(keysBar, Dock.Bottom);
        songs.Children.AddRange([toolsBar, columns, keysBar, listArea]);
        var songsSide = new Border { Child = songs, BorderThickness = new Thickness(0, 0, 1, 0) };
        songsSide[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");

        // ---- the form
        var form = new StackPanel { Margin = new Thickness(20, 18, 20, 20), Spacing = 14 };
        var swap = TailButton("Swap", SwapIcon, "Swap title and artist", SwapTitleAndArtist);
        var useArtist = TailButton("Artist", CopyIcon, "Use the artist", UseArtistAsAlbumArtist);
        form.Children.AddRange([
            Section("Song"),
            Field(MusicTagField.Title, "Title"),
            Field(MusicTagField.Artist, "Artist", tail: swap),
            Section("Album", top: 6),
            Field(MusicTagField.Album, "Album"),
            Field(MusicTagField.AlbumArtist, "Album artist", tail: useArtist),
            Numbers(),
            Section("Details", top: 6),
            Field(MusicTagField.Genre, "Genre", below: _genreChips),
            Field(MusicTagField.Comment, "Comment", right: _commentCount),
            CoverField(),
        ]);
        var formSide = new ScrollViewer { Content = form, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,440") };
        Grid.SetColumn(formSide, 1);
        body.Children.AddRange([songsSide, formSide]);

        // ---- footer: what Save does, or what is not saved; Revert, Close, Save
        var undoKey = mac ? "⌘Z" : "Ctrl+Z";
        var info = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        info.Children.AddRange([
            Nc.Icon(Nc.Icons.Info, 14),
            Nc.Text("Changes are kept until Save.", "nc-hint"),
            Nc.Kbd(undoKey),
            Nc.Text("in the main window writes the old tags back.", "nc-hint"),
        ]);
        _noteInfo = info;
        _dirtyText[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcWarnBrush");
        _noteDirty.Children.AddRange([Dot(), _dirtyText]);
        var note = new Panel { VerticalAlignment = VerticalAlignment.Center, Children = { _noteInfo, _noteDirty, _problem } };
        _revert.IsVisible = false;
        _revert.Click += (_, _) => Revert();
        var close = Nc.Button("Close");
        close.IsCancel = true;
        close.Click += (_, _) => AskClose();
        _save = Nc.Button("Save", "primary", mac ? "⌘S" : "Ctrl+S");
        _save.IsEnabled = false;
        _save.Click += async (_, _) => await SaveAsync();
        var footer = Nc.Footer([note], _revert, close, _save);
        footer.Padding = new Thickness(20, 12, 16, 12);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([header, footer, body]);

        _toast.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }];
        _toast.HorizontalAlignment = HorizontalAlignment.Center;
        _toast.VerticalAlignment = VerticalAlignment.Bottom;
        _toast.Margin = new Thickness(0, 0, 0, 84);
        _toast.Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Nc.Icon(Nc.Icons.Check, 15, "NcOkBrush", 2), _toastText } };
        Content = new Panel { Children = { root, _toast } };

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnPointerPressedAnywhere, RoutingStrategies.Tunnel);
        Closed += (_, _) =>
        {
            foreach (var row in _rows)
            {
                row.Dispose();
            }
            (_cover.Source as IDisposable)?.Dispose();
        };
        LoadForm();
        Loading = ReadAllAsync();
    }

    /// <summary>The songs' tags being read (tests wait for it).</summary>
    public Task Loading { get; private set; }

    /// <summary>Some song has a change not saved yet.</summary>
    public bool HasChanges => _rows.Any(r => r.HasChanges);

    // ---------------------------------------------------------------- building blocks

    private static ColumnDefinitions RowColumns() => new("44,1.4*,*,*,52");

    private static Border Lined(Control child, bool bottom)
    {
        var border = new Border { Child = child, BorderThickness = bottom ? new Thickness(0, 0, 0, 1) : new Thickness(0, 1, 0, 0) };
        border[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");
        return border;
    }

    private static Button Tool(string text, string icon, Action click)
    {
        var button = Nc.Button(text, "sm", icon: icon);
        button.Margin = new Thickness(0, 0, 6, 0);
        button.Click += (_, _) => click();
        return button;
    }

    private static Button TailButton(string text, string icon, string tip, Action click)
    {
        var button = new Button
        {
            Classes = { "nc-tail" },
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { Nc.Icon(icon, 14, null), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } },
        };
        ToolTip.SetTip(button, L.T(tip));
        Avalonia.Automation.AutomationProperties.SetName(button, L.T(tip));
        button.Click += (_, _) => click();
        return button;
    }

    private static StackPanel Hint(string text, params Control[] keys)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 0, 14, 0) };
        foreach (var key in keys)
        {
            hint.Children.Add(key);
        }
        hint.Children.Add(new TextBlock { Text = text, Classes = { "nc-hint" }, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return hint;
    }

    private static Control Section(string text, double top = 0) =>
        new TextBlock { Text = text, Classes = { "nc-section" }, Margin = new Thickness(0, top, 0, -4) };

    private static Ellipse Dot(double size = 7)
    {
        var dot = new Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        dot[!Shape.FillProperty] = new DynamicResourceExtension("NcWarnBrush");
        return dot;
    }

    // ---------------------------------------------------------------- the songs

    /// <summary>A song of the list: its tags as read, the changes not saved yet, the row drawn.</summary>
    private sealed class Row : IDisposable
    {
        private readonly Border _thumb = new() { Width = 40, Height = 40, CornerRadius = new CornerRadius(8), ClipToBounds = true, Margin = new Thickness(4, 0, 0, 0) };
        private readonly Image _thumbImage = new() { Stretch = Stretch.UniformToFill };
        private readonly Control _thumbIcon = Nc.Icon(MusicIcon, 15, "NcFaintBrush");
        private readonly Ellipse _dot = Dot();
        private readonly TextBlock _title = new() { FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _artist = Dim();
        private readonly TextBlock _album = Dim();
        private readonly TextBlock _track = Dim();
        private MusicPicture? _shownCover;
        private bool _coverDrawn;

        public Row(VfsEntry entry)
        {
            Entry = entry;
            _thumb[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface3Brush");
            _thumb.Child = new Panel { Children = { _thumbIcon, _thumbImage } };
            _dot.IsVisible = false;
            var name = new TextBlock { Text = entry.Name, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "nc-hint", "nc-mono", "noloc" }, TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 2, 0, 0) };
            var titleLine = new DockPanel();
            _dot.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(_dot, Dock.Left);
            titleLine.Children.AddRange([_dot, _title]);
            var cell = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { titleLine, name } };
            _track.HorizontalAlignment = HorizontalAlignment.Right;
            var grid = new Grid { ColumnDefinitions = RowColumns(), ColumnSpacing = 12 };
            Grid.SetColumn(cell, 1);
            Grid.SetColumn(_artist, 2);
            Grid.SetColumn(_album, 3);
            Grid.SetColumn(_track, 4);
            grid.Children.AddRange([_thumb, cell, _artist, _album, _track]);
            var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-8, 4, 0, 4), HorizontalAlignment = HorizontalAlignment.Left, Classes = { "nc-rowbar" } };
            View = new ContentControl { Content = new Panel { Children = { grid, bar } }, Tag = this };
        }

        private static TextBlock Dim() => new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc", "nc-meta" }, FontSize = 13.5 };

        public VfsEntry Entry { get; }

        public ContentControl View { get; }

        /// <summary>The tags as read (null: not read yet, or not readable: <see cref="Failed"/>).</summary>
        public MusicTagValues? Values { get; set; }

        public bool Failed { get; set; }

        public Dictionary<MusicTagField, string> Pending { get; } = [];

        /// <summary>The pictures to write (null: unchanged).</summary>
        public IReadOnlyList<MusicPicture>? PendingPictures { get; set; }

        public string Text(MusicTagField field) => Pending.TryGetValue(field, out var text) ? text : Values?.Text(field) ?? string.Empty;

        public MusicPicture? Cover => PendingPictures is { } pictures ? (pictures.Count > 0 ? pictures[0] : null) : Values?.Cover;

        /// <summary>The field has a value not saved yet.</summary>
        public bool Changed(MusicTagField field) => Values is { } values && Pending.TryGetValue(field, out var text) && text != values.Text(field);

        /// <summary>The change to write: only the fields that differ from the tags read.</summary>
        public MusicTagChange Change()
        {
            var change = new MusicTagChange();
            if (Values is not { } values)
            {
                return change;
            }
            foreach (var (field, text) in Pending)
            {
                if (text != values.Text(field))
                {
                    change = change.With(field, text);
                }
            }
            return PendingPictures is null ? change : change.WithPictures(PendingPictures);
        }

        public bool HasChanges => !Change().IsEmpty;

        public void Draw()
        {
            var title = Text(MusicTagField.Title);
            _title.Text = Failed ? L.T("(cannot be read)") : Values is null ? "…" : title.Length > 0 ? title : L.T("No title");
            _title.Classes.Set("nc-hint", Failed || Values is null || title.Length == 0);
            _title.Classes.Set("noloc", !Failed && Values is not null && title.Length > 0);
            Cell(_artist, Text(MusicTagField.Artist));
            Cell(_album, Text(MusicTagField.Album));
            Cell(_track, Text(MusicTagField.Track));
            _dot.IsVisible = HasChanges;
            ToolTip.SetTip(_dot, HasChanges ? L.T("Unsaved changes") : null);
            DrawCover();
        }

        private static void Cell(TextBlock block, string text)
        {
            block.Text = text.Length > 0 ? text : "—";
            block.Opacity = text.Length > 0 ? 1 : 0.6;
        }

        private void DrawCover()
        {
            var cover = Cover;
            if (_coverDrawn && ReferenceEquals(cover, _shownCover))
            {
                return;
            }
            _coverDrawn = true;
            _shownCover = cover;
            (_thumbImage.Source as IDisposable)?.Dispose();
            _thumbImage.Source = Decode(cover, 80);
            _thumbIcon.IsVisible = _thumbImage.Source is null;
        }

        public void Dispose()
        {
            (_thumbImage.Source as IDisposable)?.Dispose();
            _thumbImage.Source = null;
        }
    }

    private static Bitmap? Decode(MusicPicture? picture, int width)
    {
        if (picture is null)
        {
            return null;
        }
        try
        {
            using var stream = new MemoryStream(picture.Data, writable: false);
            return Bitmap.DecodeToWidth(stream, width);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The tags of every song, four at a time; the first song is chosen.</summary>
    private async Task ReadAllAsync()
    {
        using var gate = new SemaphoreSlim(4);
        await Task.WhenAll(_rows.Select(async row =>
        {
            await gate.WaitAsync();
            try
            {
                var values = await _request.Read(row.Entry.Path, CancellationToken.None);
                row.Values = values;
                row.Failed = values is null;
            }
            finally
            {
                gate.Release();
            }
            row.Draw();
        }));
        if (_list.SelectedItems?.Count is null or 0 && _rows.Count > 0)
        {
            _list.SelectedIndex = 0;
        }
        LoadForm();
        Refresh();
    }

    /// <summary>The chosen songs that could be read.</summary>
    private List<Row> Chosen => [.. (_list.SelectedItems?.OfType<ContentControl>() ?? []).Select(c => (Row)c.Tag!).Where(r => r.Values is not null)];

    /// <summary>What the helpers work on: the chosen songs when more than one is chosen, else every song.</summary>
    private List<Row> HelperRows()
    {
        var chosen = Chosen;
        return chosen.Count > 1 ? [.. _rows.Where(chosen.Contains)] : [.. _rows.Where(r => r.Values is not null)];
    }

    /// <summary>Chooses songs by their places in the list (tests).</summary>
    public void Select(params int[] indexes)
    {
        _list.SelectedItems?.Clear();
        foreach (var index in indexes)
        {
            _list.SelectedItems?.Add(_rows[index].View);
        }
        LoadForm();
    }

    /// <summary>A song's title, artist, album and track as the list shows them (tests).</summary>
    public (string Title, string Artist, string Album, string Track) RowText(int index)
    {
        var row = _rows[index];
        return (row.Text(MusicTagField.Title), row.Text(MusicTagField.Artist), row.Text(MusicTagField.Album), row.Text(MusicTagField.Track));
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        var command = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        if (e.Key == Key.S && command)
        {
            e.Handled = true;
            _ = SaveAsync();
        }
        else if (e.Key == Key.A && command && FocusManager?.GetFocusedElement() is not TextBox)
        {
            e.Handled = true;
            _list.SelectAll();
        }
        else if (e.Key == Key.Escape && _fillPanel.IsVisible)
        {
            e.Handled = true;
            HideFillFromName();
        }
    }

    /// <summary>A press outside the fill panel (and its button) closes it.</summary>
    private void OnPointerPressedAnywhere(object? sender, PointerPressedEventArgs e)
    {
        if (_fillPanel.IsVisible && e.Source is Visual source
            && !source.GetSelfAndVisualAncestors().Any(v => ReferenceEquals(v, _fillPanel) || ReferenceEquals(v, _fillButton)))
        {
            HideFillFromName();
        }
    }

    // ---------------------------------------------------------------- the form

    private Control Field(MusicTagField field, string label, Control? tail = null, Control? right = null, Control? below = null)
    {
        Control box = field switch
        {
            MusicTagField.Genre => new AutoCompleteBox
            {
                ItemsSource = MusicTagWriter.CommonGenres, MinimumPrefixLength = 0, FilterMode = AutoCompleteFilterMode.StartsWith, Classes = { "noloc" },
            },
            MusicTagField.Comment => new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 84, Padding = new Thickness(0, 9, 8, 9), VerticalContentAlignment = VerticalAlignment.Top, Classes = { "noloc" } },
            _ => new TextBox { Classes = { "noloc" } },
        };
        if (MusicTagChange.IsNumber(field) && box is TextBox number)
        {
            number.HorizontalContentAlignment = HorizontalAlignment.Center;
            number.MaxLength = field == MusicTagField.Year ? 4 : 3;
            number.Padding = new Thickness(0);
        }
        if (box is AutoCompleteBox genre)
        {
            genre.TextChanged += (_, _) => OnFieldEdited(field);
        }
        else if (box is TextBox text)
        {
            text.TextChanged += (_, _) => OnFieldEdited(field);
        }
        _boxes[field] = box;
        var combo = tail is null ? Nc.Combo(box, null) : Nc.Combo(box, null, tail);
        if (MusicTagChange.IsNumber(field))
        {
            box.Margin = new Thickness(0);
        }

        var head = new DockPanel { LastChildFill = false };
        var name = new TextBlock { Text = label, Classes = { "nc-label" }, VerticalAlignment = VerticalAlignment.Bottom };
        var dot = Dot(6);
        dot.Margin = new Thickness(6, 0, 0, 3);
        dot.VerticalAlignment = VerticalAlignment.Bottom;
        dot.IsVisible = false;
        dot.Name = "Changed";
        if (right is not null)
        {
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
        }
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(dot, Dock.Left);
        head.Children.AddRange([name, dot]);
        var stack = new StackPanel { Spacing = 6, Children = { head, combo } };
        if (below is not null)
        {
            below.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(below);
        }
        stack.Tag = (combo, dot);
        _fieldViews[field] = stack;
        return stack;
    }

    private Control Numbers()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("1.3*,*,*,*"), ColumnSpacing = 10 };
        var parts = new[] { ("Year", MusicTagField.Year), ("Track", MusicTagField.Track), ("of", MusicTagField.TrackCount), ("Disc", MusicTagField.Disc) };
        for (var i = 0; i < parts.Length; i++)
        {
            var field = Field(parts[i].Item2, parts[i].Item1);
            Grid.SetColumn(field, i);
            grid.Children.Add(field);
        }
        return grid;
    }

    private static string BoxText(Control box) => (box switch { AutoCompleteBox a => a.Text, TextBox t => t.Text, _ => null }) ?? string.Empty;

    private static void SetBox(Control box, string text, string placeholder)
    {
        switch (box)
        {
            case AutoCompleteBox a:
                a.Text = text;
                a.PlaceholderText = placeholder;
                break;
            case TextBox t:
                t.Text = text;
                t.PlaceholderText = placeholder;
                break;
        }
    }

    /// <summary>What a field whose values differ says (the narrow number boxes say it short).</summary>
    private static string MixedOf(MusicTagField field) => L.T(MusicTagChange.IsNumber(field) ? "Mixed" : MixedText);

    private static string PlaceholderOf(MusicTagField field) => field switch
    {
        MusicTagField.Album or MusicTagField.AlbumArtist or MusicTagField.Genre => L.T("Not set"),
        MusicTagField.Comment => L.T("Add a note…"),
        MusicTagField.Year or MusicTagField.Track or MusicTagField.TrackCount or MusicTagField.Disc => "—",
        _ => string.Empty,
    };

    /// <summary>Shows the chosen songs' values; a field whose values differ shows <see cref="MixedText"/> and an empty box.</summary>
    private void LoadForm()
    {
        var chosen = Chosen;
        _formBase.Clear();
        foreach (var row in chosen)
        {
            _formBase[row] = new Dictionary<MusicTagField, string>(row.Pending);
        }
        _editing = true;
        try
        {
            foreach (var field in s_fields)
            {
                var values = chosen.Select(r => r.Text(field)).Distinct(StringComparer.Ordinal).ToList();
                var mixed = values.Count > 1;
                var text = values.Count == 1 ? values[0] : string.Empty;
                _loaded[field] = text;
                var box = _boxes[field];
                if (!box.IsKeyboardFocusWithin || BoxText(box).Trim() != text.Trim())
                {
                    SetBox(box, text, mixed ? MixedOf(field) : PlaceholderOf(field));
                }
                else if (box is TextBox t)
                {
                    t.PlaceholderText = mixed ? MixedOf(field) : PlaceholderOf(field);
                }
                box.IsEnabled = chosen.Count > 0;
            }
        }
        finally
        {
            _editing = false;
        }
        _selected.Text = _list.SelectedItems?.Count > 1 ? L.T("{0} selected").Replace("{0}", _list.SelectedItems.Count.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal) : string.Empty;
        ShowCover(chosen);
        ShowMarks(chosen);
        _closeAsked = false;
    }

    /// <summary>The dots of the fields with changes, the genre chips, the comment's length.</summary>
    private void ShowMarks(List<Row> chosen)
    {
        foreach (var (field, view) in _fieldViews)
        {
            var (combo, dot) = ((Border, Ellipse))view.Tag!;
            var changed = chosen.Any(r => r.Changed(field));
            dot.IsVisible = changed;
            combo.Classes.Set("changed", changed);
        }
        _drop.Classes.Set("changed", chosen.Any(r => r.PendingPictures is not null));
        _coverChanged.IsVisible = chosen.Any(r => r.PendingPictures is not null);

        var genre = chosen.Select(r => r.Text(MusicTagField.Genre)).Distinct(StringComparer.Ordinal).ToList();
        var shown = _rows.Where(r => r.Values is not null).Select(r => r.Text(MusicTagField.Genre)).Where(g => g.Length > 0)
            .GroupBy(g => g, StringComparer.OrdinalIgnoreCase).OrderByDescending(g => g.Count()).Select(g => g.Key)
            .Concat(s_chipGenres).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();
        _genreChips.Children.Clear();
        foreach (var name in shown)
        {
            var chip = Nc.Chip(name, genre.Count == 1 && string.Equals(genre[0], name, StringComparison.OrdinalIgnoreCase));
            chip.Classes.Add("noloc");
            chip.Margin = new Thickness(0, 0, 5, 5);
            chip.IsEnabled = chosen.Count > 0;
            chip.Click += (_, _) => SetGenre(name);
            _genreChips.Children.Add(chip);
        }

        var comment = BoxText(_boxes[MusicTagField.Comment]).Length;
        _commentCount.Text = comment > 0 ? comment.ToString(CultureInfo.CurrentCulture) : string.Empty;
    }

    /// <summary>
    /// A box changed: its text goes to every chosen song; back at what the form showed, the songs keep what they had
    /// (so a mixed field typed into and emptied again changes nothing).
    /// </summary>
    private void OnFieldEdited(MusicTagField field)
    {
        if (_editing || !_loaded.TryGetValue(field, out var loaded))
        {
            return;
        }
        var raw = BoxText(_boxes[field]);
        if (MusicTagChange.IsNumber(field) && _boxes[field] is TextBox number && raw.Any(c => !char.IsAsciiDigit(c)))
        {
            number.Text = new string([.. raw.Where(char.IsAsciiDigit)]);
            return; // the text change comes back here
        }
        var text = raw.Trim();
        var chosen = Chosen;
        foreach (var row in chosen)
        {
            if (text == loaded.Trim())
            {
                if (_formBase.TryGetValue(row, out var before) && before.TryGetValue(field, out var kept))
                {
                    row.Pending[field] = kept;
                }
                else
                {
                    row.Pending.Remove(field);
                }
            }
            else
            {
                row.Pending[field] = text;
            }
            row.Draw();
        }
        ShowMarks(chosen);
        Refresh();
    }

    /// <summary>A field's text in the form (tests).</summary>
    public string FieldText(MusicTagField field) => BoxText(_boxes[field]);

    /// <summary>A field's placeholder in the form (<see cref="MixedText"/> or the field's own; tests).</summary>
    public string FieldPlaceholder(MusicTagField field) =>
        (_boxes[field] switch { AutoCompleteBox a => a.PlaceholderText, TextBox t => t.PlaceholderText, _ => null }) ?? string.Empty;

    /// <summary>Whether a field is marked as changed (tests).</summary>
    public bool FieldChanged(MusicTagField field) => ((ValueTuple<Border, Ellipse>)_fieldViews[field].Tag!).Item2.IsVisible;

    /// <summary>Types into a field (tests).</summary>
    public void SetField(MusicTagField field, string text)
    {
        _editing = true;
        SetBox(_boxes[field], text, FieldPlaceholder(field));
        _editing = false;
        OnFieldEdited(field);
    }

    /// <summary>The genre chips' names (tests).</summary>
    public IReadOnlyList<string> GenreChips => [.. _genreChips.Children.OfType<ToggleButton>().Select(c => c.Content as string ?? string.Empty)];

    /// <summary>A genre chip: the genre of every chosen song.</summary>
    public void SetGenre(string genre) => SetForChosen(MusicTagField.Genre, _ => genre);

    /// <summary>Swap: the title and the artist of every chosen song change places.</summary>
    public void SwapTitleAndArtist()
    {
        foreach (var row in Chosen)
        {
            var (title, artist) = (row.Text(MusicTagField.Title), row.Text(MusicTagField.Artist));
            row.Pending[MusicTagField.Title] = artist;
            row.Pending[MusicTagField.Artist] = title;
            row.Draw();
        }
        LoadForm();
        Refresh();
    }

    /// <summary>Artist (by the album artist): every chosen song's album artist becomes its artist.</summary>
    public void UseArtistAsAlbumArtist() => SetForChosen(MusicTagField.AlbumArtist, r => r.Text(MusicTagField.Artist));

    private void SetForChosen(MusicTagField field, Func<Row, string> value)
    {
        foreach (var row in Chosen)
        {
            row.Pending[field] = value(row);
            row.Draw();
        }
        LoadForm();
        Refresh();
    }

    // ---------------------------------------------------------------- the cover

    private readonly Ellipse _coverChanged = Dot(6);

    private Control CoverField()
    {
        _dropDashes[!Shape.StrokeProperty] = new DynamicResourceExtension("NcLineStrongBrush");
        _dropFrame[!Border.BackgroundProperty] = new DynamicResourceExtension("NcFieldBrush");
        _dropFrame.Child = _cover;
        _drop.Children.AddRange([_dropFrame, _dropDashes, _dropIcon]);
        _dropIcon.HorizontalAlignment = HorizontalAlignment.Center;
        ToolTip.SetTip(_drop, L.T("Set cover from a picture file"));
        Avalonia.Automation.AutomationProperties.SetName(_drop, L.T("Set cover from a picture file"));
        _drop.PointerEntered += (_, _) => _drop.Classes.Add("over");
        _drop.PointerExited += (_, _) => _drop.Classes.Remove("over");
        _drop.PointerReleased += async (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                await SetCoverFromFileAsync();
            }
        };
        DragDrop.SetAllowDrop(_drop, true);
        _drop.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = PictureOf(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
            _drop.Classes.Set("over", e.DragEffects != DragDropEffects.None);
        });
        _drop.AddHandler(DragDrop.DragLeaveEvent, (_, _) => _drop.Classes.Remove("over"));
        _drop.AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            _drop.Classes.Remove("over");
            if (PictureOf(e) is { } path)
            {
                await SetCoverFromPathAsync(path);
            }
        });

        var choose = Nc.Button("Choose picture…", "sm");
        choose.Click += async (_, _) => await SetCoverFromFileAsync();
        _coverRemove.Click += (_, _) => RemoveCover();
        _coverSaveAs.Click += async (_, _) => await SaveCoverAsAsync();
        var actions = new WrapPanel { Children = { choose, _coverRemove, _coverSaveAs } };
        foreach (var button in actions.Children)
        {
            button.Margin = new Thickness(0, 0, 6, 6);
        }
        _coverTitle.Classes.Add("noloc");
        var meta = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center, Children = { _coverTitle, _coverNote, actions } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14 };
        Grid.SetColumn(meta, 1);
        grid.Children.AddRange([_drop, meta]);

        var head = new StackPanel { Orientation = Orientation.Horizontal };
        _coverChanged.Margin = new Thickness(6, 0, 0, 3);
        _coverChanged.VerticalAlignment = VerticalAlignment.Bottom;
        _coverChanged.IsVisible = false;
        head.Children.AddRange([new TextBlock { Text = "Cover", Classes = { "nc-label" } }, _coverChanged]);
        return new StackPanel { Spacing = 6, Children = { head, grid } };
    }

    /// <summary>The picture file being dragged over the cover (null: none).</summary>
    private static string? PictureOf(DragEventArgs e) =>
        (e.DataTransfer.TryGetFiles() ?? []).Select(f => f.TryGetLocalPath()).OfType<string>()
            .FirstOrDefault(p => System.IO.Path.GetExtension(p).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp");

    private void ShowCover(List<Row> chosen)
    {
        var covers = chosen.Select(r => r.Cover).ToList();
        var same = covers.Count > 0 && covers.All(c => SameCover(c, covers[0]));
        var cover = same ? covers[0] : null;
        (_cover.Source as IDisposable)?.Dispose();
        _cover.Source = Decode(cover, 240);
        var hasImage = _cover.Source is not null;
        _dropDashes.IsVisible = !hasImage;
        _dropIcon.IsVisible = !hasImage;
        _dropFrame.BorderThickness = new Thickness(hasImage ? 1 : 0);
        _dropFrame[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcLineBrush");
        _coverTitle.Text = chosen.Count == 0 ? string.Empty
            : !same ? L.T("Different covers")
            : cover is null ? L.T("No cover")
            : L.T("Cover set");
        _coverNote.Text = chosen.Count == 0 ? string.Empty
            : !same ? L.T("A new picture replaces the cover on all selected songs.")
            : cover is null ? L.T("Drop a picture here or choose a file. JPG or PNG, square works best.")
            : $"{cover.MimeType} · {Core.Formatting.SizeFormatter.Human(cover.Data.LongLength)} · " + L.T("Drop another picture to replace it.");
        _coverRemove.IsVisible = chosen.Any(r => r.Cover is not null);
        _coverSaveAs.IsVisible = cover is not null;
        _drop.IsEnabled = chosen.Count > 0;
    }

    private static bool SameCover(MusicPicture? a, MusicPicture? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.Data.AsSpan().SequenceEqual(b.Data));

    /// <summary>What the cover box says (tests).</summary>
    public string CoverNote => _coverTitle.Text ?? string.Empty;

    /// <summary>Choose picture...: the picture becomes the front cover of every chosen song.</summary>
    public async Task SetCoverFromFileAsync()
    {
        string? path;
        if (PickPictureOverride is { } pick)
        {
            path = await pick();
        }
        else
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("Choose a picture for the cover"),
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(L.T("Pictures")) { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.gif", "*.bmp", "*.webp"] }],
            });
            path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        }
        if (path is not null)
        {
            await SetCoverFromPathAsync(path);
        }
    }

    /// <summary>A picture file (chosen or dropped) as the cover of every chosen song.</summary>
    public async Task SetCoverFromPathAsync(string path)
    {
        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowProblem(ex.Message);
            return;
        }
        var cover = MusicPicture.Cover(data, path);
        foreach (var row in Chosen)
        {
            row.PendingPictures = [cover];
            row.Draw();
        }
        LoadForm();
        Refresh();
    }

    /// <summary>Remove: the chosen songs lose their pictures.</summary>
    public void RemoveCover()
    {
        foreach (var row in Chosen)
        {
            row.PendingPictures = [];
            row.Draw();
        }
        LoadForm();
        Refresh();
    }

    /// <summary>Save as...: the cover shown written into a picture file.</summary>
    public async Task SaveCoverAsAsync()
    {
        var chosen = Chosen;
        if (chosen.Count == 0 || chosen[0].Cover is not { } cover)
        {
            return;
        }
        var suggested = System.IO.Path.GetFileNameWithoutExtension(chosen[0].Entry.Name) + "." + cover.Extension;
        string? path;
        if (PickSavePathOverride is { } pick)
        {
            path = await pick(suggested);
        }
        else
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = L.T("Save the cover as"), SuggestedFileName = suggested });
            path = file?.TryGetLocalPath();
        }
        if (path is null)
        {
            return;
        }
        try
        {
            await File.WriteAllBytesAsync(path, cover.Data);
            Toast(L.T("The cover was saved as {0}.").Replace("{0}", System.IO.Path.GetFileName(path), StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowProblem(ex.Message);
        }
    }

    // ---------------------------------------------------------------- the helpers

    /// <summary>Number the tracks: 1, 2, 3 ... in the list's order, the track count set to how many there are.</summary>
    public void NumberTracks()
    {
        var rows = HelperRows();
        for (var i = 0; i < rows.Count; i++)
        {
            rows[i].Pending[MusicTagField.Track] = (i + 1).ToString(CultureInfo.InvariantCulture);
            rows[i].Pending[MusicTagField.TrackCount] = rows.Count.ToString(CultureInfo.InvariantCulture);
            rows[i].Draw();
        }
        LoadForm();
        Refresh();
        Toast(Count("1 track was numbered.", "{0} tracks were numbered.", rows.Count));
    }

    /// <summary>Title case: the title, artist, album and album artist of the songs with every word capitalized.</summary>
    public void TitleCase()
    {
        var rows = HelperRows();
        foreach (var row in rows)
        {
            foreach (var field in new[] { MusicTagField.Title, MusicTagField.Artist, MusicTagField.Album, MusicTagField.AlbumArtist })
            {
                var text = row.Text(field);
                var cased = MusicTagHelpers.TitleCase(text);
                if (cased != text)
                {
                    row.Pending[field] = cased;
                }
            }
            row.Draw();
        }
        LoadForm();
        Refresh();
        Toast(Count("Title case was applied to 1 song.", "Title case was applied to {0} songs.", rows.Count));
    }

    private void BuildFillPanel()
    {
        _fillPanel.HorizontalAlignment = HorizontalAlignment.Left;
        _fillPanel.VerticalAlignment = VerticalAlignment.Top;
        _fillPanel.Margin = new Thickness(16, -40, 16, 0);
        _fillPanel.Width = 460;
        var tokens = new WrapPanel();
        foreach (var token in new[] { "[Track]", "[Artist]", "[Title]", "[Album]", "[Year]", "[Disc]" })
        {
            var chip = new Button { Content = token, Classes = { "nc-token", "noloc" }, Margin = new Thickness(0, 0, 5, 5) };
            chip.Click += (_, _) => InsertToken(token);
            tokens.Children.Add(chip);
        }
        var preview = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8),
            Child = new ScrollViewer { Content = _fillPreview, MaxHeight = 150, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
        };
        preview[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface2Brush");
        var cancel = Nc.Button("Cancel", "ghost sm");
        cancel.Click += (_, _) => HideFillFromName();
        _fillApply.Click += (_, _) => ApplyFillFromName();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _fillApply } };
        var content = new StackPanel { Spacing = 8 };
        content.Children.AddRange([
            new TextBlock { Text = "Fill tags from the file name", FontWeight = FontWeight.SemiBold, FontSize = 13 },
            Nc.Text("Describe how your file names are built. Click a placeholder to insert it.", "nc-hint"),
            Nc.Combo(_pattern, null),
            tokens,
            preview,
            buttons,
        ]);
        _fillPanel.Child = content;
        _pattern.TextChanged += (_, _) => UpdateFillPreview();
        _pattern.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                if (_fillApply.IsEnabled)
                {
                    ApplyFillFromName();
                }
            }
        };
    }

    private void InsertToken(string token)
    {
        var text = _pattern.Text ?? string.Empty;
        var start = Math.Clamp(Math.Min(_pattern.SelectionStart, _pattern.SelectionEnd), 0, text.Length);
        var end = Math.Clamp(Math.Max(_pattern.SelectionStart, _pattern.SelectionEnd), 0, text.Length);
        _pattern.Text = text[..start] + token + text[end..];
        _pattern.CaretIndex = start + token.Length;
        _pattern.Focus();
    }

    /// <summary>Fill from the file name...: the pattern with a preview of what each song gets, over the list.</summary>
    public void ShowFillFromName()
    {
        _fillPanel.IsVisible = true;
        _fillButton.Classes.Add("on");
        UpdateFillPreview();
        _pattern.Focus();
        _pattern.SelectAll();
    }

    private void HideFillFromName()
    {
        _fillPanel.IsVisible = false;
        _fillButton.Classes.Remove("on");
    }

    /// <summary>The fill panel is open (tests).</summary>
    public bool FillShown => _fillPanel.IsVisible;

    /// <summary>Sets the pattern of Fill from the file name (tests).</summary>
    public void SetPattern(string pattern)
    {
        _pattern.Text = pattern;
        UpdateFillPreview();
    }

    /// <summary>The preview's lines (tests).</summary>
    public IReadOnlyList<string> FillPreview => [.. _fillPreview.Children.OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private List<(Row Row, IReadOnlyDictionary<MusicTagField, string>? Fields)> FillPlan()
    {
        var regex = MusicTagHelpers.PatternRegex(_pattern.Text ?? string.Empty);
        return [.. HelperRows().Select(r => (r, regex is null ? null : MusicTagHelpers.FromFileName(regex, r.Entry.Name)))];
    }

    private void UpdateFillPreview()
    {
        _fillPreview.Children.Clear();
        if (MusicTagHelpers.PatternRegex(_pattern.Text ?? string.Empty) is null)
        {
            _fillPreview.Children.Add(new TextBlock { Text = L.T("The pattern needs at least one placeholder, each known and used once."), Classes = { "nc-hint", "bad" } });
            _fillApply.IsEnabled = false;
            return;
        }
        var plan = FillPlan();
        foreach (var (row, fields) in plan)
        {
            var text = fields is null
                ? row.Entry.Name + "  →  " + L.T("does not match")
                : row.Entry.Name + "  →  " + string.Join(" · ", fields.Select(f => L.T(Label(f.Key)) + ": " + f.Value));
            _fillPreview.Children.Add(new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = fields is null ? 0.55 : 1, Classes = { "noloc" } });
        }
        _fillApply.IsEnabled = plan.Any(p => p.Fields is not null);
    }

    private static string Label(MusicTagField field) => field switch
    {
        MusicTagField.AlbumArtist => "Album artist",
        MusicTagField.TrackCount => "Track count",
        _ => field.ToString(),
    };

    /// <summary>Apply: the fields the pattern finds in each name go to its song (names that do not match are left).</summary>
    public void ApplyFillFromName()
    {
        var plan = FillPlan();
        var filled = 0;
        foreach (var (row, fields) in plan)
        {
            if (fields is null)
            {
                continue;
            }
            foreach (var (field, value) in fields)
            {
                row.Pending[field] = value;
            }
            row.Draw();
            filled++;
        }
        HideFillFromName();
        LoadForm();
        Refresh();
        Toast(filled == 0 ? L.T("No file names matched the pattern.") : Count("1 song was filled from its name.", "{0} songs were filled from their names.", filled));
    }

    // ---------------------------------------------------------------- the footer, saving

    private void Refresh()
    {
        var problem = _rows.Select(r => r.Change().Problem()).FirstOrDefault(p => p is not null);
        var changed = _rows.Count(r => r.HasChanges);
        _save.IsEnabled = problem is null && changed > 0;
        _revert.IsVisible = changed > 0;
        _dirtyText.Text = Count("Unsaved changes in 1 song", "Unsaved changes in {0} songs", changed);
        if (problem is not null)
        {
            ShowProblem(L.T(problem));
        }
        else
        {
            _problem.IsVisible = false;
            _noteDirty.IsVisible = changed > 0;
            _noteInfo.IsVisible = changed == 0;
        }
    }

    private void ShowProblem(string text)
    {
        _problem.Text = text;
        _problem.IsVisible = true;
        _noteDirty.IsVisible = false;
        _noteInfo.IsVisible = false;
    }

    /// <summary>The footer's note: the problem, the unsaved changes, or nothing (tests).</summary>
    public string StatusText => _problem.IsVisible ? _problem.Text ?? string.Empty : _noteDirty.IsVisible ? _dirtyText.Text ?? string.Empty : string.Empty;

    /// <summary>The last toast's text (tests).</summary>
    public string ToastText => _toastText.Text ?? string.Empty;

    private void Toast(string text)
    {
        _toastText.Text = text;
        _toast.Opacity = 1;
        _toastTimer?.Dispose();
        _toastTimer = DispatcherTimer.RunOnce(() => _toast.Opacity = 0, TimeSpan.FromMilliseconds(2200));
    }

    /// <summary>Revert: every change not saved yet thrown away.</summary>
    public void Revert()
    {
        foreach (var row in _rows)
        {
            row.Pending.Clear();
            row.PendingPictures = null;
            row.Draw();
        }
        LoadForm();
        Refresh();
        Toast(L.T("The changes were reverted."));
    }

    /// <summary>Save: the changed songs written as one job; then their tags read again.</summary>
    public async Task SaveAsync()
    {
        var edits = _rows.Where(r => r.HasChanges).Select(r => new MusicTagEdit(r.Entry.Path, r.Change())).ToList();
        if (edits.Count == 0 || !_save.IsEnabled)
        {
            return;
        }
        _save.IsEnabled = false;
        var job = await _request.Save(edits);
        var written = job.Done.Select(d => d.Path).ToHashSet();
        foreach (var row in _rows.Where(r => written.Contains(r.Entry.Path)))
        {
            row.Pending.Clear();
            row.PendingPictures = null;
            row.Values = await _request.Read(row.Entry.Path, CancellationToken.None);
            row.Failed = row.Values is null;
            row.Draw();
        }
        LoadForm();
        Refresh();
        if (job.Errors.Count == 0)
        {
            Toast(Count("The tags of 1 song were saved.", "The tags of {0} songs were saved.", written.Count));
        }
    }

    private void AskClose()
    {
        if (HasChanges && !_closeAsked)
        {
            _closeAsked = true;
            ShowProblem(L.T("Changes are not saved: Close again to leave them."));
            return;
        }
        Close();
    }

    private static string Count(string one, string many, int count) =>
#pragma warning disable CA1863 // one translated pattern per call
        count == 1 ? L.T(one) : string.Format(CultureInfo.CurrentCulture, L.T(many), count);
#pragma warning restore CA1863
}
