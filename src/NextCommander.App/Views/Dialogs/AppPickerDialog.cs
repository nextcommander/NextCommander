using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Choosing a program on macOS (user's template, 3 December 2026): a search box, filters by where the applications live
/// (with their counts), Browse... for any other file at the top, the applications with their Finder icons, the typed
/// part of the name marked, and the keys at the bottom. ↑ / ↓ / PgUp / PgDn move, Enter chooses, Esc clears the search
/// and then closes. <see cref="Result"/>: the chosen bundle, <see cref="Browse"/> for the file dialog, null: cancelled.
/// </summary>
public sealed class AppPickerDialog : DialogWindow
{
    /// <summary>The result that asks for the system's file dialog.</summary>
    public const string Browse = "\u0001browse";

    /// <summary>The Finder icon of an application (tests give none: no AppKit there).</summary>
    public static Func<string, Bitmap?> IconOf { get; set; } = path => OperatingSystem.IsMacOS() ? Services.Icons.SystemFolderIcons.MacIcon(path) : null;

    private static readonly Dictionary<string, Bitmap?> s_icons = new(StringComparer.Ordinal);

    private enum Place { All, Applications, Utilities }

    private sealed record App(string Name, string Folder, string Path)
    {
        // Applications as Finder shows it: the installed ones and Apple's own (/System/Applications) together; there was a
        // System filter of its own, and FaceTime or Stocks were missing under Applications (user's request, 16 December 2026)
        public bool In(Place place) => place switch
        {
            Place.Applications => !IsUtilities,
            Place.Utilities => IsUtilities,
            _ => true,
        };

        private bool IsUtilities => Folder.EndsWith("/Utilities", StringComparison.Ordinal);
    }

    private sealed record Row(App? App, Border View);

    private readonly List<App> _apps;
    private readonly TextBox _search;
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel _rows = new() { Spacing = 1 };
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<Row> _shown = [];
    private Place _place = Place.All;
    private int _active;

    public AppPickerDialog(IEnumerable<string> bundles) : base("Choose application", 640)
    {
        _apps = [.. bundles.Select(b => new App(System.IO.Path.GetFileNameWithoutExtension(b), System.IO.Path.GetDirectoryName(b) ?? string.Empty, b))];

        _search = new TextBox
        {
            PlaceholderText = "Search applications...",
            FontSize = 15,
            MinHeight = 40,
            VerticalContentAlignment = VerticalAlignment.Center,
            InnerLeftContent = new Border { Margin = new Thickness(10, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = Glyph(SearchGlyph, 18) },
            InnerRightContent = new Border { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Child = Key("esc") },
        };
        _search.TextChanged += (_, _) =>
        {
            _active = string.IsNullOrWhiteSpace(_search.Text) ? 0 : 1;
            Render();
        };
        _search.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);

        _scroller = new ScrollViewer { Content = _rows, Height = 400, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        hints.Children.Add(Hint([Key("↑"), Key("↓")], "navigate"));
        hints.Children.Add(Hint([Key("↵")], "select"));
        hints.Children.Add(_count);
        Res(hints, TextBlock.ForegroundProperty, "NcFaintBrush");
        Res(_count, TextBlock.ForegroundProperty, "NcFaintBrush");

        Body.Children.Add(_search);
        Body.Children.Add(new ScrollViewer { Content = _chips, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden });
        Body.Children.Add(_scroller);
        Body.Children.Add(hints);

        AddButton("Cancel", Close, isCancel: true);
        AddButton("Select", Choose, isDefault: true);

        // Esc first clears the search (the Cancel button would close at once)
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape && !string.IsNullOrEmpty(_search.Text))
            {
                _search.Text = string.Empty;
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        RenderChips();
        Render();
        Opened += (_, _) => _search.Focus();
    }

    /// <summary>The chosen bundle, <see cref="Browse"/>, or null.</summary>
    public string? Result { get; private set; }

    /// <summary>The names shown now, Browse... first (tests).</summary>
    internal IReadOnlyList<string> ShownNames => [.. _shown.Select(r => r.App?.Name ?? Browse)];

    /// <summary>The search text (tests).</summary>
    internal string SearchText
    {
        set => _search.Text = value;
    }

    /// <summary>The index of the marked row (tests).</summary>
    internal int Active => _active;

    /// <summary>Chooses the filter by its index: all, applications, system, utilities (tests).</summary>
    internal void Filter(int place)
    {
        _place = (Place)place;
        _active = 0;
        RenderChips();
        Render();
    }

    /// <summary>A theme resource (Nc* tokens) on a property, following light / dark.</summary>
    private static void Res(AvaloniaObject target, AvaloniaProperty property, string key) =>
        target[!property] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(key);

    /// <summary>A line glyph (24-unit paths, as in the template) in the muted color.</summary>
    private static Control Glyph(string data, double size)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.Uniform,
        };
        Res(path, Avalonia.Controls.Shapes.Shape.StrokeProperty, "NcMutedBrush");
        return new Viewbox { Width = size, Height = size, Child = new Border { Width = 24, Height = 24, Padding = new Thickness(2), Child = path } };
    }

    private const string SearchGlyph = "M11 4a7 7 0 1 0 0 14a7 7 0 1 0 0-14z M20 20l-3.5-3.5";
    private const string FolderGlyph = "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z";

    private static Border Key(string text)
    {
        var key = new Border
        {
            BorderThickness = new Thickness(1, 1, 1, 2),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 2),
            MinWidth = 20,
            Child = new TextBlock { Text = text, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Classes = { "noloc" } },
        };
        Res(key, Border.BackgroundProperty, "NcFieldBrush");
        Res(key, Border.BorderBrushProperty, "NcLineBrush");
        Res(((TextBlock)key.Child), TextBlock.FontFamilyProperty, "NcMonoFont");
        Res(((TextBlock)key.Child), TextBlock.ForegroundProperty, "NcMutedBrush");
        return key;
    }

    private static StackPanel Hint(Control[] keys, string text)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        hint.Children.AddRange(keys);
        hint.Children.Add(new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) });
        return hint;
    }

    private void RenderChips()
    {
        _chips.Children.Clear();
        foreach (var (place, label) in new[] { (Place.All, "All"), (Place.Applications, "Applications"), (Place.Utilities, "Utilities") })
        {
            var pressed = place == _place;
            var text = new TextBlock { FontSize = 12, FontWeight = FontWeight.Medium };
            text.Inlines!.Add(new Run(NextCommander.Core.Localization.Localizer.T(label)));
            text.Inlines.Add(new Run("  " + _apps.Count(a => a.In(place))) { FontWeight = FontWeight.Normal });
            text.Classes.Add("noloc");
            var chip = new Button
            {
                Content = text,
                Padding = new Thickness(10, 4),
                CornerRadius = new CornerRadius(999),
                BorderThickness = new Thickness(1),
                Focusable = false,
            };
            Res(chip, Button.BorderBrushProperty, pressed ? "NcTextBrush" : "NcLineBrush");
            Res(chip, Button.BackgroundProperty, pressed ? "NcTextBrush" : "NcSurfaceBrush");
            Res(chip, Button.ForegroundProperty, pressed ? "NcSurfaceBrush" : "NcMutedBrush");
            chip.Click += (_, _) =>
            {
                Filter((int)place);
                _search.Focus();
            };
            _chips.Children.Add(chip);
        }
    }

    /// <summary>How well the name fits the typed text: 3 starts with it, 2 a word starts with it, 1 has it, 0 not.</summary>
    internal static int Score(string name, string term)
    {
        if (term.Length == 0)
        {
            return 1;
        }
        if (name.StartsWith(term, StringComparison.CurrentCultureIgnoreCase))
        {
            return 3;
        }
        if (name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(term, StringComparison.CurrentCultureIgnoreCase)))
        {
            return 2;
        }
        return name.Contains(term, StringComparison.CurrentCultureIgnoreCase) ? 1 : 0;
    }

    private void Render()
    {
        var term = (_search.Text ?? string.Empty).Trim();
        var apps = _apps.Where(a => a.In(_place)).Select(a => (App: a, Score: Score(a.Name, term))).Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.App.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => x.App).ToList();

        _rows.Children.Clear();
        _shown.Clear();
        AddRow(null, term);
        if (apps.Count > 0)
        {
            var label = new TextBlock { Text = term.Length > 0 ? "Results" : "Applications", FontSize = 12, FontWeight = FontWeight.Medium, Margin = new Thickness(12, 10, 12, 4) };
            Res(label, TextBlock.ForegroundProperty, "NcFaintBrush");
            _rows.Children.Add(label);
            foreach (var app in apps)
            {
                AddRow(app, term);
            }
        }
        else
        {
            var empty = new StackPanel { Margin = new Thickness(16, 40), Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            var title = new TextBlock { Text = $"No applications match \"{term}\"", FontWeight = FontWeight.Medium, HorizontalAlignment = HorizontalAlignment.Center };
            Res(title, TextBlock.ForegroundProperty, "NcMutedBrush");
            var tip = new TextBlock { Text = "Try another name or use Browse...", HorizontalAlignment = HorizontalAlignment.Center };
            Res(tip, TextBlock.ForegroundProperty, "NcFaintBrush");
            empty.Children.AddRange([title, tip]);
            _rows.Children.Add(empty);
        }
        _count.Text = apps.Count == 1 ? "1 item" : $"{apps.Count} items";
        _active = Math.Clamp(_active, 0, _shown.Count - 1);
        MarkActive();
        Dispatcher.UIThread.Post(LoadIcons, DispatcherPriority.Background);
    }

    private void AddRow(App? app, string term)
    {
        var index = _shown.Count;
        var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), ClipToBounds = true };
        if (app is null)
        {
            Res(icon, Border.BackgroundProperty, "NcFieldBrush");
            Res(icon, Border.BorderBrushProperty, "NcLineBrush");
            icon.BorderThickness = new Thickness(1);
            var glyph = Glyph(FolderGlyph, 16);
            glyph.HorizontalAlignment = HorizontalAlignment.Center;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            icon.Child = glyph;
        }
        else
        {
            icon.Child = new Image { Width = 34, Height = 34, Source = s_icons.GetValueOrDefault(app.Path) };
        }

        var name = new TextBlock { FontSize = 14, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        if (app is null)
        {
            name.Text = "Browse...";
        }
        else
        {
            name.Classes.Add("noloc");
            Highlight(name, app.Name, term);
        }
        var detail = new TextBlock
        {
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Text = app?.Folder ?? "Any program or script on the disk",
        };
        if (app is not null)
        {
            detail.Classes.Add("noloc");
            Res(detail, TextBlock.FontFamilyProperty, "NcMonoFont");
        }
        Res(detail, TextBlock.ForegroundProperty, "NcFaintBrush");
        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        meta.Children.AddRange([name, detail]);

        var enter = Key("↵");
        enter.VerticalAlignment = VerticalAlignment.Center;
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 10), HorizontalAlignment = HorizontalAlignment.Left };
        Res(bar, Border.BackgroundProperty, "NcAccentBrush");

        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(enter, Dock.Right);
        meta.Margin = new Thickness(12, 0);
        line.Children.AddRange([icon, enter, meta]);
        var cell = new Grid();
        cell.Children.AddRange([new Border { Padding = new Thickness(12, 8), Child = line }, bar]);
        var row = new Border { CornerRadius = new CornerRadius(10), Child = cell, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand) };
        row.PointerMoved += (_, _) =>
        {
            if (_active != index)
            {
                _active = index;
                MarkActive();
            }
        };
        row.PointerPressed += (_, e) =>
        {
            _active = index;
            MarkActive();
            if (e.ClickCount >= 2)
            {
                Choose();
            }
            e.Handled = true;
            _search.Focus();
        };
        _rows.Children.Add(row);
        _shown.Add(new Row(app, row));
    }

    /// <summary>The name with the typed part in the accent color.</summary>
    private static void Highlight(TextBlock block, string name, string term)
    {
        var at = term.Length == 0 ? -1 : name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0)
        {
            block.Text = name;
            return;
        }
        block.Inlines!.Add(new Run(name[..at]));
        var marked = new Run(name.Substring(at, term.Length)) { FontWeight = FontWeight.SemiBold };
        Res(marked, TextElement.ForegroundProperty, "NcAccentBrush");
        block.Inlines.Add(marked);
        block.Inlines.Add(new Run(name[(at + term.Length)..]));
    }

    private void MarkActive()
    {
        for (var i = 0; i < _shown.Count; i++)
        {
            var on = i == _active;
            var row = _shown[i].View;
            if (on)
            {
                Res(row, Border.BackgroundProperty, "NcAccentSoftBrush");
            }
            else
            {
                row.Background = Brushes.Transparent;
            }
            var cell = (Grid)row.Child!;
            cell.Children[1].IsVisible = on; // the bar
            var line = (DockPanel)((Border)cell.Children[0]).Child!;
            line.Children[1].Opacity = on ? 1 : 0; // the ↵ key
        }
        if (_active >= 0 && _active < _shown.Count)
        {
            _shown[_active].View.BringIntoView();
        }
    }

    /// <summary>The Finder icons, a few at a time after the rows are drawn (kept for the next time).</summary>
    private void LoadIcons()
    {
        var loaded = 0;
        foreach (var row in _shown)
        {
            if (row.App is not { } app || ((Border)((DockPanel)((Border)((Grid)row.View.Child!).Children[0]).Child!).Children[0]).Child is not Image { Source: null } image)
            {
                continue;
            }
            if (!s_icons.TryGetValue(app.Path, out var bitmap))
            {
                if (loaded++ >= 12)
                {
                    Dispatcher.UIThread.Post(LoadIcons, DispatcherPriority.Background);
                    return;
                }
                bitmap = IconOf(app.Path);
                s_icons[app.Path] = bitmap;
            }
            image.Source = bitmap;
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        var last = _shown.Count - 1;
        switch (e.Key)
        {
            case Avalonia.Input.Key.Down:
                _active = Math.Min(last, _active + 1);
                break;
            case Avalonia.Input.Key.Up:
                _active = Math.Max(0, _active - 1);
                break;
            case Avalonia.Input.Key.PageDown:
                _active = Math.Min(last, _active + 8);
                break;
            case Avalonia.Input.Key.PageUp:
                _active = Math.Max(0, _active - 8);
                break;
            case Avalonia.Input.Key.Enter:
                Choose();
                e.Handled = true;
                return;
            default:
                return;
        }
        MarkActive();
        e.Handled = true;
    }

    private void Choose()
    {
        if (_active < 0 || _active >= _shown.Count)
        {
            return;
        }
        Result = _shown[_active].App?.Path ?? Browse;
        Close();
    }

    /// <summary>Moves the mark and chooses (tests).</summary>
    internal void ChooseAt(int index)
    {
        _active = index;
        Choose();
    }
}
