using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using NextCommander.Core.Localization;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Chooses a command (nc_ and the user's uc_ commands) from a list with its icon and description instead of typing its
/// name: the button bar, user commands, the hotlist, view modes, internal associations and the Start menu use it.
/// The look follows the user's template (command-chooser.html, 11 December 2026): a search box, category chips (the main
/// menu a command is in) with counts, the list grouped by category while nothing is typed and ranked by relevance while
/// something is, tinted icon tiles, the command's id and shortcut, a footer with the keys and the count.
/// ↑ / ↓ / PgUp / PgDn choose, Tab / Shift+Tab change the category, Enter or a double click takes it, Esc clears, then cancels.
/// </summary>
public sealed class CommandPickerDialog : Window
{
    /// <summary>A command of the list.</summary>
    public sealed record Entry(string Name, string Description)
    {
        /// <summary>Its shortcut ("Ctrl+Shift+P"), if it has one.</summary>
        public string? Gesture { get; init; }
    }

    /// <summary>The commands to choose from (set by the main window's view model).</summary>
    public static Func<IReadOnlyList<Entry>>? Source { get; set; }

    /// <summary>Command → the main menu it is in (set by the main window; the categories of the list).</summary>
    public static Func<IReadOnlyDictionary<string, string>>? Categories { get; set; }

    private const string UserCategory = "User commands";
    private const string OtherCategory = "Other";

    /// <summary>The categories in the main menu's order; others come between these and the user's commands.</summary>
    private static readonly string[] s_order =
        ["Files", "Edit", "Mark", "Commands", "Connection", "Show", "Configuration", "Tools", "Start", "Help", UserCategory, OtherCategory];

    private sealed record Item(Entry Entry, string Category, string Title);

    private readonly List<Item> _all;
    private readonly List<string> _categories;
    private readonly TextBox _search = new() { Classes = { "palettebox" }, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly Border _searchFrame;
    private readonly Button _clear;
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private readonly StackPanel _list = new() { Margin = new Thickness(8, 4, 8, 8) };
    private readonly ScrollViewer _scroll;
    private readonly TextBlock _count = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
    private readonly Button _ok;
    private readonly List<(Item Item, Border Row)> _rows = [];
    private string? _category; // null: all
    private int _active;

    public CommandPickerDialog(string? current = null)
    {
        Title = "Choose a command";
        Width = 720;
        Height = 680;
        MinWidth = 460;
        MinHeight = 360;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        this[!BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");

        var menus = Categories?.Invoke() ?? new Dictionary<string, string>();
        _all = [.. (Source?.Invoke() ?? []).Select(e => new Item(e, CategoryOf(e.Name, menus), TitleOf(e)))];
        _categories = [.. _all.Select(i => i.Category).Distinct(StringComparer.Ordinal).OrderBy(Rank).ThenBy(c => c, StringComparer.CurrentCulture)];

        // the header
        var heading = new TextBlock { Text = "Choose a command", FontSize = 15, FontWeight = FontWeight.SemiBold };
        var subtitle = new TextBlock { Text = "Assign a built-in command to a button, menu item or shortcut", FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
        subtitle[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        var header = new StackPanel { Margin = new Thickness(20, 16, 16, 0), Children = { heading, subtitle } };

        // the search box: an icon, the text, a clear button
        _search.PlaceholderText = "Search by name, description or command ID…"; // translated by the TextBox hook
        var glass = Glyph("MiSearch", 18);
        glass.Opacity = 0.6;
        glass.Margin = new Thickness(0, 0, 10, 0);
        _clear = new Button { Classes = { "flat" }, Width = 24, Height = 24, Padding = new Thickness(0), IsVisible = false, Focusable = false, Background = Brushes.Transparent, Content = Glyph("MiX", 12) };
        ToolTip.SetTip(_clear, "Clear search");
        _clear.Click += (_, _) =>
        {
            _search.Text = string.Empty;
            _search.Focus();
        };
        var input = new DockPanel { Margin = new Thickness(12, 0) };
        DockPanel.SetDock(glass, Dock.Left);
        DockPanel.SetDock(_clear, Dock.Right);
        input.Children.AddRange([glass, _clear, _search]);
        _searchFrame = new Border
        {
            Height = 46,
            Margin = new Thickness(16, 14, 16, 0),
            CornerRadius = new CornerRadius(11),
            BorderThickness = new Thickness(1),
            Child = input,
        };
        _searchFrame[!Border.BackgroundProperty] = new DynamicResourceExtension("NcSurface2Brush");
        FrameFocus(false);
        _search.GotFocus += (_, _) => FrameFocus(true);
        _search.LostFocus += (_, _) => FrameFocus(false);
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
            {
                _active = 0;
                Render();
                _scroll!.Offset = default;
            }
        };

        // the category chips
        var chips = new ScrollViewer
        {
            Content = _chips,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Margin = new Thickness(16, 12, 16, 4),
        };

        // the list
        _scroll = new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        // the footer: the keys, the count, Cancel and OK
        var hints = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Orientation = Orientation.Horizontal };
        hints.Children.Add(Hint(["↑", "↓"], "navigate"));
        hints.Children.Add(Hint(["Tab"], "category"));
        _count.Margin = new Thickness(0, 0, 14, 0);
        _count[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        hints.Children.Add(_count);
        var cancel = new Button { Content = "Cancel", Classes = { "dialog" }, Focusable = false };
        cancel.Click += (_, _) => Close();
        var okText = new TextBlock { Text = "OK", VerticalAlignment = VerticalAlignment.Center };
        var enter = KeyCap("↵", 18, 10.5);
        enter.Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
        enter.BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        if (enter.Child is TextBlock enterText)
        {
            enterText.Foreground = Brushes.White;
        }
        _ok = new Button
        {
            IsDefault = true,
            Classes = { "dialog" },
            Focusable = false,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { okText, enter } },
        };
        _ok.Click += (_, _) => Choose();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { cancel, _ok } };
        var footerContent = new DockPanel { Margin = new Thickness(16, 12) };
        DockPanel.SetDock(buttons, Dock.Right);
        footerContent.Children.AddRange([buttons, hints]);
        var footer = new Border { Child = footerContent, BorderThickness = new Thickness(0, 1, 0, 0) };
        footer[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcMwStrokeBrush");

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(_searchFrame, Dock.Top);
        DockPanel.SetDock(chips, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([header, _searchFrame, chips, footer, _scroll]);
        Content = root;

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        ActualThemeVariantChanged += (_, _) => Render();

        RenderChips();
        Render();
        // the command already in the field is selected (its name without parameters)
        var name = (current ?? string.Empty).Trim().TrimStart('*').Split(' ', 2)[0];
        if (Shown.ToList().FindIndex(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var index)
        {
            SelectedIndex = index;
            Opened += (_, _) => _rows[index].Row.BringIntoView();
        }
        Opened += (_, _) => _search.Focus();
    }

    /// <summary>The command chosen; null when cancelled.</summary>
    public string? Result { get; private set; }

    /// <summary>The commands shown with the search and the category, in their order (tests).</summary>
    public IReadOnlyList<Entry> Shown => [.. _rows.Select(r => r.Item.Entry)];

    /// <summary>The categories of the chips, in their order (tests).</summary>
    public IReadOnlyList<string> CategoryNames => _categories;

    /// <summary>The category shown; null: all (tests).</summary>
    public string? Category
    {
        get => _category;
        set
        {
            _category = value;
            _active = 0;
            RenderChips();
            Render();
        }
    }

    public string SearchText
    {
        get => _search.Text ?? string.Empty;
        set => _search.Text = value; // renders
    }

    public int SelectedIndex
    {
        get => _rows.Count == 0 ? -1 : _active;
        set
        {
            if (_rows.Count > 0)
            {
                _active = Math.Clamp(value, 0, _rows.Count - 1);
                MarkActive();
            }
        }
    }

    /// <summary>Opens the list over <paramref name="owner"/> and returns the command chosen (null: cancelled).</summary>
    public static async Task<string?> PickAsync(Window owner, string? current = null)
    {
        var dialog = new CommandPickerDialog(current);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    /// <summary>A "Command..." button that puts the chosen command into <paramref name="box"/>.</summary>
    public static Button ButtonFor(TextBox box)
    {
        var button = new Button { Content = "Command..." };
        ToolTip.SetTip(button, "Choose a command from the list");
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button) is Window owner && await PickAsync(owner, box.Text) is { } command)
            {
                box.Text = command;
            }
        };
        return button;
    }

    /// <summary>Takes the selected command (Enter, double click, OK).</summary>
    public void Choose()
    {
        if (SelectedIndex >= 0)
        {
            Result = _rows[_active].Item.Entry.Name;
            Close();
        }
    }

    // ---------------------------------------------------------------- the categories

    private static string CategoryOf(string name, IReadOnlyDictionary<string, string> menus) =>
        menus.GetValueOrDefault(name) is { Length: > 0 } menu ? menu
        : name.StartsWith("uc_", StringComparison.OrdinalIgnoreCase) ? UserCategory
        : OtherCategory;

    private static int Rank(string category) => Array.IndexOf(s_order, category) switch
    {
        >= 0 and var known when known >= s_order.Length - 2 => known + 100, // the user's commands and the rest last
        >= 0 and var known => known,
        _ => 50,
    };

    private static string TitleOf(Entry entry) => string.IsNullOrWhiteSpace(entry.Description) ? entry.Name : Localizer.T(entry.Description);

    private bool IsDark => ActualThemeVariant == ThemeVariant.Dark;

    /// <summary>The tint of a category (its dot and icon tiles), as in the template, for the light or the dark theme.</summary>
    private Color Tint(string category)
    {
        var (light, dark) = category switch
        {
            "Files" or "Start" => ("#2563eb", "#4c8dff"),
            "Edit" => ("#0f9a8a", "#2bb3a3"),
            "Mark" or UserCategory => ("#7c4ddb", "#a07cf5"),
            "Commands" => ("#dc3c3d", "#f06363"),
            "Connection" => ("#cc3f82", "#e86aa6"),
            "Show" => ("#1f9d55", "#3fbf73"),
            "Tools" => ("#c98310", "#f0a83c"),
            _ => ("#5f6676", "#8b92a3"),
        };
        return Color.Parse(IsDark ? dark : light);
    }

    // ---------------------------------------------------------------- the search

    /// <summary>Every word must be in the title, the id or the description; one at the start of the title counts most.</summary>
    private static int Score(Item item, IReadOnlyList<string> words)
    {
        if (words.Count == 0)
        {
            return 1;
        }
        var score = 0;
        var name = item.Entry.Name;
        var bare = name.Length > 3 && name[2] == '_' ? name[3..] : name; // without nc_ / uc_
        foreach (var word in words)
        {
            var title = item.Title;
            if (name.Equals(word, StringComparison.OrdinalIgnoreCase) || bare.Equals(word, StringComparison.OrdinalIgnoreCase))
            {
                score += 8; // the command's own id, also in another language
            }
            else if (title.StartsWith(word, StringComparison.CurrentCultureIgnoreCase))
            {
                score += 6;
            }
            else if (title.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(w => w.StartsWith(word, StringComparison.CurrentCultureIgnoreCase)))
            {
                score += 4;
            }
            else if (title.Contains(word, StringComparison.CurrentCultureIgnoreCase))
            {
                score += 3;
            }
            else if (bare.StartsWith(word, StringComparison.OrdinalIgnoreCase) || name.StartsWith(word, StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
            else if (name.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                score += 1;
            }
            else if (item.Entry.Description.Contains(word, StringComparison.CurrentCultureIgnoreCase))
            {
                score += 1; // the English description in another language
            }
            else
            {
                return 0;
            }
        }
        return score;
    }

    private IReadOnlyList<string> Words => SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ---------------------------------------------------------------- drawing

    private void RenderChips()
    {
        _chips.Children.Clear();
        _chips.Children.Add(Chip(null, Localizer.T("All"), _all.Count));
        foreach (var category in _categories)
        {
            _chips.Children.Add(Chip(category, Localizer.T(category), _all.Count(i => i.Category == category)));
        }
    }

    private Button Chip(string? category, string label, int count)
    {
        var on = category == _category;
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (category is not null)
        {
            content.Children.Add(new Ellipse { Width = 7, Height = 7, Fill = new SolidColorBrush(Tint(category)), VerticalAlignment = VerticalAlignment.Center });
        }
        content.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.Medium, Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center });
        var number = new TextBlock { Text = count.ToString(CultureInfo.CurrentCulture), FontSize = 12, Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center, Opacity = on ? 0.6 : 1 };
        if (!on)
        {
            number[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        }
        content.Children.Add(number);
        var chip = new Button
        {
            Classes = { "flat" },
            Focusable = false,
            Padding = new Thickness(10, 5),
            CornerRadius = new CornerRadius(999),
            BorderThickness = new Thickness(1),
            Content = content,
            Tag = category,
        };
        if (on)
        {
            chip[!TemplatedControl.BackgroundProperty] = new DynamicResourceExtension("NcTextBrush");
            chip[!TemplatedControl.BorderBrushProperty] = new DynamicResourceExtension("NcTextBrush");
            chip[!TemplatedControl.ForegroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        }
        else
        {
            chip.Background = Brushes.Transparent;
            chip[!TemplatedControl.BorderBrushProperty] = new DynamicResourceExtension("NcMwStrokeBrush");
            chip[!TemplatedControl.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        }
        chip.Click += (_, _) =>
        {
            Category = category;
            _search.Focus();
        };
        return chip;
    }

    private void Render()
    {
        var words = Words;
        _clear.IsVisible = SearchText.Length > 0;
        var matched = _all.Where(i => _category is null || i.Category == _category)
            .Select(i => (Item: i, Score: Score(i, words)))
            .Where(m => m.Score > 0)
            .ToList();

        _list.Children.Clear();
        _rows.Clear();
        if (words.Count > 0)
        {
            // searching: one list, the best matches first
            var ranked = matched.OrderByDescending(m => m.Score).ThenBy(m => m.Item.Title, StringComparer.CurrentCulture).ToList();
            if (ranked.Count > 0)
            {
                _list.Children.Add(GroupLabel(Localizer.T("Best matches")));
            }
            foreach (var (item, _) in ranked)
            {
                AddRow(item, words);
            }
        }
        else
        {
            // browsing: by category, by title inside
            foreach (var category in _categories)
            {
                var group = matched.Where(m => m.Item.Category == category).Select(m => m.Item).OrderBy(i => i.Title, StringComparer.CurrentCulture).ToList();
                if (group.Count == 0)
                {
                    continue;
                }
                _list.Children.Add(GroupLabel(Localizer.T(category)));
                foreach (var item in group)
                {
                    AddRow(item, words);
                }
            }
        }

        if (_rows.Count == 0)
        {
            var nothing = new TextBlock
            {
                Text = Localizer.T(string.Format(CultureInfo.InvariantCulture, "No commands match “{0}”", SearchText.Trim())),
                FontWeight = FontWeight.Medium,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                Classes = { "noloc" },
            };
            nothing[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
            var tip = new TextBlock { Text = "Try another word, or a command ID such as nc_Copy", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            tip[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
            _list.Children.Add(new StackPanel { Margin = new Thickness(16, 56), Children = { nothing, tip } });
        }

        _active = Math.Clamp(_active, 0, Math.Max(0, _rows.Count - 1));
        _count.Text = Localizer.T(string.Format(CultureInfo.InvariantCulture, "{0} of {1} commands", _rows.Count, _all.Count));
        _ok.IsEnabled = _rows.Count > 0;
        MarkActive();
    }

    private static TextBlock GroupLabel(string text)
    {
        var label = new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeight.Medium, Margin = new Thickness(12, 12, 12, 6), Classes = { "noloc" } };
        label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        return label;
    }

    private void AddRow(Item item, IReadOnlyList<string> words)
    {
        var index = _rows.Count;
        var tint = Tint(item.Category);

        // the icon on a tile of its category's tint
        Control icon = Services.MenuIcons.Create(item.Entry.Name) is { } glyph ? glyph : Glyph("MiKeyboard", 18, tint);
        icon.Width = 18;
        icon.Height = 18;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromArgb(0x26, tint.R, tint.G, tint.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x38, tint.R, tint.G, tint.B)),
            Child = icon,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
        };

        // the title and the command's id below it, the words found highlighted
        var title = new TextBlock { FontSize = 14, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        Highlight(title, item.Title, words);
        var id = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        id[!TextBlock.FontFamilyProperty] = new DynamicResourceExtension("NcMonoFont");
        id[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        Highlight(id, item.Entry.Name, words);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, id } };

        // the shortcut on the right
        var keys = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        if (item.Entry.Gesture is { Length: > 0 } gesture)
        {
            foreach (var key in gesture.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                keys.Children.Add(KeyCap(key, 20, 11));
            }
        }

        var content = new DockPanel { Margin = new Thickness(12, 9) };
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(keys, Dock.Right);
        content.Children.AddRange([tile, keys, texts]);
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 11), HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
        bar[!Border.BackgroundProperty] = new DynamicResourceExtension("NcAccentBrush");
        var row = new Border
        {
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            Child = new Panel { Children = { content, bar } },
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        row.PointerMoved += (_, _) =>
        {
            if (_active != index)
            {
                SelectedIndex = index;
            }
        };
        row.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                return;
            }
            e.Handled = true;
            SelectedIndex = index;
            if (e.ClickCount >= 2)
            {
                Choose();
            }
            else
            {
                _search.Focus();
            }
        };
        _rows.Add((item, row));
        _list.Children.Add(row);
    }

    private void MarkActive()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i].Row;
            var on = i == _active;
            if (on)
            {
                row[!Border.BackgroundProperty] = new DynamicResourceExtension("NcMwAccentSoftBrush");
            }
            else
            {
                row.Background = Brushes.Transparent;
            }
            if (row.Child is Panel { Children: [_, Border bar] })
            {
                bar.IsVisible = on;
            }
        }
        if (_active < _rows.Count)
        {
            _rows[_active].Row.BringIntoView();
        }
    }

    private void FrameFocus(bool focused)
    {
        _searchFrame[!Border.BorderBrushProperty] = new DynamicResourceExtension(focused ? "NcAccentBrush" : "NcMwStrokeBrush");
    }

    /// <summary>The first place of each word in <paramref name="text"/> drawn in the accent color.</summary>
    private static void Highlight(TextBlock block, string text, IReadOnlyList<string> words)
    {
        var marks = new bool[text.Length];
        foreach (var word in words)
        {
            var at = text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
            for (var k = at; at >= 0 && k < Math.Min(text.Length, at + word.Length); k++)
            {
                marks[k] = true;
            }
        }
        if (!marks.Contains(true))
        {
            block.Text = text;
            return;
        }
        var inlines = new InlineCollection();
        var start = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (i < text.Length && marks[i] == marks[start])
            {
                continue;
            }
            var run = new Run(text[start..i]);
            if (marks[start])
            {
                run[!TextElement.ForegroundProperty] = new DynamicResourceExtension("NcAccentBrush");
                run.FontWeight = FontWeight.SemiBold;
            }
            inlines.Add(run);
            start = i;
        }
        block.Inlines = inlines;
    }

    private static PathIcon Glyph(string key, double size, Color? color = null)
    {
        var icon = new PathIcon { Width = size, Height = size };
        if (Application.Current?.TryFindResource(key, out var data) == true && data is Geometry geometry)
        {
            icon.Data = geometry;
        }
        if (color is { } c)
        {
            icon.Foreground = new SolidColorBrush(c);
        }
        return icon;
    }

    private static Border KeyCap(string key, double height, double fontSize)
    {
        var cap = new Border
        {
            MinWidth = height,
            Height = height,
            Padding = new Thickness(5, 0),
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1, 1, 1, 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Text = key, FontSize = fontSize, FontWeight = FontWeight.Medium, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } },
        };
        cap.Child[!TextBlock.FontFamilyProperty] = new DynamicResourceExtension("NcMonoFont");
        cap[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcMwStrokeBrush");
        cap[!Border.BackgroundProperty] = new DynamicResourceExtension("NcFieldBrush");
        cap.Child[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        return cap;
    }

    private static StackPanel Hint(string[] keys, string text)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        foreach (var key in keys)
        {
            hint.Children.Add(KeyCap(key, 19, 10.5));
        }
        var label = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcFaintBrush");
        hint.Children.Add(label);
        return hint;
    }

    // ---------------------------------------------------------------- keys

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                SelectedIndex = _active + 1;
                break;
            case Key.Up:
                SelectedIndex = _active - 1;
                break;
            case Key.PageDown:
                SelectedIndex = _active + 8;
                break;
            case Key.PageUp:
                SelectedIndex = _active - 8;
                break;
            case Key.Home when SearchText.Length == 0:
                SelectedIndex = 0;
                break;
            case Key.End when SearchText.Length == 0:
                SelectedIndex = _rows.Count - 1;
                break;
            case Key.Enter:
                Choose();
                break;
            case Key.Tab:
                var order = new List<string?> { null };
                order.AddRange(_categories);
                var at = order.IndexOf(_category);
                Category = order[(at + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? order.Count - 1 : 1)) % order.Count];
                _search.Focus();
                break;
            case Key.Escape:
                if (SearchText.Length > 0)
                {
                    SearchText = string.Empty;
                }
                else
                {
                    Close();
                }
                break;
            default:
                return; // typing goes to the search box
        }
        e.Handled = true;
    }
}
