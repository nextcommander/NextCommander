using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services.Design;

namespace NextCommander.App.Views.Dialogs;

/// <summary>A pool offered by <see cref="AddToPoolDialog"/>: its size and how many of the selected items it holds already.</summary>
public sealed record PoolChoice(string Name, int Count, int AlreadyHere, bool IsDefault);

/// <summary>
/// What <see cref="AddToPoolDialog"/> shows: the selected items (name, folder or not), the pools (the last used first),
/// the check of a new pool's name (null: it can be made), the name a new pool is offered with.
/// </summary>
public sealed record AddToPoolRequest(IReadOnlyList<(string Name, bool IsFolder)> Items, IReadOnlyList<PoolChoice> Pools,
    Func<string, string?> NameProblem, string NewPoolName);

/// <summary>The pool chosen, or the name of a new one to make (<see cref="IsNew"/>).</summary>
public sealed record AddToPoolAnswer(string Pool, bool IsNew);

/// <summary>
/// Add to pool (the user's template, 12 December 2026: docs/plans/add-to-pool-template.html): the selected items as chips,
/// one box that searches the pools or names a new one, the pools with their sizes and how many of the items they hold
/// already, the last row making a new pool (its name typed in the row), ↑ / ↓ / Enter / Esc and ⌘N / Ctrl+N.
/// </summary>
public sealed class AddToPoolDialog : Window
{
    private const int ShownChips = 3;

    /// <summary>The colors of the pools' tiles after the default pool's accent, in turn.</summary>
    private static readonly Color[] s_tints =
    [
        Color.Parse("#2BB3A3"), Color.Parse("#F0A83C"), Color.Parse("#E86AA6"), Color.Parse("#A07CF5"), Color.Parse("#5FB85F"), Color.Parse("#E5704B"),
    ];

    private const string PoolIcon = "M8,1.75 L14.25,4.9 L8,8.05 L1.75,4.9 Z M1.75,8 L8,11.15 L14.25,8 M1.75,11.1 L8,14.25 L14.25,11.1";

    private readonly AddToPoolRequest _request;
    private readonly TextBox _search = new() { PlaceholderText = "Search or name a new pool…" };
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly ScrollViewer _scroll;
    private readonly Button _ok;
    private readonly List<(Border Row, PoolChoice? Pool)> _rows = [];
    private TextBox? _newName;
    private TextBlock? _problem;
    private int _active;
    private bool _creating;

    public AddToPoolDialog(AddToPoolRequest request)
    {
        _request = request;
        Title = "Add to pool";
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Nc.Apply(this);

        // header: the title, how many items, the items themselves
        var header = new StackPanel { Margin = new Thickness(22, 16, 22, 0), Spacing = 3 };
        header.Children.Add(new TextBlock { Text = "Add to pool", FontSize = 16, FontWeight = FontWeight.SemiBold });
        header.Children.Add(Nc.Text(request.Items.Count == 1 ? "1 item selected" : $"{request.Items.Count} items selected", "nc-meta"));
        var chips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        foreach (var (name, folder) in request.Items.Take(ShownChips))
        {
            chips.Children.Add(Chip(name, folder ? Nc.Icons.Folder : Nc.Icons.File, translate: false));
        }
        if (request.Items.Count > ShownChips)
        {
            chips.Children.Add(Chip($"+{request.Items.Count - ShownChips} more", null, translate: true));
        }
        header.Children.Add(chips);

        // the box: searches the pools, or is the name of a new one
        var box = Nc.Combo(_search, Nc.Icons.Search, new Border { Margin = new Thickness(0, 0, 10, 0), Child = Nc.Kbd("esc"), VerticalAlignment = VerticalAlignment.Center });
        box.Classes.Add("big");
        box.Margin = new Thickness(18, 14, 18, 0);
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                _creating = false;
                _active = 0;
                Fill();
            }
        };
        _search.KeyDown += OnSearchKey;

        _scroll = new ScrollViewer { Content = _list, Padding = new Thickness(10, 8, 10, 8), MaxHeight = 380, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };

        // footer: the keys, the pools' count, Cancel / Add
        _ok = Nc.Button("Add to pool", "primary sm");
        _ok.IsDefault = false; // Enter is the list's (the box takes it)
        _ok.Click += (_, _) => Choose();
        var cancel = Nc.Button("Cancel", "sm");
        cancel.Click += (_, _) => Close();
        var newKey = OperatingSystem.IsMacOS() ? "⌘N" : "Ctrl+N";
        var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        hints.Children.Add(Hint("navigate", Nc.Kbd("↑"), Nc.Kbd("↓")));
        hints.Children.Add(Hint("new pool", Nc.Kbd(newKey)));
        hints.Children.Add(Nc.Text(request.Pools.Count == 1 ? "1 pool" : $"{request.Pools.Count} pools", "nc-hint"));
        var footer = Nc.Footer([hints], cancel, _ok);
        footer.Padding = new Thickness(22, 12, 16, 12);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(box, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(box);
        root.Children.Add(footer);
        root.Children.Add(_scroll);
        Content = root;

        Fill();
        Opened += (_, _) => Dispatcher.UIThread.Post(() => _search.Focus(), DispatcherPriority.Input);
    }

    /// <summary>The answer (null: cancelled).</summary>
    public AddToPoolAnswer? Result { get; private set; }

    /// <summary>The rows shown (tests): a pool's name, or the new pool row's text.</summary>
    internal IReadOnlyList<string> RowTexts => [.. _rows.Select(r => r.Pool?.Name ?? NewRowText())];

    /// <summary>The row Enter takes (tests).</summary>
    internal int Active => _active;

    /// <summary>The primary button's text (tests).</summary>
    internal string OkText => Nc.TextOf(_ok);

    /// <summary>The search box (tests).</summary>
    internal TextBox Search => _search;

    /// <summary>The new pool's name box while it is open (tests).</summary>
    internal TextBox? NewName => _newName;

    /// <summary>The pools matching the box, then the new pool row.</summary>
    private void Fill()
    {
        var term = _search.Text?.Trim() ?? string.Empty;
        var pools = _request.Pools.Where(p => p.Name.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToList();
        _list.Children.Clear();
        _rows.Clear();
        if (pools.Count > 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = term.Length > 0 ? "Matching pools" : "Your pools",
                Classes = { "nc-hint" },
                Margin = new Thickness(12, 6, 12, 6),
            });
        }
        foreach (var pool in pools)
        {
            var tint = pool.IsDefault ? AccentColor() : s_tints[Math.Abs(StringComparer.Ordinal.GetHashCode(pool.Name)) % s_tints.Length];
            AddRow(PoolRow(pool, tint, term), pool);
        }
        if (pools.Count > 0)
        {
            var line = new Border { Height = 1, Margin = new Thickness(12, 6, 12, 6) };
            line[!Border.BackgroundProperty] = line.GetResourceObservable("NcLineBrush").ToBinding();
            _list.Children.Add(line);
        }
        AddRow(NewRow(term), null);
        _active = Math.Clamp(_active, 0, _rows.Count - 1);
        Mark();
    }

    private void AddRow(Border row, PoolChoice? pool)
    {
        var index = _rows.Count;
        row.PointerEntered += (_, _) =>
        {
            if (!_creating)
            {
                _active = index;
                Mark();
            }
        };
        row.PointerPressed += (_, e) =>
        {
            _active = index;
            Mark();
            if (e.ClickCount == 2 && pool is not null)
            {
                Choose();
            }
            else if (pool is null && !_creating)
            {
                OpenNewName();
            }
            e.Handled = _creating; // a click in the name box stays there
        };
        _rows.Add((row, pool));
        _list.Children.Add(row);
    }

    /// <summary>A pool: its tile, name (the matched part in the accent), "Default", its size, how many are in it already, a check while chosen.</summary>
    private static Border PoolRow(PoolChoice pool, Color tint, string term)
    {
        var name = new TextBlock { FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        var at = term.Length > 0 ? pool.Name.IndexOf(term, StringComparison.CurrentCultureIgnoreCase) : -1;
        if (at < 0)
        {
            name.Text = pool.Name;
        }
        else
        {
            var mark = new Avalonia.Controls.Documents.Run(pool.Name.Substring(at, term.Length)) { FontWeight = FontWeight.SemiBold };
            mark[!Avalonia.Controls.Documents.TextElement.ForegroundProperty] = name.GetResourceObservable("NcAccentBrush").ToBinding();
            name.Inlines = [new Avalonia.Controls.Documents.Run(pool.Name[..at]), mark, new Avalonia.Controls.Documents.Run(pool.Name[(at + term.Length)..])];
        }
        var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        title.Children.Add(name);
        if (pool.IsDefault)
        {
            var tag = new Border { Classes = { "nc-tag" }, Child = new TextBlock { Text = "Default" }, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(tag);
        }
        var meta = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(title);
        meta.Children.Add(Nc.Text(pool.Count == 1 ? "1 item" : $"{pool.Count} items", "nc-meta"));
        if (pool.AlreadyHere > 0)
        {
            var already = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            already.Children.Add(Nc.Icon(Nc.Icons.Check, 12, "NcOkBrush", 1.8));
            var text = new TextBlock { Text = $"{pool.AlreadyHere} already here", FontSize = 11 };
            text[!TextBlock.ForegroundProperty] = text.GetResourceObservable("NcOkBrush").ToBinding();
            already.Children.Add(text);
            meta.Children.Add(already);
        }
        var check = Nc.Icon(Nc.Icons.Check, 16, "NcAccentBrush", 1.8);
        check.Name = "Check";
        return Row(Tile(PoolIcon, tint), meta, check);
    }

    /// <summary>The last row: New pool… / Create “name”, or the name box while a new pool is named.</summary>
    private Border NewRow(string term)
    {
        var dashes = new Avalonia.Controls.Shapes.Rectangle { RadiusX = 10, RadiusY = 10, StrokeThickness = 1.5, StrokeDashArray = [3, 2] };
        dashes[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = dashes.GetResourceObservable("NcLineStrongBrush").ToBinding();
        var tile = new Panel { Width = 38, Height = 38, Children = { dashes, Nc.Icon(Nc.Icons.Plus, 18, "NcMutedBrush", 1.8) } };
        Control body;
        if (_creating)
        {
            _newName = new TextBox { Text = NewNameOf(term), PlaceholderText = "Pool name", MaxLength = 60, VerticalAlignment = VerticalAlignment.Center };
            _newName.KeyDown += OnNewNameKey;
            _newName.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBox.TextProperty)
                {
                    ShowProblem();
                }
            };
            _problem = new TextBlock { FontSize = 11, IsVisible = false, TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } };
            _problem[!TextBlock.ForegroundProperty] = _problem.GetResourceObservable("NcBadBrush").ToBinding();
            var line = new DockPanel();
            var hint = Nc.Text("↵ create", "nc-hint");
            hint.Margin = new Thickness(8, 0, 0, 0);
            hint.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(hint, Dock.Right);
            line.Children.Add(hint);
            line.Children.Add(_newName);
            body = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { line, _problem } };
            Dispatcher.UIThread.Post(() =>
            {
                _newName?.Focus();
                _newName?.SelectAll();
            }, DispatcherPriority.Input);
        }
        else
        {
            _newName = null;
            _problem = null;
            var typed = IsNewName(term);
            var meta = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var title = new TextBlock { Text = typed ? $"Create “{term}”" : "New pool…" };
            title.FontWeight = FontWeight.Medium;
            meta.Children.Add(title);
            meta.Children.Add(new TextBlock { Text = typed ? "New pool with the selected items" : "Start an empty pool and add these items", Classes = { "nc-meta" } });
            body = meta;
        }
        return Row(tile, body, null);
    }

    private static Border Row(Control tile, Control body, Control? tail)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 12 };
        grid.Children.Add(tile);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        if (tail is not null)
        {
            Grid.SetColumn(tail, 2);
            grid.Children.Add(tail);
        }
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-12, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left, Name = "Bar" };
        bar[!Border.BackgroundProperty] = bar.GetResourceObservable("NcAccentBrush").ToBinding();
        return new Border
        {
            Padding = new Thickness(12, 10),
            CornerRadius = new CornerRadius(11),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Panel { Children = { grid, bar } },
        };
    }

    private static Border Tile(string icon, Color tint) => new()
    {
        Width = 38,
        Height = 38,
        CornerRadius = new CornerRadius(10),
        Background = new SolidColorBrush(tint, 0.15),
        BorderBrush = new SolidColorBrush(tint, 0.25),
        BorderThickness = new Thickness(1),
        Child = new Viewbox
        {
            Width = 18,
            Height = 18,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(icon),
                Stroke = new SolidColorBrush(tint),
                StrokeThickness = 1.5,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round,
                Width = 16,
                Height = 16,
            },
        },
    };

    private static Border Chip(string text, string? icon, bool translate)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (icon is not null)
        {
            row.Children.Add(Nc.Icon(icon, 13));
        }
        row.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Classes = { translate ? "chip" : "noloc" },
            [!TextBlock.FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcMonoFont"),
        });
        var chip = new Border { Classes = { "nc-tag" }, Padding = new Thickness(7, 4, 9, 4), Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(7), Child = row };
        return chip;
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

    private Color AccentColor() =>
        this.TryFindResource("NcAccentBrush", ActualThemeVariant, out var brush) && brush is ISolidColorBrush solid ? solid.Color : Color.Parse("#4C8DFF");

    /// <summary>The chosen row drawn soft in the accent with its bar and check; the button's text follows it.</summary>
    private void Mark()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var on = i == _active;
            var row = _rows[i].Row;
            if (on)
            {
                row[!Border.BackgroundProperty] = row.GetResourceObservable("NcAccentSoftBrush").ToBinding();
            }
            else
            {
                row.Background = Brushes.Transparent;
            }
            foreach (var part in row.GetLogicalDescendantsNamed())
            {
                part.Opacity = on ? 1 : 0;
            }
        }
        if (_rows.Count > 0)
        {
            _rows[_active].Row.BringIntoView();
        }
        if (_rows.Count > 0 && _rows[_active].Pool is null)
        {
            var name = _creating ? _newName?.Text?.Trim() : NewNameOf(_search.Text?.Trim() ?? string.Empty, offer: false);
            _ok.Content = string.IsNullOrEmpty(name) ? "New pool…" : "Create & add";
            _ok.IsEnabled = !_creating || (!string.IsNullOrEmpty(name) && _request.NameProblem(name) is null);
        }
        else
        {
            _ok.Content = "Add to pool";
            _ok.IsEnabled = _rows.Count > 0;
        }
    }

    /// <summary>The text typed names no pool there is (the new pool row offers to make it).</summary>
    private bool IsNewName(string term) =>
        term.Length > 0 && !_request.Pools.Any(p => string.Equals(p.Name, term, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>A new pool's name: the typed one, else (when offered) the default name.</summary>
    private string NewNameOf(string term, bool offer = true) => IsNewName(term) ? term : offer ? _request.NewPoolName : string.Empty;

    private string NewRowText() => IsNewName(_search.Text?.Trim() ?? string.Empty) ? $"Create “{_search.Text!.Trim()}”" : "New pool…";

    private void OpenNewName()
    {
        _active = _rows.Count - 1;
        _creating = true;
        var row = NewRow(_search.Text?.Trim() ?? string.Empty);
        ReplaceLastRow(row);
        Mark();
    }

    private void CloseNewName()
    {
        _creating = false;
        ReplaceLastRow(NewRow(_search.Text?.Trim() ?? string.Empty));
        Mark();
        _search.Focus();
    }

    private void ReplaceLastRow(Border row)
    {
        var old = _rows[^1].Row;
        var at = _list.Children.IndexOf(old);
        _list.Children.RemoveAt(at);
        _rows.RemoveAt(_rows.Count - 1);
        AddRow(row, null);
        _list.Children.Move(_list.Children.Count - 1, at);
    }

    private void ShowProblem()
    {
        if (_problem is null || _newName is null)
        {
            return;
        }
        var name = _newName.Text?.Trim() ?? string.Empty;
        var problem = name.Length == 0 ? null : _request.NameProblem(name);
        _problem.Text = problem;
        _problem.IsVisible = problem is not null;
        Mark();
    }

    /// <summary>Enter: the chosen pool, or the new pool (its name asked in the row first when none is typed).</summary>
    internal void Choose()
    {
        if (_rows.Count == 0)
        {
            return;
        }
        if (_rows[_active].Pool is { } pool)
        {
            Result = new AddToPoolAnswer(pool.Name, false);
            Close();
            return;
        }
        var typed = _search.Text?.Trim() ?? string.Empty;
        var name = _creating ? _newName?.Text?.Trim() ?? string.Empty : IsNewName(typed) ? typed : string.Empty;
        if (name.Length == 0 || (!_creating && _request.NameProblem(name) is not null))
        {
            OpenNewName(); // name it in the row
            return;
        }
        if (_request.NameProblem(name) is not null)
        {
            ShowProblem();
            return;
        }
        Result = new AddToPoolAnswer(name, true);
        Close();
    }

    private void Move(int by)
    {
        _active = Math.Clamp(_active + by, 0, _rows.Count - 1);
        Mark();
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Move(1);
                e.Handled = true;
                break;
            case Key.Up:
                Move(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                Choose();
                e.Handled = true;
                break;
        }
    }

    private void OnNewNameKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Choose();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseNewName();
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        if (e.Key == Key.N && e.KeyModifiers == command)
        {
            OpenNewName();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && !e.Handled)
        {
            // the first Esc empties the box, the next one closes
            if (!string.IsNullOrEmpty(_search.Text))
            {
                _search.Text = string.Empty;
            }
            else
            {
                Close();
            }
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }
}

/// <summary>The rows' parts shown only while the row is chosen (its bar and check).</summary>
internal static class AddToPoolParts
{
    public static IEnumerable<Control> GetLogicalDescendantsNamed(this Border row) =>
        row.Child is Panel { Children: [Grid grid, Border bar] }
            ? grid.Children.OfType<Control>().Where(c => c.Name == "Check").Append(bar)
            : [];
}
