using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using NextCommander.App.ViewModels;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using NextCommander.Core.Config;

namespace NextCommander.App.Controls;

/// <summary>
/// The macOS look's unified title bar and toolbar (phase 2; the template docs/plans/macos-look-template.html): the
/// window's own buttons at the left (drawn by macOS), back / forward, the active panel's folder with its side and item
/// count, the view modes, copy / move / new folder / delete, a filter box for the active panel and the command palette.
/// The bar is the window's title bar: an empty place drags the window, its controls take clicks.
/// </summary>
public sealed class MacToolbar : Border
{
    /// <summary>The height of the bar (the window's title bar height hint).</summary>
    public const double BarHeight = 52;

    /// <summary>The height with the function keys as icon and text (Finder's "Icon and Text" toolbar).</summary>
    public const double KeysBarHeight = 64;

    /// <summary>Below this width the keys' names go and their key caps stay.</summary>
    private const double CompactWidth = 1180;

    /// <summary>The filter box's width, and while it has the focus (user's request, 12 December 2026).</summary>
    private const double SearchWidth = 220, SearchFocusedWidth = 320;

    /// <summary>Room for the window's own buttons (close, minimize, zoom).</summary>
    private const double LightsWidth = 78;

    private readonly MainWindowViewModel _vm;
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 13.5, Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _side = new() { FontSize = 11 };
    private readonly TextBlock _count = new() { FontSize = 11 };
    private readonly TextBox _search;
    private readonly Button _full;
    private readonly Button _brief;
    private readonly Button _thumbs;
    private readonly Button _quick;
    private readonly Image _folderIcon = new() { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };

    /// <summary>
    /// The icon's place beside the folder's name: it opens and fades in as Finder's does (user's request, 13 December
    /// 2026), closes again when the mouse leaves.
    /// </summary>
    private readonly Border _folderIconSlot = new()
    {
        Width = 0,
        Opacity = 0,
        ClipToBounds = true,
        VerticalAlignment = VerticalAlignment.Center,
        Transitions =
        [
            new Avalonia.Animation.DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(180), Easing = new Avalonia.Animation.Easings.CubicEaseOut() },
            new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(220) },
        ],
    };

    private const double FolderIconSlotWidth = 24;
    private readonly Button _sidebar;
    private readonly Border _lead;

    /// <summary>The assistant's button (shown while the AI and its assistant are on; user's request, 12 December 2026).</summary>
    private readonly Button _ai;

    private readonly Border _aiCapsule;
    private readonly List<Border> _capsules = [];
    private PanelViewModel? _panel;
    private bool _settingSearch;
    private readonly List<KeyButton> _keys = [];
    private bool _shift;
    private bool _compact;

    /// <summary>The function keys are in the bar (<see cref="Core.Config.AppSettings.MacToolbarKeys"/> when it was made).</summary>
    public bool ShowsKeys { get; }

    /// <summary>One function key of the bar: its command, and the one it runs while Shift is held (if any).</summary>
    private sealed record KeySpec(string Command, string Label, string Icon, string? ShiftCommand = null, string? ShiftLabel = null, bool Danger = false,
        Func<MainWindowViewModel, bool>? IsOn = null);

    private sealed class KeyButton(KeySpec spec, Button button, TextBlock cap, TextBlock label, Border glyph)
    {
        public KeySpec Spec { get; } = spec;
        public Button Button { get; } = button;
        public TextBlock Cap { get; } = cap;
        public TextBlock Label { get; } = label;
        public Border Glyph { get; } = glyph;
    }

    /// <summary>
    /// The commands the bar can hold (<see cref="MacToolbarLayout"/>): F3 … F8 as the classic function key row has them
    /// (Shift gives the keys' Shift commands), the terminal and hidden files pressed while on, and the ones added later
    /// (user's request, 20 December 2026).
    /// </summary>
    private static readonly Dictionary<string, KeySpec> s_commands = new KeySpec[]
    {
        new("nc_List", "View", Icons.View),
        new("nc_Edit", "Edit", Icons.Edit, "nc_EditNewFile", "New file"),
        new("nc_Copy", "Copy", Icons.Copy),
        new("nc_RenMov", "Move", Icons.Move, "nc_RenameOnly", "Rename"),
        new("nc_MkDir", "New folder", Icons.NewFolder, "nc_MkDirInTarget", "Folder in other panel"),
        new("nc_Delete", "Delete", Icons.Trash, "nc_DeletePermanent", "Delete permanently", Danger: true),
        new("nc_ToggleTerminal", "Terminal", Icons.Terminal, IsOn: vm => vm.IsTerminalOpen),
        new("nc_SwitchHidSys", "Hidden", Icons.Hidden, IsOn: vm => vm.Settings.ShowHidden),
        new("nc_Share", "Share", Icons.Share),
        new("nc_QuickOpen", "Quick open", Icons.QuickOpen),
        new("nc_ClipboardHistory", "Clipboard", Icons.Clipboard),
        new("nc_SearchFor", "Find", Icons.FindFiles),
        new("nc_OpenNewTab", "New tab", Icons.NewTab),
        new("nc_SyncDirs", "Synchronize", Icons.Sync),
        new("nc_DiskCleanup", "Clean up", Icons.Cleanup),
        new("nc_SyncChangeDir", "Browse together", Icons.SyncBrowse, IsOn: vm => vm.IsSyncChangeDir),
    }.ToDictionary(k => k.Command);

    /// <summary>The name an item has in the customize window.</summary>
    internal static string ItemLabel(string id) => id switch
    {
        MacToolbarLayout.Views => "View",
        MacToolbarLayout.Search => "Search",
        MacToolbarLayout.Space => "Space",
        "nc_ToggleAssistant" => "Assistant",
        "nc_CommandPalette" => "Command palette",
        "nc_List" => "View file",
        _ => s_commands.TryGetValue(id, out var spec) ? spec.Label : id,
    };

    /// <summary>The glyph an item is drawn with (16 × 16 path data).</summary>
    internal static string ItemIcon(string id) => id switch
    {
        MacToolbarLayout.Views => Icons.Thumbs,
        MacToolbarLayout.Search => Icons.Search,
        MacToolbarLayout.Space => Icons.Space,
        "nc_ToggleAssistant" => Icons.Assistant,
        "nc_CommandPalette" => Icons.More,
        _ => s_commands.TryGetValue(id, out var spec) ? spec.Icon : Icons.More,
    };

    /// <summary>An item's glyph as a control (the customize window's items).</summary>
    internal static Control ItemGlyph(string id, double size) => Glyph(ItemIcon(id), size, default);

    /// <summary>The items the bar was made with (made again when they change).</summary>
    public IReadOnlyList<string> Items { get; }

    public MacToolbar(MainWindowViewModel vm)
    {
        _vm = vm;
        ShowsKeys = vm.Settings.MacToolbarKeys;
        Items = MacToolbarLayout.Of(vm.Settings);
        Height = ShowsKeys ? KeysBarHeight : BarHeight;
        BorderThickness = new Thickness(0, 0, 0, 1);
        this[!BackgroundProperty] = this.GetResourceObservable("FmToolBarBrush").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("NcMwStrokeBrush").ToBinding();
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);

        // the view modes and Quick View (user's request, 12 December 2026), a little larger than the other tools
        _full = Tool("Full view", Icons.Full, "nc_SrcLong", large: true);
        _brief = Tool("Brief view", Icons.Brief, "nc_SrcShort", large: true);
        _quick = Tool("Quick view", Icons.QuickView, "nc_QuickView", large: true);
        _thumbs = Tool("Thumbnails", Icons.Thumbs, "nc_SrcThumbs", large: true);
        _sidebar = Tool("Sidebar", Icons.Sidebar, "nc_ToggleSidebar");
        _ai = Tool("Assistant", Icons.Assistant, "nc_ToggleAssistant");
        _aiCapsule = Capsule(_ai);
        _search = new TextBox
        {
            Width = SearchWidth,
            Height = 30,
            MinHeight = 30,
            CornerRadius = new CornerRadius(15),
            Padding = new Thickness(4, 0, 10, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            PlaceholderText = "Filter or search",
            InnerLeftContent = Glyph(Icons.Search, 14, new Thickness(10, 0, 0, 0)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationName(_search, "Filter or search");
        WindowDecorationProperties.SetElementRole(_search, WindowDecorationsElementRole.User);
        // the property, not TextChanged: that one comes late (a later dispatcher turn)
        _search.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty && !_settingSearch && _panel is not null)
            {
                _panel.Filter = _search.Text;
            }
        };
        _search.KeyDown += OnSearchKeyDown;
        // wider while typed in, back when the focus leaves (user's request, 12 December 2026)
        _search.Transitions = [new Avalonia.Animation.DoubleTransition { Property = WidthProperty, Duration = TimeSpan.FromMilliseconds(160) }];
        _search.GotFocus += (_, _) => _search.Width = SearchFocusedWidth;
        _search.LostFocus += (_, _) => _search.Width = SearchWidth;

        var title = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
            Children =
            {
                _title,
                new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0.65, Children = { _side, new TextBlock { Text = " · ", FontSize = 11, Classes = { "noloc" } }, _count } },
            },
        };
        // the folder's name (user's request, 12 December 2026): the mouse over it or a click shows the folder's icon
        // beside it until the mouse leaves, a right click the folders up to the computer as a menu, as in Finder
        var titleArea = new Border
        {
            Background = Brushes.Transparent,
            // only the name and its icon take the clicks (user's report, 13 December 2026: it filled the bar's empty part,
            // so a right click anywhere there opened the folders' menu)
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _folderIconSlot, title } },
        };
        WindowDecorationProperties.SetElementRole(titleArea, WindowDecorationsElementRole.User);
        titleArea.PointerPressed += OnTitlePressed;
        titleArea.PointerEntered += (_, _) => ShowFolderIcon();
        _folderIconSlot.Child = _folderIcon;
        titleArea.PointerExited += (_, _) => HideFolderIcon();

        // the sidebar's button: after the window's buttons, or at the sidebar's right edge while the sidebar is shown
        _lead = new Border
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
            Child = Capsule(_sidebar),
        };
        DockPanel.SetDock(_lead, Dock.Left);
        // back / forward and the folder: the start of the bar over the panels; the folder shortened when the room is short
        var nav = Capsule(Tool("Back", Icons.Back, "nc_GoBack"), Tool("Forward", Icons.Forward, "nc_GoForward"));
        nav.Margin = new Thickness(0, 0, 4, 0);
        DockPanel.SetDock(nav, Dock.Left);
        title.Margin = new Thickness(6, 0, 12, 0);
        var left = new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            ClipToBounds = true,
            Children = { nav, titleArea },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AddItems(right);
        DockPanel.SetDock(right, Dock.Right);
        Child = new DockPanel
        {
            Margin = new Thickness(LightsWidth, 0, 12, 0),
            LastChildFill = true,
            Children = { _lead, right, left },
        };

        ActualThemeVariantChanged += (_, _) =>
        {
            PaintCapsules();
            ShowKeys(); // the red of Delete follows the theme
        };
        SizeChanged += (_, e) =>
        {
            var compact = e.NewSize.Width < CompactWidth;
            if (compact != _compact)
            {
                _compact = compact;
                ShowKeys();
            }
        };
        // a right click on an empty place: Customize toolbar... and how the items show, as Finder's
        PointerPressed += OnBarPressed;
        _vm.PropertyChanged += OnVmChanged;
        Follow(_vm.ActivePanel);
        PaintCapsules();
    }

    /// <summary>Shift is held (the window tells): the keys show and run their Shift commands.</summary>
    public void SetShift(bool held)
    {
        if (held != _shift)
        {
            _shift = held;
            ShowKeys();
        }
    }

    /// <summary>The texts of the key buttons ("F5 Copy"; tests).</summary>
    internal IEnumerable<string> KeyTexts => _keys.Select(k => k.Cap.Text + " " + k.Label.Text);

    /// <summary>The stroke of each key's glyph by its command (tests: every glyph is drawn).</summary>
    internal IReadOnlyDictionary<string, IBrush?> KeyStrokes => _keys.ToDictionary(k => k.Spec.Command,
        k => k.Glyph.Child is Viewbox { Child: Avalonia.Controls.Shapes.Path path } ? path.Stroke : null);

    /// <summary>Finder's "Icon and Text" items: the command's glyph in a capsule, its key cap and name under it.</summary>
    private Control KeyGroup(IEnumerable<KeySpec> specs)
    {
        var group = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        foreach (var spec in specs)
        {
            var glyph = new Border
            {
                Width = 34,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(0.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Glyph(spec.Icon, 16, default),
            };
            var cap = new TextBlock { FontSize = 9, FontWeight = FontWeight.SemiBold, Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center };
            var capBox = new Border
            {
                Child = cap,
                Padding = new Thickness(3, 0, 3, 0),
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(0.5, 0.5, 0.5, 1.5),
                VerticalAlignment = VerticalAlignment.Center,
            };
            capBox[!Border.BorderBrushProperty] = capBox.GetResourceObservable("NcMwStrokeBrush").ToBinding();
            var label = new TextBlock { FontSize = 10.5, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                MinWidth = 52,
                Height = 54,
                Padding = new Thickness(6, 0),
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                BorderThickness = default,
                Focusable = false,
                Command = _vm.RunCommandCommand,
                Classes = { "mactb" },
                Content = new StackPanel
                {
                    Spacing = 3,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        glyph,
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, Children = { capBox, label } },
                    },
                },
            };
            WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
            _keys.Add(new KeyButton(spec, button, cap, label, glyph));
            group.Children.Add(button);
        }
        ShowKeys();
        return group;
    }

    /// <summary>The keys' commands, names and caps for the Shift state and the width (the caps from the user's own keys).</summary>
    private void ShowKeys()
    {
        foreach (var key in _keys)
        {
            var shifted = _shift && key.Spec.ShiftCommand is not null;
            var command = shifted ? key.Spec.ShiftCommand! : key.Spec.Command;
            var name = shifted ? key.Spec.ShiftLabel! : key.Spec.Label;
            key.Button.CommandParameter = command;
            key.Cap.Text = CapText(_vm.Hotkeys.GestureFor(command));
            ((Control)key.Cap.Parent!).IsVisible = key.Cap.Text.Length > 0;
            key.Label.Text = name;
            key.Label.IsVisible = !_compact;
            key.Cap[!TextBlock.ForegroundProperty] = key.Cap.GetResourceObservable(shifted ? "SystemControlHighlightAccentBrush" : "NcMutedBrush").ToBinding();
            if (key.Glyph.Child is Viewbox { Child: Avalonia.Controls.Shapes.Path path })
            {
                if (key.Spec.Danger)
                {
                    // macOS's system red (the Fluent theme has no critical brush resource: the glyph was not drawn)
                    path.Stroke = new SolidColorBrush(ActualThemeVariant == ThemeVariant.Dark ? Color.FromRgb(0xFF, 0x45, 0x3A) : Color.FromRgb(0xFF, 0x3B, 0x30));
                }
                else
                {
                    path[!Shape.StrokeProperty] = path.GetResourceObservable("FmListTextBrush").ToBinding();
                }
            }
            ToolTip.SetTip(key.Button, name);
            AutomationName(key.Button, name);
        }
        ShowSwitches();
    }

    /// <summary>The terminal and hidden files switches pressed while on.</summary>
    private void ShowSwitches()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var on = new SolidColorBrush(dark ? Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x26, 0, 0, 0));
        foreach (var key in _keys.Where(k => k.Spec.IsOn is not null))
        {
            var pressed = key.Spec.IsOn!(_vm);
            key.Glyph.Classes.Set("on", pressed);
            if (pressed)
            {
                key.Glyph.Background = on;
            }
        }
        foreach (var (button, isOn) in _switchTools)
        {
            button.Background = isOn(_vm) ? on : Brushes.Transparent;
        }
    }

    private readonly List<(Button Button, Func<MainWindowViewModel, bool> IsOn)> _switchTools = [];

    /// <summary>
    /// The items of <see cref="Items"/> into the right part of the bar: commands next to each other share a capsule (as
    /// icon and text: a group of keys), a space ends the group, two spaces leave a gap.
    /// </summary>
    private void AddItems(StackPanel right)
    {
        var run = new List<KeySpec>();
        void Flush()
        {
            if (run.Count == 0)
            {
                return;
            }
            right.Children.Add(ShowsKeys ? KeyGroup([.. run]) : IconCapsule(run));
            run.Clear();
        }
        string? previous = null;
        foreach (var id in Items)
        {
            switch (id)
            {
                case MacToolbarLayout.Space:
                    if (run.Count > 0)
                    {
                        Flush();
                    }
                    else if (previous is null or MacToolbarLayout.Space)
                    {
                        right.Children.Add(new Control { Width = 0 }); // one more gap
                    }
                    break;
                case MacToolbarLayout.Views:
                    Flush();
                    right.Children.Add(LargeCapsule(_full, _brief, _thumbs, _quick)); // Quick View last (user's request, 13 December 2026)
                    break;
                case MacToolbarLayout.Search:
                    Flush();
                    right.Children.Add(_search);
                    break;
                case "nc_ToggleAssistant":
                    Flush();
                    right.Children.Add(_aiCapsule);
                    break;
                case "nc_CommandPalette":
                    Flush();
                    right.Children.Add(Capsule(Tool("Command palette", Icons.More, "nc_CommandPalette")));
                    break;
                default:
                    if (s_commands.TryGetValue(id, out var spec))
                    {
                        run.Add(spec);
                    }
                    break;
            }
            previous = id;
        }
        Flush();
        if (_keys.Count == 0)
        {
            ShowSwitches();
        }
    }

    /// <summary>Commands as icons in a capsule (the toolbar without names); the switches pressed while on.</summary>
    private Border IconCapsule(IEnumerable<KeySpec> specs)
    {
        var tools = specs.Select(spec =>
        {
            var button = Tool(spec.Label, spec.Icon, spec.Command);
            if (spec.IsOn is not null)
            {
                _switchTools.Add((button, spec.IsOn));
            }
            return (Control)button;
        }).ToArray();
        return Capsule(tools);
    }

    /// <summary>The bar's own menu (a right click where no control is): Customize toolbar..., icon and text or icon only.</summary>
    private void OnBarPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed || e.Source is Control source && source.FindAncestorOfType<Button>(includeSelf: true) is not null
            || e.Source is Control inBox && inBox.FindAncestorOfType<TextBox>(includeSelf: true) is not null)
        {
            return;
        }
        e.Handled = true;
        BarMenu().Open(this);
    }

    /// <summary>The bar's own menu (tests open it too).</summary>
    internal ContextMenu BarMenu()
    {
        var customize = new MenuItem { Header = "Customize toolbar...", Icon = Services.MenuIcons.Create("nc_CustomizeToolbar") };
        customize.Click += (_, _) => _vm.CustomizeToolbar();
        MenuItem Mode(string header, bool keys)
        {
            var item = new MenuItem { Header = header, ToggleType = MenuItemToggleType.Radio, IsChecked = ShowsKeys == keys };
            item.Click += (_, _) => _vm.SetMacToolbar(Items, keys);
            return item;
        }
        return new ContextMenu
        {
            ItemsSource = new Control[] { customize, new Separator(), Mode("Icon and text", true), Mode("Icon only", false) },
            Placement = PlacementMode.Pointer,
        };
    }

    /// <summary>A key as its cap shows it: "F5", "⇧F4", "⌥F7" (empty when the command has no key).</summary>
    internal static string CapText(string? gesture) => gesture is null ? string.Empty
        : gesture.Replace("Shift+", "⇧", StringComparison.Ordinal).Replace("Alt+", "⌥", StringComparison.Ordinal)
            .Replace("Ctrl+", "⌃", StringComparison.Ordinal).Replace("OemTilde", "`", StringComparison.Ordinal);

    /// <summary>Puts the focus into the filter box (⌘F in the macOS look).</summary>
    public void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>Stops following the view model (the bar is thrown away).</summary>
    /// <summary>
    /// Finder's places (user's request, 12 December 2026): while the sidebar is shown (its full width given) the sidebar's
    /// button sits at the sidebar's right edge and back / forward with the folder start right over the panels; else
    /// the button follows the window's buttons.
    /// </summary>
    public void SetSidebarWidth(double? width)
    {
        if (width is { } w && w > LightsWidth)
        {
            _lead.Width = w - LightsWidth;
            _lead.Margin = new Thickness(0, 0, 12, 0);
            _lead.HorizontalAlignment = HorizontalAlignment.Left;
            ((Control)_lead.Child!).HorizontalAlignment = HorizontalAlignment.Right;
            ((Control)_lead.Child!).Margin = new Thickness(0, 0, 10, 0);
        }
        else
        {
            _lead.ClearValue(WidthProperty);
            _lead.Margin = new Thickness(0, 0, 10, 0);
            ((Control)_lead.Child!).HorizontalAlignment = HorizontalAlignment.Left;
            ((Control)_lead.Child!).Margin = default;
        }
    }

    /// <summary>The sidebar button's place in the bar (tests).</summary>
    internal Control SidebarButton => _sidebar;

    /// <summary>
    /// While the sidebar is shown the window draws the bar's colors (the sidebar's tint above it, the bar's color and
    /// line beside it), so the bar itself is see-through; else it draws them itself.
    /// </summary>
    public void SetOverSidebar(bool over)
    {
        if (over)
        {
            Background = Brushes.Transparent;
            BorderThickness = default;
        }
        else
        {
            this[!BackgroundProperty] = this.GetResourceObservable("FmToolBarBrush").ToBinding();
            BorderThickness = new Thickness(0, 0, 0, 1);
        }
    }

    public void Release()
    {
        _vm.PropertyChanged -= OnVmChanged;
        Follow(null);
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.ActivePanel) or nameof(MainWindowViewModel.ActiveSide))
        {
            Follow(_vm.ActivePanel);
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.AssistantAvailable) or nameof(MainWindowViewModel.AssistantOpen))
        {
            ShowAssistant();
            PaintCapsules();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.IsQuickViewActive))
        {
            _quick.Classes.Set("on", _vm.IsQuickViewActive);
            PaintCapsules();
        }
        else if (e.PropertyName is nameof(MainWindowViewModel.IsTerminalOpen) or nameof(MainWindowViewModel.IsSyncChangeDir))
        {
            PaintCapsules();
        }
        else if (e.PropertyName == nameof(MainWindowViewModel.ShowMacSidebar))
        {
            Show();
        }
    }

    private void Follow(PanelViewModel? panel)
    {
        if (ReferenceEquals(panel, _panel))
        {
            return;
        }
        if (_panel is not null)
        {
            _panel.PropertyChanged -= OnPanelChanged;
        }
        _panel = panel;
        if (_panel is not null)
        {
            _panel.PropertyChanged += OnPanelChanged;
        }
        Show();
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PanelViewModel.Title) or nameof(PanelViewModel.StatusText) or nameof(PanelViewModel.ViewMode)
            or nameof(PanelViewModel.Filter) or nameof(PanelViewModel.CurrentPath) or nameof(PanelViewModel.VirtualTitle))
        {
            Show();
        }
    }

    private void Show()
    {
        if (_panel is null)
        {
            return;
        }
        // a list in the panel (Recent, search results) by its own name, not as "[folder]" (user's report, 12 December 2026)
        _title.Text = _panel.VirtualTitle ?? _panel.Title;
        if (FolderIconShown)
        {
            ShowFolderIcon(); // another folder while the mouse is over the name
        }
        _side.Text = ReferenceEquals(_vm.ActiveSide, _vm.RightSide) ? "Right panel" : "Left panel";
        _count.Text = _panel.StatusText;
        _full.Classes.Set("on", _panel.ViewMode == PanelViewMode.Full);
        _brief.Classes.Set("on", _panel.ViewMode == PanelViewMode.Brief);
        _thumbs.Classes.Set("on", _panel.ViewMode == PanelViewMode.Thumbnails);
        _quick.Classes.Set("on", _vm.IsQuickViewActive);
        _sidebar.Classes.Set("on", _vm.ShowMacSidebar);
        ShowAssistant();
        PaintCapsules();
        if (_search.Text != (_panel.Filter ?? string.Empty))
        {
            _settingSearch = true;
            _search.Text = _panel.Filter ?? string.Empty;
            _settingSearch = false;
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _search.Text = string.Empty;
            _vm.RequestPaneFocus();
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Down)
        {
            _vm.RequestPaneFocus(); // the filtered list
            e.Handled = true;
        }
    }

    private Button Tool(string tip, string icon, string command, bool large = false)
    {
        var button = new Button
        {
            Width = large ? 36 : 30,
            Height = large ? 30 : 26,
            Padding = default,
            CornerRadius = new CornerRadius(large ? 15 : 13),
            Background = Brushes.Transparent,
            BorderThickness = default,
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Glyph(icon, large ? 18 : 16, default),
            Command = _vm.RunCommandCommand,
            CommandParameter = command,
            Classes = { "mactb" },
        };
        ToolTip.SetTip(button, tip);
        AutomationName(button, tip);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        return button;
    }

    private static void AutomationName(Control control, string name) =>
        Avalonia.Automation.AutomationProperties.SetName(control, name);

    private static Control Glyph(string data, double size, Thickness margin)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Width = 16,
            Height = 16,
            StrokeThickness = 1.6,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            Stretch = Stretch.None,
            IsHitTestVisible = false,
        };
        path[!Shape.StrokeProperty] = path.GetResourceObservable("FmListTextBrush").ToBinding();
        return new Viewbox { Width = size, Height = size, Margin = margin, Child = path, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    }

    private Border Capsule(params Control[] tools)
    {
        var capsule = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(15),
            Padding = new Thickness(2, 0),
            BorderThickness = new Thickness(0.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center },
        };
        foreach (var tool in tools)
        {
            ((StackPanel)capsule.Child).Children.Add(tool);
        }
        _capsules.Add(capsule);
        return capsule;
    }

    /// <summary>A capsule of the larger tools (the view modes).</summary>
    private Border LargeCapsule(params Control[] tools)
    {
        var capsule = Capsule(tools);
        capsule.Height = 34;
        capsule.CornerRadius = new CornerRadius(17);
        return capsule;
    }

    /// <summary>The folder's icon shown (left button) or the menu of the folders above it (right button).</summary>
    private void OnTitlePressed(object? sender, PointerPressedEventArgs e)
    {
        if (_panel?.CurrentPath is not { } path)
        {
            return;
        }
        ShowFolderIcon();
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            var menu = new ContextMenu { ItemsSource = PathMenuItems(path, _panel.VirtualTitle), Placement = PlacementMode.BottomEdgeAlignedLeft };
            menu.Open((Control)sender!);
        }
    }

    /// <summary>The active panel's folder's icon beside its name (hidden again when the mouse leaves).</summary>
    internal void ShowFolderIcon()
    {
        _folderIcon.Source = _panel is { VirtualTitle: null, CurrentPath: { } path } ? FolderIcon(path) : null;
        if (_folderIcon.Source is null)
        {
            HideFolderIcon();
            return;
        }
        _folderIconSlot.Width = FolderIconSlotWidth;
        _folderIconSlot.Opacity = 1;
    }

    private void HideFolderIcon()
    {
        _folderIconSlot.Width = 0;
        _folderIconSlot.Opacity = 0;
    }

    /// <summary>The icon is shown or opening (the value it goes to; tests).</summary>
    internal bool FolderIconShown => _folderIconSlot.GetBaseValue(WidthProperty).GetValueOrDefault() > 0;

    /// <summary>The folders from this one up to the disk, then the computer (Finder's menu of the window's title).</summary>
    internal List<MenuItem> PathMenuItems(Core.Vfs.VfsPath path, string? list = null)
    {
        var items = new List<MenuItem>();
        if (list is not null)
        {
            // a list in the panel (Recent): its name first and marked, then its folder and the ones above, which leave it
            var again = list == MainWindowViewModel.RecentFilesTitle;
            items.Add(PathItem(list, null, true, () => again ? _vm.ShowRecentFilesAsync() : Task.CompletedTask,
                Services.MenuIcons.Create(again ? "nc_ShowRecentFiles" : "nc_SearchFor")));
        }
        if (path.IsLocal && NextCommander.Platform.MacOS.ICloudDrive.Chain(path.Path) is { } icloud)
        {
            // in iCloud Drive, as Finder: its folders by their names up to "iCloud Drive", no Library above it
            for (var i = icloud.Count - 1; i >= 0; i--)
            {
                var target = Core.Vfs.VfsPath.Local(icloud[i].Path);
                var cursor = i + 1 < icloud.Count ? icloud[i + 1].Name : null;
                items.Add(PathItem(icloud[i].Name, FolderIcon(target), items.Count == 0 && list is null,
                    () => _panel?.NavigateAsync(target, cursor) ?? Task.CompletedTask));
            }
            return items;
        }
        string? child = null;
        for (var dir = path; dir is not null; dir = dir.Parent)
        {
            var target = dir;
            var cursor = child;
            var name = dir.IsLocal && dir.Path.TrimEnd('/').Length == 0 ? MacSidebar.SystemDiskName() ?? "/"
                : string.IsNullOrEmpty(dir.Name) ? dir.ToDisplayString() : dir.Name;
            items.Add(PathItem(name, FolderIcon(dir), items.Count == 0 && list is null, () => _panel?.NavigateAsync(target, cursor) ?? Task.CompletedTask));
            child = dir.Name;
        }
        if (path.IsLocal)
        {
            var computer = OperatingSystem.IsMacOS() ? Services.Icons.SystemFolderIcons.MacNamedIcon("NSComputer", 32) : null;
            items.Add(PathItem(ComputerName(), computer, false,
                () => _panel?.ChangeDriveAsync(NextCommander.Platform.DriveItem.ComputerEntry) ?? Task.CompletedTask));
        }
        return items;
    }

    private MenuItem PathItem(string name, IImage? icon, bool current, Func<Task> open, Control? iconControl = null)
    {
        var item = new MenuItem
        {
            Header = current ? "✓  " + name : name,
            Icon = iconControl ?? (icon is not null ? new Image { Source = icon, Width = 16, Height = 16 } : Services.MenuIcons.Create("hotlist.folder")),
            FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal,
            Classes = { "noloc" },
        };
        item.Click += async (_, _) =>
        {
            await open();
            _vm.RequestPaneFocus();
        };
        return item;
    }

    private static IImage? FolderIcon(Core.Vfs.VfsPath path) =>
        OperatingSystem.IsMacOS() && path.IsLocal ? Services.Icons.SystemFolderIcons.MacIcon(path.Path.Length == 0 ? "/" : path.Path, 32) : null;

    private static string? s_computerName;

    /// <summary>The computer's name as Finder shows it ("Ada's MacBook Pro"), else the host name.</summary>
    private static string ComputerName()
    {
        if (s_computerName is not null)
        {
            return s_computerName;
        }
        s_computerName = Environment.MachineName;
        if (OperatingSystem.IsMacOS())
        {
            try
            {
                using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/sbin/scutil", "--get ComputerName")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                });
                if (process is not null)
                {
                    var text = process.StandardOutput.ReadToEnd().Trim();
                    process.WaitForExit(2000);
                    if (text.Length > 0)
                    {
                        s_computerName = text;
                    }
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
            }
        }
        return s_computerName;
    }

    /// <summary>The folder's name with its icon: where its clicks are taken (tests).</summary>
    internal Control TitleArea => _folderIconSlot.Parent!.Parent as Control ?? _folderIconSlot;

    /// <summary>The filter box's width (tests).</summary>
    internal TextBox SearchBox => _search;

    /// <summary>The glass of the capsules and the pressed view mode, light or dark.</summary>
    private void PaintCapsules()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var glass = new SolidColorBrush(dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
        var line = new SolidColorBrush(dark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0, 0, 0));
        var on = new SolidColorBrush(dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0, 0, 0));
        foreach (var capsule in _capsules.Concat(_keys.Select(k => k.Glyph)))
        {
            capsule.Background = glass;
            capsule.BorderBrush = line;
        }
        foreach (var button in new[] { _full, _brief, _quick, _thumbs, _sidebar, _ai })
        {
            button.Background = button.Classes.Contains("on") ? on : Brushes.Transparent;
        }
        ShowSwitches();
    }

    /// <summary>The assistant's button: shown while it is offered, pressed while its panel is open.</summary>
    private void ShowAssistant()
    {
        _aiCapsule.IsVisible = _vm.AssistantAvailable;
        _ai.Classes.Set("on", _vm.AssistantOpen);
    }

    /// <summary>The assistant's button is shown (tests).</summary>
    internal bool ShowsAssistant => _aiCapsule.IsVisible;

    /// <summary>The template's glyphs (16 × 16, stroked).</summary>
    private static class Icons
    {
        public const string Sidebar = "M3.5,2.5 H12.5 A2,2 0 0 1 14.5,4.5 V11.5 A2,2 0 0 1 12.5,13.5 H3.5 A2,2 0 0 1 1.5,11.5 V4.5 A2,2 0 0 1 3.5,2.5 Z M6,2.5 V13.5";
        public const string View = "M1.5,8 C1.5,8 4,3.5 8,3.5 C12,3.5 14.5,8 14.5,8 C14.5,8 12,12.5 8,12.5 C4,12.5 1.5,8 1.5,8 Z M10,8 A2,2 0 1 1 6,8 A2,2 0 1 1 10,8 Z";
        public const string Edit = "M10.5,2.5 L13.5,5.5 L6,13 H3 V10 Z";
        public const string Terminal = "M3,2.5 H13 A1.5,1.5 0 0 1 14.5,4 V12 A1.5,1.5 0 0 1 13,13.5 H3 A1.5,1.5 0 0 1 1.5,12 V4 A1.5,1.5 0 0 1 3,2.5 Z M4.5,6 L6.5,8 L4.5,10 M8,10 H11";
        public const string Hidden = "M1.5,8 C1.5,8 4,3.5 8,3.5 C12,3.5 14.5,8 14.5,8 C14.5,8 12,12.5 8,12.5 C4,12.5 1.5,8 1.5,8 Z M10,8 A2,2 0 1 1 6,8 A2,2 0 1 1 10,8 Z M2.5,13.5 L13.5,2.5";
        public const string Back = "M10,3 L5,8 L10,13";
        public const string Forward = "M6,3 L11,8 L6,13";
        public const string Full = "M2,4 H14 M2,8 H14 M2,12 H14";
        public const string Brief = "M2,4 H6 M2,8 H6 M2,12 H6 M10,4 H14 M10,8 H14 M10,12 H14";
        public const string QuickView = "M3,2.5 H13 A1.5,1.5 0 0 1 14.5,4 V12 A1.5,1.5 0 0 1 13,13.5 H3 A1.5,1.5 0 0 1 1.5,12 V4 A1.5,1.5 0 0 1 3,2.5 Z M8,2.5 V13.5 M10,6 H12.5 M10,8.5 H12.5";
        public const string Thumbs = "M3,2 H6 A1,1 0 0 1 7,3 V6 A1,1 0 0 1 6,7 H3 A1,1 0 0 1 2,6 V3 A1,1 0 0 1 3,2 Z M10,2 H13 A1,1 0 0 1 14,3 V6 A1,1 0 0 1 13,7 H10 A1,1 0 0 1 9,6 V3 A1,1 0 0 1 10,2 Z M3,9 H6 A1,1 0 0 1 7,10 V13 A1,1 0 0 1 6,14 H3 A1,1 0 0 1 2,13 V10 A1,1 0 0 1 3,9 Z M10,9 H13 A1,1 0 0 1 14,10 V13 A1,1 0 0 1 13,14 H10 A1,1 0 0 1 9,13 V10 A1,1 0 0 1 10,9 Z";
        public const string Copy = "M7,5 H12 A2,2 0 0 1 14,7 V12 A2,2 0 0 1 12,14 H7 A2,2 0 0 1 5,12 V7 A2,2 0 0 1 7,5 Z M11,5 V3.5 A1.5,1.5 0 0 0 9.5,2 H3.5 A1.5,1.5 0 0 0 2,3.5 V9.5 A1.5,1.5 0 0 0 3.5,11 H5";
        public const string Move = "M2,8 H13 M9,4 L13,8 L9,12";
        public const string NewFolder = "M2.5,3.5 H6 L7.5,5 H13.5 A1,1 0 0 1 14.5,6 V12.5 A1,1 0 0 1 13.5,13.5 H2.5 A1,1 0 0 1 1.5,12.5 V4.5 A1,1 0 0 1 2.5,3.5 Z M8,7.5 V11.5 M6,9.5 H10";
        public const string Trash = "M2.5,4 H13.5 M6,4 V2.5 H10 V4 M4,4 L4.7,13.5 H11.3 L12,4";
        public const string Search = "M11.5,7 A4.5,4.5 0 1 1 2.5,7 A4.5,4.5 0 1 1 11.5,7 Z M10.5,10.5 L13.5,13.5";
        public const string Assistant = "M8,1.5 L9.4,6.6 L14.5,8 L9.4,9.4 L8,14.5 L6.6,9.4 L1.5,8 L6.6,6.6 Z M13,1.5 V4.5 M11.5,3 H14.5";
        public const string Share = "M8,1.5 V10 M5,4.5 L8,1.5 L11,4.5 M5.5,6.5 H4 A1.5,1.5 0 0 0 2.5,8 V13 A1.5,1.5 0 0 0 4,14.5 H12 A1.5,1.5 0 0 0 13.5,13 V8 A1.5,1.5 0 0 0 12,6.5 H10.5";
        public const string QuickOpen = "M9.5,6.5 A4,4 0 1 1 1.5,6.5 A4,4 0 1 1 9.5,6.5 Z M8.5,9.5 L11,12 M11,4 H14.5 M12,7 H14.5 M13,10 H14.5";
        public const string Clipboard = "M5.5,2.5 H4 A1.5,1.5 0 0 0 2.5,4 V13 A1.5,1.5 0 0 0 4,14.5 H12 A1.5,1.5 0 0 0 13.5,13 V4 A1.5,1.5 0 0 0 12,2.5 H10.5 M6,1.5 H10 V3.5 H6 Z M8,6.5 V9 L9.5,10.5 M11.5,9 A3.5,3.5 0 1 1 4.5,9 A3.5,3.5 0 1 1 11.5,9 Z";
        public const string FindFiles = "M9,1.5 H3.5 A1,1 0 0 0 2.5,2.5 V13.5 A1,1 0 0 0 3.5,14.5 H6.5 M9,1.5 L12.5,5 V7 M9,1.5 V5 H12.5 M13,11 A2.5,2.5 0 1 1 8,11 A2.5,2.5 0 1 1 13,11 Z M12.3,12.8 L14.5,15";
        public const string NewTab = "M1.5,13.5 V5 A1.5,1.5 0 0 1 3,3.5 H7.5 A1.5,1.5 0 0 1 9,5 V6.5 H13 A1.5,1.5 0 0 1 14.5,8 V13.5 Z M11.5,8.5 V12.5 M9.5,10.5 H13.5";
        public const string Sync = "M2.5,6 A5.5,5.5 0 0 1 12.5,4 M12.5,1.5 V4 H10 M13.5,10 A5.5,5.5 0 0 1 3.5,12 M3.5,14.5 V12 H6";
        public const string Cleanup = "M10.5,1.5 L7,8 M4,8 H10 L11,14.5 H3 Z M5.5,11 V14.5 M8.5,11 V14.5";
        public const string SyncBrowse = "M1.5,3.5 H6.5 V12.5 H1.5 Z M9.5,3.5 H14.5 V12.5 H9.5 Z M3,8 H5 M11,8 H13 M6.5,8 H9.5 M8.5,7 L9.5,8 L8.5,9";
        public const string Space = "M1.5,6 V10 M14.5,6 V10 M4,8 H5 M7.5,8 H8.5 M11,8 H12";
        public const string More = "M3.5,7.4 A0.6,0.6 0 1 1 3.5,8.6 A0.6,0.6 0 1 1 3.5,7.4 Z M8,7.4 A0.6,0.6 0 1 1 8,8.6 A0.6,0.6 0 1 1 8,7.4 Z M12.5,7.4 A0.6,0.6 0 1 1 12.5,8.6 A0.6,0.6 0 1 1 12.5,7.4 Z";
    }
}
