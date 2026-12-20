using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using NextCommander.App.Views.Dialogs;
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
/// Tools > Edit music tags... (user's request, 20 December 2026): the songs on the left (name, title, artist, album,
/// track), the form of the chosen ones on the right (title, artist, album, album artist, year, track, track count,
/// disc, genre, comment, the cover). With several songs chosen a field whose values differ shows "(different values)"
/// and stays as it is unless something is typed into it. The helpers (number the tracks, fill from the file name with
/// a pattern and a preview, title case) work on the chosen songs, or on every song while one is chosen. Changes are
/// kept until Save, which writes them through the job queue.
/// </summary>
public sealed class MusicTagsWindow : Window
{
    private static readonly MusicTagField[] s_fields =
    [
        MusicTagField.Title, MusicTagField.Artist, MusicTagField.Album, MusicTagField.AlbumArtist, MusicTagField.Year,
        MusicTagField.Track, MusicTagField.TrackCount, MusicTagField.Disc, MusicTagField.Genre, MusicTagField.Comment,
    ];

    private readonly MusicTagsRequest _request;
    private readonly List<Row> _rows;
    private readonly ListBox _list = new() { SelectionMode = SelectionMode.Multiple, Background = Brushes.Transparent };
    private readonly Dictionary<MusicTagField, Control> _boxes = [];
    private readonly Dictionary<MusicTagField, string> _loaded = [];
    private readonly Dictionary<Row, Dictionary<MusicTagField, string>> _formBase = [];
    private readonly Image _cover = new() { Width = 120, Height = 120, Stretch = Stretch.Uniform };
    private readonly TextBlock _coverNote = new() { FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _coverSaveAs = new() { Content = "Save as..." };
    private readonly Button _coverRemove = new() { Content = "Remove" };
    private readonly Border _fillPanel = new() { IsVisible = false, Padding = new Thickness(12), CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBox _pattern = new() { Text = "[Track] - [Artist] - [Title]", Classes = { "noloc" } };
    private readonly StackPanel _fillPreview = new() { Spacing = 2 };
    private readonly Button _fillApply = new() { Content = "Apply" };
    private readonly TextBlock _status = new() { FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _save = new() { Content = "Save", IsDefault = true, Classes = { "dialog" } };
    private bool _closeAsked;

    /// <summary>Tests: the picture file chosen for the cover instead of the file dialog (null: cancelled).</summary>
    internal static Func<Task<string?>>? PickPictureOverride { get; set; }

    /// <summary>Tests: where the cover is saved instead of the file dialog (the suggested name in; null: cancelled).</summary>
    internal static Func<string, Task<string?>>? PickSavePathOverride { get; set; }

    public MusicTagsWindow(MusicTagsRequest request)
    {
        _request = request;
        _rows = [.. request.Songs.Select(s => new Row(s))];
        Title = "Edit music tags";
        Width = 1040;
        Height = 680;
        MinWidth = 760;
        MinHeight = 480;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var header = DialogLook.Header("FmAudioIcon", "Edit music tags", _rows.Count == 1 ? "1 song" : string.Format(CultureInfo.InvariantCulture, "{0} songs", _rows.Count)); // English: the text hook translates it

        // ---- the songs
        var columns = new Grid { ColumnDefinitions = RowColumns(), Margin = new Thickness(14, 8, 14, 4), Opacity = 0.6 };
        foreach (var (text, column) in new[] { ("Name", 0), ("Title", 1), ("Artist", 2), ("Album", 3), ("Track", 4) })
        {
            var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold };
            Grid.SetColumn(label, column);
            columns.Children.Add(label);
        }
        foreach (var row in _rows)
        {
            _list.Items.Add(row.View);
        }
        _list.SelectionChanged += (_, _) => LoadForm();
        var helpers = new WrapPanel { Margin = new Thickness(12, 8) };
        helpers.Children.AddRange([
            HelperButton("Number the tracks", NumberTracks),
            HelperButton("Fill from the file name...", ShowFillFromName),
            HelperButton("Title case", TitleCase),
        ]);
        BuildFillPanel();
        var left = new DockPanel();
        DockPanel.SetDock(columns, Dock.Top);
        var bottom = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        bottom.Children.AddRange([helpers, _fillPanelHost]);
        DockPanel.SetDock(bottom, Dock.Bottom);
        left.Children.AddRange([columns, bottom, _list]);
        var leftBorder = new Border { Child = left, BorderThickness = new Thickness(0, 0, 1, 0) };
        leftBorder[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");

        // ---- the form
        var form = new StackPanel { Margin = new Thickness(20, 16) };
        form.Children.AddRange([
            DialogLook.Field("Title", Box(MusicTagField.Title)),
            DialogLook.Field("Artist", Box(MusicTagField.Artist)),
            DialogLook.Field("Album", Box(MusicTagField.Album)),
            DialogLook.Field("Album artist", Box(MusicTagField.AlbumArtist)),
            Numbers(),
            DialogLook.Field("Genre", Box(MusicTagField.Genre)),
            DialogLook.Field("Comment", Box(MusicTagField.Comment)),
            DialogLook.Field("Cover", CoverRow(), last: true),
        ]);
        var formHost = new Border { Child = new ScrollViewer { Content = form, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        formHost[!Border.BackgroundProperty] = new DynamicResourceExtension("FmPanelHeaderBrush");

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("1.5*,*") };
        Grid.SetColumn(formHost, 1);
        body.Children.AddRange([leftBorder, formHost]);

        var close = new Button { Content = "Close", IsCancel = true, Classes = { "dialog" } };
        close.Click += (_, _) => AskClose();
        _save.Click += async (_, _) => await SaveAsync();
        var footer = DialogLook.Footer("Changes are kept until Save; Ctrl+Z in the main window writes the old tags back.", close, _save);
        var statusRow = new Border { Child = _status, Padding = new Thickness(20, 6, 20, 0) };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(statusRow, Dock.Bottom);
        root.Children.AddRange([header, footer, statusRow, body]);
        Content = root;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.S && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
            {
                e.Handled = true;
                _ = SaveAsync();
            }
        };
        LoadForm();
        Loading = ReadAllAsync();
    }

    /// <summary>The songs' tags being read (tests wait for it).</summary>
    public Task Loading { get; private set; }

    /// <summary>Some song has a change not saved yet.</summary>
    public bool HasChanges => _rows.Any(r => r.HasChanges);

    // ---------------------------------------------------------------- the songs

    private static ColumnDefinitions RowColumns() => new("2*,2*,1.5*,1.5*,46");

    /// <summary>A song of the list: its tags as read, the changes not saved yet, the row drawn.</summary>
    private sealed class Row
    {
        private readonly TextBlock[] _cells;

        public Row(VfsEntry entry)
        {
            Entry = entry;
            var grid = new Grid { ColumnDefinitions = RowColumns() };
            _cells = new TextBlock[5];
            for (var i = 0; i < _cells.Length; i++)
            {
                _cells[i] = new TextBlock
                {
                    TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0), Classes = { "noloc" },
                    Opacity = i == 0 ? 1 : 0.85, VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(_cells[i], i);
                grid.Children.Add(_cells[i]);
            }
            _cells[0].Text = entry.Name;
            View = new ContentControl { Content = grid, Tag = this };
        }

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
            _cells[1].Text = Failed ? L.T("(cannot be read)") : Values is null ? "…" : Text(MusicTagField.Title);
            _cells[2].Text = Text(MusicTagField.Artist);
            _cells[3].Text = Text(MusicTagField.Album);
            _cells[4].Text = Text(MusicTagField.Track);
            _cells[0].FontWeight = HasChanges ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    /// <summary>The tags of every song, four at a time.</summary>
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
            if (_rows.Count == 1)
            {
                _list.SelectedIndex = 0;
            }
            else
            {
                _list.SelectAll();
            }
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

    // ---------------------------------------------------------------- the form

    private Control Box(MusicTagField field)
    {
        Control box = field switch
        {
            MusicTagField.Genre => new AutoCompleteBox
            {
                ItemsSource = MusicTagWriter.CommonGenres, MinimumPrefixLength = 0, FilterMode = AutoCompleteFilterMode.StartsWith, Classes = { "noloc" },
            },
            MusicTagField.Comment => new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, Classes = { "noloc" } },
            _ => new TextBox { Classes = { "noloc" } },
        };
        if (box is AutoCompleteBox genre)
        {
            genre.TextChanged += (_, _) => OnFieldEdited(field);
        }
        else if (box is TextBox text)
        {
            text.TextChanged += (_, _) => OnFieldEdited(field);
        }
        _boxes[field] = box;
        return box;
    }

    private Control Numbers()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*,12,*,12,*") };
        var parts = new[] { ("Year", MusicTagField.Year), ("Track", MusicTagField.Track), ("Track count", MusicTagField.TrackCount), ("Disc", MusicTagField.Disc) };
        for (var i = 0; i < parts.Length; i++)
        {
            var field = DialogLook.Field(parts[i].Item1, Box(parts[i].Item2));
            Grid.SetColumn(field, i * 2);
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

    /// <summary>Shows the chosen songs' values; a field whose values differ shows "(different values)" and an empty box.</summary>
    private void LoadForm()
    {
        var chosen = Chosen;
        _formBase.Clear();
        foreach (var row in chosen)
        {
            _formBase[row] = new Dictionary<MusicTagField, string>(row.Pending);
        }
        foreach (var field in s_fields)
        {
            var values = chosen.Select(r => r.Text(field)).Distinct(StringComparer.Ordinal).ToList();
            var mixed = values.Count > 1;
            var text = values.Count == 1 ? values[0] : string.Empty;
            _loaded[field] = text;
            SetBox(_boxes[field], text, mixed ? L.T("(different values)") : string.Empty);
            _boxes[field].IsEnabled = chosen.Count > 0;
        }
        ShowCover(chosen);
        _closeAsked = false;
    }

    /// <summary>
    /// A box changed: its text goes to every chosen song; back at what the form showed, the songs keep what they had
    /// (so a "(different values)" field typed into and emptied again changes nothing).
    /// </summary>
    private void OnFieldEdited(MusicTagField field)
    {
        if (!_loaded.TryGetValue(field, out var loaded))
        {
            return;
        }
        var text = BoxText(_boxes[field]).Trim();
        foreach (var row in Chosen)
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
        Refresh();
    }

    /// <summary>A field's text in the form (tests).</summary>
    public string FieldText(MusicTagField field) => BoxText(_boxes[field]);

    /// <summary>A field's placeholder in the form ("(different values)" or nothing; tests).</summary>
    public string FieldPlaceholder(MusicTagField field) =>
        (_boxes[field] switch { AutoCompleteBox a => a.PlaceholderText, TextBox t => t.PlaceholderText, _ => null }) ?? string.Empty;

    /// <summary>Types into a field (tests).</summary>
    public void SetField(MusicTagField field, string text)
    {
        SetBox(_boxes[field], text, FieldPlaceholder(field));
        OnFieldEdited(field);
    }

    // ---------------------------------------------------------------- the cover

    private Control CoverRow()
    {
        var frame = new Border { Width = 124, Height = 124, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = _cover, ClipToBounds = true };
        frame[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        var set = new Button { Content = "Set from a picture file..." };
        set.Click += async (_, _) => await SetCoverFromFileAsync();
        _coverRemove.Click += (_, _) => RemoveCover();
        _coverSaveAs.Click += async (_, _) => await SaveCoverAsAsync();
        var buttons = new StackPanel { Spacing = 6, Margin = new Thickness(12, 0, 0, 0) };
        buttons.Children.AddRange([_coverNote, set, _coverRemove, _coverSaveAs]);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.AddRange([frame, buttons]);
        return row;
    }

    private void ShowCover(List<Row> chosen)
    {
        var covers = chosen.Select(r => r.Cover).ToList();
        var same = covers.Count > 0 && covers.All(c => SameCover(c, covers[0]));
        var cover = same ? covers[0] : null;
        (_cover.Source as IDisposable)?.Dispose();
        _cover.Source = null;
        if (cover is not null)
        {
            try
            {
                using var stream = new MemoryStream(cover.Data, writable: false);
                _cover.Source = Bitmap.DecodeToWidth(stream, 240);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException)
            {
                _cover.Source = null;
            }
        }
        _coverNote.Text = chosen.Count == 0 ? string.Empty
            : !same ? L.T("(different values)")
            : cover is null ? L.T("No cover")
            : $"{cover.MimeType} · {Core.Formatting.SizeFormatter.Human(cover.Data.LongLength)}";
        _coverRemove.IsEnabled = chosen.Any(r => r.Cover is not null);
        _coverSaveAs.IsEnabled = cover is not null;
    }

    private static bool SameCover(MusicPicture? a, MusicPicture? b) =>
        ReferenceEquals(a, b) || (a is not null && b is not null && a.Data.AsSpan().SequenceEqual(b.Data));

    /// <summary>What the cover box says (tests).</summary>
    public string CoverNote => _coverNote.Text ?? string.Empty;

    /// <summary>Set from a picture file...: the picture becomes the front cover of every chosen song.</summary>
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
        if (path is null)
        {
            return;
        }
        byte[] data;
        try
        {
            data = await File.ReadAllBytesAsync(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = ex.Message;
            return;
        }
        var cover = MusicPicture.Cover(data, path);
        foreach (var row in Chosen)
        {
            row.PendingPictures = [cover];
            row.Draw();
        }
        ShowCover(Chosen);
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
        ShowCover(Chosen);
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
        var suggested = Path.GetFileNameWithoutExtension(chosen[0].Entry.Name) + "." + cover.Extension;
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
            _status.Text = L.T("The cover was saved as {0}.").Replace("{0}", Path.GetFileName(path), StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = ex.Message;
        }
    }

    // ---------------------------------------------------------------- the helpers

    private static Button HelperButton(string text, Action click)
    {
        var button = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        button.Click += (_, _) => click();
        return button;
    }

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
    }

    /// <summary>Title case: the title, artist, album and album artist of the songs with every word capitalized.</summary>
    public void TitleCase()
    {
        foreach (var row in HelperRows())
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
    }

    private readonly Border _fillPanelHost = new() { Margin = new Thickness(12, 0) };

    private void BuildFillPanel()
    {
        _fillPanel[!Border.BackgroundProperty] = new DynamicResourceExtension("FmPanelHeaderBrush");
        var hint = DialogLook.Subtitle("Placeholders: [Track] [Artist] [Title] [Album] [Year] [Disc]; the rest of the pattern must match the name as it is.");
        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => _fillPanel.IsVisible = false;
        _fillApply.Click += (_, _) => ApplyFillFromName();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.AddRange([cancel, _fillApply]);
        var preview = new ScrollViewer { Content = _fillPreview, MaxHeight = 150, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var content = new StackPanel { Spacing = 8 };
        content.Children.AddRange([DialogLook.Field("Fill from the file name with the pattern", _pattern), hint, preview, buttons]);
        _fillPanel.Child = content;
        _fillPanelHost.Child = _fillPanel;
        _pattern.TextChanged += (_, _) => UpdateFillPreview();
    }

    /// <summary>Fill from the file name...: the pattern with a preview of what each song gets.</summary>
    public void ShowFillFromName()
    {
        _fillPanel.IsVisible = true;
        UpdateFillPreview();
        _pattern.Focus();
    }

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
            _fillPreview.Children.Add(new TextBlock { Text = L.T("The pattern needs at least one placeholder, each known and used once."), Foreground = Brushes.IndianRed, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            _fillApply.IsEnabled = false;
            return;
        }
        var plan = FillPlan();
        foreach (var (row, fields) in plan)
        {
            var text = fields is null
                ? row.Entry.Name + "  →  " + L.T("does not match")
                : row.Entry.Name + "  →  " + string.Join(" · ", fields.Select(f => L.T(Label(f.Key)) + ": " + f.Value));
            _fillPreview.Children.Add(new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = fields is null ? 0.5 : 0.9, Classes = { "noloc" } });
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
        _fillPanel.IsVisible = false;
        LoadForm();
        Refresh();
        _status.Text = Count("1 song was filled from its name.", "{0} songs were filled from their names.", filled);
    }

    // ---------------------------------------------------------------- saving

    private void Refresh()
    {
        var problem = _rows.Select(r => r.Change().Problem()).FirstOrDefault(p => p is not null);
        var changed = _rows.Count(r => r.HasChanges);
        _save.IsEnabled = problem is null && changed > 0;
        _status.Text = problem is not null ? L.T(problem)
            : changed > 0 ? Count("1 song has changes not saved yet.", "{0} songs have changes not saved yet.", changed)
            : string.Empty;
        if (problem is not null) { _status.Foreground = Brushes.IndianRed; } else { _status.ClearValue(TextBlock.ForegroundProperty); }
    }

    /// <summary>The status line (tests).</summary>
    public string StatusText => _status.Text ?? string.Empty;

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
            _status.Text = Count("The tags of 1 song were saved.", "The tags of {0} songs were saved.", written.Count);
        }
    }

    private void AskClose()
    {
        if (HasChanges && !_closeAsked)
        {
            _closeAsked = true;
            _status.Text = L.T("Changes are not saved: Close again to leave them.");
            return;
        }
        Close();
    }

    private static string Count(string one, string many, int count) =>
#pragma warning disable CA1863 // one translated pattern per call
        count == 1 ? L.T(one) : string.Format(CultureInfo.CurrentCulture, L.T(many), count);
#pragma warning restore CA1863
}
