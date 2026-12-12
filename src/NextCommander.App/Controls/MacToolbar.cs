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
    private readonly Button _sidebar;
    private readonly List<Border> _capsules = [];
    private PanelViewModel? _panel;
    private bool _settingSearch;

    public MacToolbar(MainWindowViewModel vm)
    {
        _vm = vm;
        Height = BarHeight;
        BorderThickness = new Thickness(0, 0, 0, 1);
        this[!BackgroundProperty] = this.GetResourceObservable("FmToolBarBrush").ToBinding();
        this[!BorderBrushProperty] = this.GetResourceObservable("NcMwStrokeBrush").ToBinding();
        WindowDecorationProperties.SetElementRole(this, WindowDecorationsElementRole.TitleBar);

        _full = Tool("Full view", Icons.Full, "nc_SrcLong");
        _brief = Tool("Brief view", Icons.Brief, "nc_SrcShort");
        _thumbs = Tool("Thumbnails", Icons.Thumbs, "nc_SrcThumbs");
        _sidebar = Tool("Sidebar", Icons.Sidebar, "nc_ToggleSidebar");
        _search = new TextBox
        {
            Width = 220,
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

        var left = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { Capsule(_sidebar), Capsule(Tool("Back", Icons.Back, "nc_GoBack"), Tool("Forward", Icons.Forward, "nc_GoForward")), title },
        };
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                Capsule(_full, _brief, _thumbs),
                Capsule(Tool("Copy", Icons.Copy, "nc_Copy"), Tool("Move", Icons.Move, "nc_RenMov"), Tool("New folder", Icons.NewFolder, "nc_MkDir"),
                    Tool("Delete", Icons.Trash, "nc_Delete")),
                _search,
                Capsule(Tool("Command palette", Icons.More, "nc_CommandPalette")),
            },
        };
        DockPanel.SetDock(right, Dock.Right);
        Child = new DockPanel
        {
            Margin = new Thickness(LightsWidth, 0, 12, 0),
            LastChildFill = true,
            Children = { right, left },
        };

        ActualThemeVariantChanged += (_, _) => PaintCapsules();
        _vm.PropertyChanged += OnVmChanged;
        Follow(_vm.ActivePanel);
        PaintCapsules();
    }

    /// <summary>Puts the focus into the filter box (⌘F in the macOS look).</summary>
    public void FocusSearch()
    {
        _search.Focus();
        _search.SelectAll();
    }

    /// <summary>Stops following the view model (the bar is thrown away).</summary>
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
            or nameof(PanelViewModel.Filter) or nameof(PanelViewModel.CurrentPath))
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
        _title.Text = _panel.Title;
        _side.Text = ReferenceEquals(_vm.ActiveSide, _vm.RightSide) ? "Right panel" : "Left panel";
        _count.Text = _panel.StatusText;
        _full.Classes.Set("on", _panel.ViewMode == PanelViewMode.Full);
        _brief.Classes.Set("on", _panel.ViewMode == PanelViewMode.Brief);
        _thumbs.Classes.Set("on", _panel.ViewMode == PanelViewMode.Thumbnails);
        _sidebar.Classes.Set("on", _vm.ShowMacSidebar);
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

    private Button Tool(string tip, string icon, string command)
    {
        var button = new Button
        {
            Width = 30,
            Height = 26,
            Padding = default,
            CornerRadius = new CornerRadius(13),
            Background = Brushes.Transparent,
            BorderThickness = default,
            Focusable = false,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = Glyph(icon, 16, default),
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

    /// <summary>The glass of the capsules and the pressed view mode, light or dark.</summary>
    private void PaintCapsules()
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        var glass = new SolidColorBrush(dark ? Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF));
        var line = new SolidColorBrush(dark ? Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0, 0, 0));
        var on = new SolidColorBrush(dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0, 0, 0));
        foreach (var capsule in _capsules)
        {
            capsule.Background = glass;
            capsule.BorderBrush = line;
        }
        foreach (var button in new[] { _full, _brief, _thumbs, _sidebar })
        {
            button.Background = button.Classes.Contains("on") ? on : Brushes.Transparent;
        }
    }

    /// <summary>The template's glyphs (16 × 16, stroked).</summary>
    private static class Icons
    {
        public const string Sidebar = "M3.5,2.5 H12.5 A2,2 0 0 1 14.5,4.5 V11.5 A2,2 0 0 1 12.5,13.5 H3.5 A2,2 0 0 1 1.5,11.5 V4.5 A2,2 0 0 1 3.5,2.5 Z M6,2.5 V13.5";
        public const string Back = "M10,3 L5,8 L10,13";
        public const string Forward = "M6,3 L11,8 L6,13";
        public const string Full = "M2,4 H14 M2,8 H14 M2,12 H14";
        public const string Brief = "M2,4 H6 M2,8 H6 M2,12 H6 M10,4 H14 M10,8 H14 M10,12 H14";
        public const string Thumbs = "M3,2 H6 A1,1 0 0 1 7,3 V6 A1,1 0 0 1 6,7 H3 A1,1 0 0 1 2,6 V3 A1,1 0 0 1 3,2 Z M10,2 H13 A1,1 0 0 1 14,3 V6 A1,1 0 0 1 13,7 H10 A1,1 0 0 1 9,6 V3 A1,1 0 0 1 10,2 Z M3,9 H6 A1,1 0 0 1 7,10 V13 A1,1 0 0 1 6,14 H3 A1,1 0 0 1 2,13 V10 A1,1 0 0 1 3,9 Z M10,9 H13 A1,1 0 0 1 14,10 V13 A1,1 0 0 1 13,14 H10 A1,1 0 0 1 9,13 V10 A1,1 0 0 1 10,9 Z";
        public const string Copy = "M7,5 H12 A2,2 0 0 1 14,7 V12 A2,2 0 0 1 12,14 H7 A2,2 0 0 1 5,12 V7 A2,2 0 0 1 7,5 Z M11,5 V3.5 A1.5,1.5 0 0 0 9.5,2 H3.5 A1.5,1.5 0 0 0 2,3.5 V9.5 A1.5,1.5 0 0 0 3.5,11 H5";
        public const string Move = "M2,8 H13 M9,4 L13,8 L9,12";
        public const string NewFolder = "M2.5,3.5 H6 L7.5,5 H13.5 A1,1 0 0 1 14.5,6 V12.5 A1,1 0 0 1 13.5,13.5 H2.5 A1,1 0 0 1 1.5,12.5 V4.5 A1,1 0 0 1 2.5,3.5 Z M8,7.5 V11.5 M6,9.5 H10";
        public const string Trash = "M2.5,4 H13.5 M6,4 V2.5 H10 V4 M4,4 L4.7,13.5 H11.3 L12,4";
        public const string Search = "M11.5,7 A4.5,4.5 0 1 1 2.5,7 A4.5,4.5 0 1 1 11.5,7 Z M10.5,10.5 L13.5,13.5";
        public const string More = "M3.5,7.4 A0.6,0.6 0 1 1 3.5,8.6 A0.6,0.6 0 1 1 3.5,7.4 Z M8,7.4 A0.6,0.6 0 1 1 8,8.6 A0.6,0.6 0 1 1 8,7.4 Z M12.5,7.4 A0.6,0.6 0 1 1 12.5,8.6 A0.6,0.6 0 1 1 12.5,7.4 Z";
    }
}
