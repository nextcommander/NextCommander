using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using NextCommander.App.Services;
using NextCommander.App.Services.Design;
using Avalonia.Platform.Storage;
using NextCommander.Core.Matching;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// The quick list (tabs, workspaces, encodings, column sets, tags, scripts, the plugins' lists ...) in the look of the
/// Add to pool window (user's request, 12 December 2026): the title and the count, one search box (anywhere, * and ?
/// allowed, the matched part in the accent), rows with a tinted tile, the chosen row soft in the accent with its bar and
/// check, a footer with the keys, the extra actions, Cancel and Select. ↑ / ↓ / PgUp / PgDn / Home / End, Enter, a double
/// click; the first Esc empties the box, the next closes.
/// </summary>
public sealed class QuickListDialog : Window
{
    /// <summary>The colors of the rows' tiles, in turn by the text.</summary>
    private static readonly Color[] s_tints =
    [
        Color.Parse("#4C8DFF"), Color.Parse("#2BB3A3"), Color.Parse("#F0A83C"), Color.Parse("#E86AA6"), Color.Parse("#A07CF5"), Color.Parse("#5FB85F"), Color.Parse("#E5704B"),
    ];

    private readonly IReadOnlyList<QuickListItem> _all;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<QuickListItem>>>? _search;
    private CancellationTokenSource? _searching;
    private readonly TextBox _filter = new() { PlaceholderText = "Type to search..." };
    private readonly ListBox _list = new() { MaxHeight = 400, Background = Brushes.Transparent, Padding = new Thickness(10, 6) };
    private readonly TextBlock _count = new() { Classes = { "nc-hint" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { Text = "No matches", Classes = { "nc-meta" }, Margin = new Thickness(24, 18), IsVisible = false };
    private readonly Button _select;
    private string _term = string.Empty;

    /// <param name="search">
    /// Given: the rows come from it for the typed text (asked a moment after the typing stops, an earlier question
    /// cancelled), <paramref name="items"/> only while the box is empty (quick open).
    /// </param>
    public QuickListDialog(string title, IReadOnlyList<QuickListItem> items, IReadOnlyList<string>? actions,
        Func<string, CancellationToken, Task<IReadOnlyList<QuickListItem>>>? search = null)
    {
        _all = items;
        _search = search;
        Title = title;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 680;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Nc.Apply(this);
        AddRowStyles();

        var header = new StackPanel { Margin = new Thickness(22, 16, 22, 0), Spacing = 3 };
        header.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (search is null)
        {
            header.Children.Add(Nc.Text(items.Count == 1 ? "1 item" : $"{items.Count} items", "nc-meta"));
        }

        var box = Nc.Combo(_filter, Nc.Icons.Search, new Border { Margin = new Thickness(0, 0, 10, 0), Child = Nc.Kbd("esc"), VerticalAlignment = VerticalAlignment.Center });
        box.Classes.Add("big");
        box.Margin = new Thickness(18, 14, 18, 6);

        _list.ItemTemplate = new FuncDataTemplate<QuickListItem>((item, _) => item is null ? new Panel() : Row(item, _term));
        _list.DoubleTapped += (_, _) => Finish(-1);

        _select = Nc.Button("Select", "primary sm");
        _select.Click += (_, _) => Finish(-1);
        var cancel = Nc.Button("Cancel", "sm");
        cancel.Click += (_, _) => Close();
        var right = new List<Control>();
        for (var i = 0; i < (actions?.Count ?? 0); i++)
        {
            var index = i;
            var action = Nc.Button(actions![i], "sm");
            action.Click += (_, _) => Finish(index);
            right.Add(action);
        }
        right.Add(cancel);
        right.Add(_select);
        var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        hints.Children.Add(Hint("navigate", Nc.Kbd("↑"), Nc.Kbd("↓")));
        hints.Children.Add(Hint("select", Nc.Kbd("↵")));
        hints.Children.Add(_count);
        var footer = Nc.Footer([hints], [.. right]);
        footer.Padding = new Thickness(22, 12, 16, 12);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(box, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(_empty, Dock.Top);
        root.Children.AddRange([header, box, footer, _empty, _list]);
        Content = root;

        _filter.TextChanged += (_, _) => ApplyFilter();
        _filter.AddHandler(KeyDownEvent, OnFilterKeyDown, RoutingStrategies.Tunnel);
        ApplyFilter();
        Opened += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _filter.Focus(), Avalonia.Threading.DispatcherPriority.Input);
    }

    public QuickListResult? Result { get; private set; }

    /// <summary>The rows shown (tests).</summary>
    internal IReadOnlyList<QuickListItem> Shown => _list.ItemsSource as IReadOnlyList<QuickListItem> ?? [];

    /// <summary>The row Enter takes (tests).</summary>
    internal int Active => _list.SelectedIndex;

    /// <summary>The search box (tests).</summary>
    internal TextBox Filter => _filter;

    /// <summary>The footer's count (tests).</summary>
    internal string CountText => _count.Text ?? string.Empty;

    /// <summary>The rows: no box of Fluent's around them, the chosen one soft in the accent, rounded.</summary>
    private void AddRowStyles()
    {
        Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(12, 9)),
                new Avalonia.Styling.Setter(ListBoxItem.MarginProperty, new Thickness(0, 1)),
                new Avalonia.Styling.Setter(ListBoxItem.CornerRadiusProperty, new CornerRadius(11)),
                new Avalonia.Styling.Setter(ListBoxItem.CursorProperty, new Cursor(StandardCursorType.Hand)),
            },
        });
        foreach (var extra in new[] { null, ":pointerover", ":pressed", ":focus" })
        {
            Styles.Add(new Avalonia.Styling.Style(x =>
            {
                var item = x.OfType<ListBoxItem>().Class(":selected");
                return (extra is null ? item : item.Class(extra)).Template().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Name("PART_ContentPresenter");
            })
            {
                Setters = { new Avalonia.Styling.Setter(Avalonia.Controls.Presenters.ContentPresenter.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcAccentSoftBrush")) },
            });
        }
    }

    /// <summary>A row: a tinted tile with the first letter, the text (the matched part in the accent), the detail, a bar and a check while chosen.</summary>
    private static Control Row(QuickListItem item, string term)
    {
        var tint = s_tints[Math.Abs(StringComparer.Ordinal.GetHashCode(item.Text)) % s_tints.Length];
        var letter = NextCommander.Core.Localization.Localizer.T(item.Text).FirstOrDefault(char.IsLetterOrDigit); // as the row shows it
        var tile = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(tint, 0.15),
            BorderBrush = new SolidColorBrush(tint, 0.25),
            BorderThickness = new Thickness(1),
            Child = new TextBlock
            {
                Text = letter == default ? "•" : char.ToUpper(letter, System.Globalization.CultureInfo.CurrentCulture).ToString(),
                Foreground = new SolidColorBrush(tint),
                FontWeight = FontWeight.SemiBold,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Classes = { "noloc" },
            },
        };
        var name = new TextBlock { FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        var at = term.Length > 0 && term.IndexOfAny(['*', '?']) < 0 ? item.Text.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) : -1;
        if (at < 0)
        {
            name.Text = item.Text;
        }
        else
        {
            name.Classes.Add("noloc"); // the runs are drawn as they are
            var mark = new Avalonia.Controls.Documents.Run(item.Text.Substring(at, term.Length)) { FontWeight = FontWeight.SemiBold };
            mark[!Avalonia.Controls.Documents.TextElement.ForegroundProperty] = name.GetResourceObservable("NcAccentBrush").ToBinding();
            name.Inlines = [new Avalonia.Controls.Documents.Run(item.Text[..at]), mark, new Avalonia.Controls.Documents.Run(item.Text[(at + term.Length)..])];
        }
        var meta = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(name);
        if (!string.IsNullOrEmpty(item.Detail))
        {
            meta.Children.Add(new TextBlock { Text = item.Detail, Classes = { "nc-meta" }, TextTrimming = TextTrimming.CharacterEllipsis });
        }
        var check = Nc.Icon(Nc.Icons.Check, 16, "NcAccentBrush", 1.8);
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-12, 1, 0, 1), HorizontalAlignment = HorizontalAlignment.Left };
        bar[!Border.BackgroundProperty] = bar.GetResourceObservable("NcAccentBrush").ToBinding();
        var selected = new Avalonia.Data.Binding(nameof(ListBoxItem.IsSelected)) { RelativeSource = new Avalonia.Data.RelativeSource { AncestorType = typeof(ListBoxItem) } };
        check[!IsVisibleProperty] = selected;
        bar[!IsVisibleProperty] = selected;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(tile);
        Grid.SetColumn(meta, 1);
        grid.Children.Add(meta);
        Grid.SetColumn(check, 2);
        grid.Children.Add(check);
        return new Panel { Children = { grid, bar } };
    }

    private static StackPanel Hint(string text, params Control[] keys)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var key in keys)
        {
            hint.Children.Add(key);
        }
        hint.Children.Add(new TextBlock { Text = text, Classes = { "nc-hint" }, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return hint;
    }

    private void ApplyFilter()
    {
        if (_search is not null)
        {
            _ = SearchAsync(_filter.Text ?? string.Empty);
            return;
        }
        var text = _filter.Text ?? string.Empty;
        _term = text.Trim();
        var matcher = new QuickMatcher(text, QuickMatchMode.Anywhere);
        var filtered = text.Length == 0 ? _all : _all.Where(i => matcher.IsMatch(i.Text) || (i.Detail is not null && matcher.IsMatch(i.Detail))).ToList();
        _list.ItemsSource = null; // the rows are made again: the matched part
        _list.ItemsSource = filtered;
        _list.SelectedIndex = filtered.Count > 0 ? 0 : -1;
        _list.IsVisible = filtered.Count > 0;
        _empty.IsVisible = filtered.Count == 0;
        _select.IsEnabled = filtered.Count > 0;
        _count.Text = filtered.Count == _all.Count
            ? (_all.Count == 1 ? "1 item" : $"{_all.Count} items")
            : $"{filtered.Count} of {_all.Count}";
    }

    /// <summary>Asks the search for the text a moment after the typing stopped; an older answer is thrown away.</summary>
    private async Task SearchAsync(string text)
    {
        _searching?.Cancel();
        var cancel = _searching = new CancellationTokenSource();
        IReadOnlyList<QuickListItem> rows;
        try
        {
            if (text.Trim().Length == 0)
            {
                rows = _all;
            }
            else
            {
                await Task.Delay(SearchDelay, cancel.Token);
                rows = await _search!(text, cancel.Token);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (cancel.IsCancellationRequested)
        {
            return;
        }
        _term = text.Trim();
        Show(rows);
        _count.Text = rows.Count == 1 ? "1 item" : $"{rows.Count} items";
        SearchDone?.Invoke();
    }

    /// <summary>How long the search waits for more typing.</summary>
    internal static TimeSpan SearchDelay { get; set; } = TimeSpan.FromMilliseconds(120);

    /// <summary>Raised when a search's rows are shown (tests).</summary>
    internal event Action? SearchDone;

    private void Show(IReadOnlyList<QuickListItem> rows)
    {
        _list.ItemsSource = null;
        _list.ItemsSource = rows;
        _list.SelectedIndex = rows.Count > 0 ? 0 : -1;
        _list.IsVisible = rows.Count > 0;
        _empty.IsVisible = rows.Count == 0;
        _select.IsEnabled = rows.Count > 0;
    }

    protected override void OnClosed(EventArgs e)
    {
        _searching?.Cancel();
        base.OnClosed(e);
    }

    private void MoveTo(int index)
    {
        var count = _list.ItemCount;
        if (count == 0)
        {
            return;
        }
        _list.SelectedIndex = Math.Clamp(index, 0, count - 1);
        _list.ScrollIntoView(_list.SelectedIndex);
    }

    private void OnFilterKeyDown(object? sender, KeyEventArgs e)
    {
        var at = _list.SelectedIndex;
        switch (e.Key)
        {
            case Key.Down:
                MoveTo(at + 1);
                break;
            case Key.Up:
                MoveTo(at - 1);
                break;
            case Key.PageDown:
                MoveTo(at + 10);
                break;
            case Key.PageUp:
                MoveTo(at - 10);
                break;
            case Key.Enter:
                Finish(-1);
                break;
            case Key.Escape:
                if (!string.IsNullOrEmpty(_filter.Text))
                {
                    _filter.Text = string.Empty; // the first Esc empties the box, the next closes
                }
                else
                {
                    Close();
                }
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            Close();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    internal void Finish(int action)
    {
        if (_list.SelectedItem is QuickListItem item)
        {
            Result = new QuickListResult(item, action);
            Close();
        }
    }
}

/// <summary>Waits for a key combination (hotkey assignment).</summary>
public sealed class HotkeyCaptureDialog : DialogWindow
{
    private readonly TextBlock _shown = new() { FontSize = 20, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = "…" };

    public HotkeyCaptureDialog(string commandName)
        : base("Assign shortcut", 420)
    {
        Body.Children.Add(Label($"Press a key combination for \"{commandName}\" (Esc: cancel):"));
        Body.Children.Add(_shown);
        AddButton("OK", () =>
        {
            if (Result is not null)
            {
                Close();
            }
        });
        AddButton("Cancel", () =>
        {
            Result = null;
            Close();
        });
        AddHandler(KeyDownEvent, OnCaptureKeyDown, RoutingStrategies.Tunnel);
    }

    public string? Result { get; private set; }

    private void OnCaptureKeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            Result = null;
            Close();
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && Result is not null)
        {
            Close();
            return;
        }
        if (HotkeyMap.Describe(e.Key, e.KeyModifiers) is { } text)
        {
            Result = text;
            _shown.Text = text;
        }
    }
}

/// <summary>Edits a button bar button / user command: the fields of the button bar editor in a dialog of their own.</summary>
public sealed class ButtonEditDialog : Window
{
    private readonly ButtonFieldsEditor _fields;

    public ButtonEditDialog(Core.Config.ButtonDefinition? existing, Func<Task<string?>> pickFile,
        Func<Core.Config.ButtonDefinition, int, Control?>? icon = null)
    {
        Title = existing is null ? "New button" : "Edit button";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _fields = new ButtonFieldsEditor(_ => pickFile(), icon) { Margin = new Thickness(20, 16) };
        _fields.Load(existing);

        var save = new Button { Content = "Save", IsDefault = true, Classes = { "dialog" } };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Classes = { "dialog" } };
        save.Click += (_, _) => Finish();
        cancel.Click += (_, _) => Close();
        var header = DialogLook.Header("MiHammer", Title, "What the button runs and how it looks");
        var footer = DialogLook.Footer("nc_ / uc_ commands, programs and folders; parameters: %P %N %T %S %L ...", cancel, save);
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([header, footer, _fields]);
        Content = root;
        Opened += (_, _) => _fields.Command.Focus();
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        };
    }

    public Core.Config.ButtonDefinition? Result { get; private set; }

    /// <summary>The fields (tests).</summary>
    public ButtonFieldsEditor Fields => _fields;

    public void Finish()
    {
        if (string.IsNullOrWhiteSpace(_fields.Command.Text))
        {
            return;
        }
        var button = new Core.Config.ButtonDefinition();
        _fields.Store(button);
        Result = button;
        Close();
    }
}
