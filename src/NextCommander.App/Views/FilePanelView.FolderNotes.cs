using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using NextCommander.App.Services.Design;
using NextCommander.App.ViewModels;
using NextCommander.App.Views.Lister;
using NextCommander.Core.Text;

namespace NextCommander.App.Views;

/// <summary>
/// The folder note strip (<see cref="PanelViewModel.FolderNote"/>): under the file list, above the status line (and
/// above the path row of the macOS look), a title line with the note's name, a fold button and Edit, then the note:
/// Markdown rendered as the Lister renders it (<see cref="DocumentPreview"/>, the theme's light / dark colors), other
/// notes as monospace text. Folded or not and the height (dragged at the strip's top edge) are shared by every panel
/// (<see cref="Core.Config.AppSettings.FolderNotesFolded"/>, <see cref="Core.Config.AppSettings.FolderNotesHeight"/>).
/// Links open through <see cref="MainWindowViewModel.OpenFolderNoteLinkAsync"/>; pictures only from a local folder.
/// </summary>
public partial class FilePanelView
{
    /// <summary>The smallest height of the note's text, pixels.</summary>
    public const double FolderNoteMinHeight = 48;

    private static event Action? FolderNotesLayoutChanged;

    private Border? _noteStrip;
    private Border? _noteGrip;
    private Border? _noteBody;
    private TextBlock? _noteName;
    private TextBlock? _noteCut;
    private Button? _noteFold;
    private TheArtOfDev.HtmlRenderer.Avalonia.HtmlPanel? _noteHtml;
    private ScrollViewer? _noteTextHost;
    private SelectableTextBlock? _noteText;
    private FolderNote? _noteShown;
    private bool _noteShownDark;
    private (double Y, double Height)? _noteDrag;

    /// <summary>The strip (tests): shown while the folder has a note and the notes are on.</summary>
    public Border? FolderNoteStrip => _noteStrip;

    /// <summary>The page the strip renders a Markdown note as (tests); null for a plain text note.</summary>
    public string? FolderNoteHtml => _noteShown is { IsMarkdown: true } ? _noteHtml?.Text : null;

    /// <summary>The text a plain note shows (tests).</summary>
    public string? FolderNoteText => _noteShown is { IsMarkdown: false } ? _noteText?.Text : null;

    /// <summary>The fold button of the strip (tests).</summary>
    public Button? FolderNoteFoldButton => _noteFold;

    /// <summary>The note's text is shown (not folded).</summary>
    public bool FolderNoteOpen => _noteBody?.IsVisible == true;

    private void InitializeFolderNotes()
    {
        AttachedToVisualTree += (_, _) => FolderNotesLayoutChanged += OnFolderNotesLayoutChanged;
        DetachedFromVisualTree += (_, _) => FolderNotesLayoutChanged -= OnFolderNotesLayoutChanged;
        ActualThemeVariantChanged += (_, _) =>
        {
            if (_noteShown is { IsMarkdown: true } && _noteShownDark != IsDarkNote)
            {
                ShowNoteContent(_noteShown);
            }
        };
    }

    private void OnFolderNotesLayoutChanged() => ApplyFolderNoteLayout();

    private bool IsDarkNote => ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>Makes the strip (once), docked at the bottom above the status line.</summary>
    private void EnsureFolderNoteStrip()
    {
        if (_noteStrip is not null)
        {
            return;
        }
        _noteFold = new Button { Name = "FolderNoteFold", Focusable = false, Classes = { "pathbtn" }, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_noteFold, "Fold or unfold the folder note");
        _noteFold.Click += (_, _) =>
        {
            if (_vm is not { } panel)
            {
                return;
            }
            panel.Settings.FolderNotesFolded = !panel.Settings.FolderNotesFolded;
            FolderNotesLayoutChanged?.Invoke();
        };
        var edit = new Button { Name = "FolderNoteEdit", Focusable = false, Classes = { "pathbtn" }, Content = Nc.Icon(Nc.Icons.Pencil, 14, "NcMutedBrush"), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(edit, "Edit the folder note");
        edit.Click += async (_, _) =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            if (_vm is { } panel && MainViewModel is { } main)
            {
                await main.EditFolderNoteAsync(panel);
            }
        };
        _noteName = new TextBlock { Classes = { "noloc" }, FontWeight = FontWeight.SemiBold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _noteCut = new TextBlock { Text = "Only the first 256 KB is shown.", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0), IsVisible = false };
        var header = new DockPanel { Margin = new Thickness(4, 0, 4, 2) };
        DockPanel.SetDock(_noteFold, Dock.Left);
        DockPanel.SetDock(edit, Dock.Right);
        DockPanel.SetDock(_noteCut, Dock.Right);
        var icon = Nc.Icon(Nc.Icons.File, 14, "NcMutedBrush");
        icon.Margin = new Thickness(2, 0, 6, 0);
        DockPanel.SetDock(icon, Dock.Left);
        header.Children.Add(_noteFold);
        header.Children.Add(edit);
        header.Children.Add(_noteCut);
        header.Children.Add(icon);
        header.Children.Add(_noteName);
        DockPanel.SetDock(header, Dock.Top);

        _noteGrip = new Border { Height = 5, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeNorthSouth) };
        DockPanel.SetDock(_noteGrip, Dock.Top);
        _noteGrip.PointerPressed += (_, e) =>
        {
            if (_noteBody is { } body && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                _noteDrag = (e.GetPosition(this).Y, body.Height);
                e.Pointer.Capture(_noteGrip);
                e.Handled = true;
            }
        };
        _noteGrip.PointerMoved += (_, e) =>
        {
            if (_noteDrag is { } drag && _vm is { } panel)
            {
                panel.Settings.FolderNotesHeight = ClampNoteHeight(drag.Height - (e.GetPosition(this).Y - drag.Y));
                _noteBody!.Height = panel.Settings.FolderNotesHeight;
            }
        };
        _noteGrip.PointerReleased += (_, e) =>
        {
            if (_noteDrag is not null)
            {
                _noteDrag = null;
                e.Pointer.Capture(null);
                FolderNotesLayoutChanged?.Invoke();
            }
        };
        _noteGrip.PointerCaptureLost += (_, _) => _noteDrag = null;

        _noteBody = new Border { ClipToBounds = true };
        var content = new DockPanel();
        content.Children.Add(_noteGrip);
        content.Children.Add(header);
        content.Children.Add(_noteBody);
        _noteStrip = new Border
        {
            Name = "FolderNoteStrip",
            BorderThickness = new Thickness(0, 1, 0, 0),
            [!Border.BorderBrushProperty] = Resource("NcMwStrokeBrush"),
            Child = content,
            IsVisible = false,
        };
        DockPanel.SetDock(_noteStrip, Dock.Bottom);
        var children = FrameContent.Children;
        // above the status line, and above the path row while the macOS look keeps it at the bottom (ApplyMacLook puts
        // the path row right after the status line, so before the strip, when it moves there later)
        children.Insert(children.IndexOf(_pathRowAtBottom == true ? PathRow : StatusRow) + 1, _noteStrip);
    }

    private double ClampNoteHeight(double height)
    {
        var most = Bounds.Height > 0 ? Math.Max(FolderNoteMinHeight, Bounds.Height * 0.75) : double.MaxValue;
        return Math.Clamp(double.IsFinite(height) ? height : 160, FolderNoteMinHeight, most);
    }

    /// <summary>Shows the panel's note (or hides the strip): after a new note, the setting, another tab.</summary>
    private void UpdateFolderNote()
    {
        var note = _vm is { ShowFolderNote: true } panel ? panel.FolderNote : null;
        if (note is null)
        {
            if (_noteStrip is not null)
            {
                _noteStrip.IsVisible = false;
            }
            _noteShown = null;
            if (_noteHtml is not null)
            {
                _noteHtml.Text = string.Empty;
            }
            if (_noteText is not null)
            {
                _noteText.Text = string.Empty;
            }
            return;
        }
        EnsureFolderNoteStrip();
        _noteName!.Text = note.Entry.Name;
        _noteCut!.IsVisible = note.Truncated;
        if (!ReferenceEquals(note, _noteShown))
        {
            ShowNoteContent(note);
        }
        ApplyFolderNoteLayout();
        _noteStrip!.IsVisible = true;
    }

    private void ApplyFolderNoteLayout()
    {
        if (_noteStrip is null || _vm is not { } panel)
        {
            return;
        }
        var folded = panel.Settings.FolderNotesFolded;
        _noteBody!.IsVisible = !folded;
        _noteGrip!.IsVisible = !folded;
        _noteBody.Height = ClampNoteHeight(panel.Settings.FolderNotesHeight);
        _noteFold!.Content = Nc.Icon(folded ? Nc.Icons.ChevronRight : Nc.Icons.ChevronDown, 14, "NcMutedBrush", 1.6);
    }

    private void ShowNoteContent(FolderNote note)
    {
        _noteShown = note;
        _noteShownDark = IsDarkNote;
        if (note.IsMarkdown)
        {
            EnsureNoteHtml();
            _noteHtml!.Text = NotePage(note.Text, _noteShownDark);
            _noteBody!.Child = _noteHtml;
        }
        else
        {
            EnsureNoteText();
            _noteText!.Text = note.Text;
            _noteBody!.Child = _noteTextHost;
        }
    }

    /// <summary>The Lister's Markdown page with the strip's own margins and no page color (the panel's shows through).</summary>
    internal static string NotePage(string markdown, bool dark)
    {
        var page = DocumentPreview.Build("md", markdown, dark);
        var end = page.IndexOf("</style>", StringComparison.Ordinal);
        return end < 0 ? page : page.Insert(end, " body { background-color: transparent; margin: 4px 12px 8px 12px; }");
    }

    private void EnsureNoteHtml()
    {
        if (_noteHtml is not null)
        {
            return;
        }
        _noteHtml = new TheArtOfDev.HtmlRenderer.Avalonia.HtmlPanel { Focusable = false, Background = Brushes.Transparent };
        _noteHtml.LinkClicked += (_, e) =>
        {
            var link = e.Event.Link;
            if (link.StartsWith('#'))
            {
                return; // in-page anchors: the panel scrolls itself
            }
            e.Event.Handled = true;
            if (_vm is { } panel && MainViewModel is { } main)
            {
                Activated?.Invoke(this, EventArgs.Empty);
                _ = main.OpenFolderNoteLinkAsync(panel, link);
            }
        };
        _noteHtml.ImageLoad += (_, e) =>
        {
            var src = e.Event.Src;
            if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            // privacy: no remote pictures; relative ones only from a local folder
            e.Event.Handled = true;
            if (_noteShown is { Folder.IsLocal: true } note && !Uri.TryCreate(src, UriKind.Absolute, out Uri? _)
                && MainWindowViewModel.ResolveNoteLink(note.Folder, src) is { IsLocal: true } picture && File.Exists(picture.Path))
            {
                e.Event.Callback(picture.Path);
            }
        };
    }

    private void EnsureNoteText()
    {
        if (_noteText is not null)
        {
            return;
        }
        _noteText = new SelectableTextBlock
        {
            Classes = { "noloc" },
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, monospace"),
            FontSize = 12,
            Margin = new Thickness(12, 4, 12, 8),
            TextWrapping = TextWrapping.Wrap, // long lines wrap in the panel's width (20 December 2026: they scrolled sideways)
        };
        _noteTextHost = new ScrollViewer
        {
            Content = _noteText,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
    }
}
