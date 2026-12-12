using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Controls;
using NextCommander.App.Services;

namespace NextCommander.App.Views;

/// <summary>
/// The macOS look in the window. Phase 2: the window's content goes up into the title bar and <see cref="MacToolbar"/>
/// takes the title bar's place and the button bar's. Phase 3: <see cref="MacSidebar"/> at the left (Show > Sidebar,
/// its width dragged at its edge) and the window's vibrancy behind it: the window itself is see-through with the
/// system's blur, and a plate of the window color under everything but the sidebar keeps the rest as it was. The classic
/// look gets everything back.
/// </summary>
public partial class MainWindow
{
    private MacToolbar? _macToolbar;
    private DockPanel? _macSidebarHost;
    private MacSidebar? _macSidebar;
    private Panel? _macRoot;
    private Border? _macPlate;

    /// <summary>The macOS toolbar while it is shown (tests).</summary>
    internal MacToolbar? MacToolbar => _macToolbar;

    /// <summary>The macOS sidebar while it is shown (tests).</summary>
    internal MacSidebar? MacSidebar => _macSidebar;

    private void WireMacLook()
    {
        // Shift held: the toolbar's keys show their Shift commands (seen before the lists handle the key)
        AddHandler(KeyDownEvent, (_, e) => _macToolbar?.SetShift(e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => _macToolbar?.SetShift(e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift)),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _macToolbar?.SetShift(false);
        MacLook.Changed += OnMacLookChanged;
        Closed += (_, _) => MacLook.Changed -= OnMacLookChanged;
        _vm!.MacSidebarToggled += (_, _) => ApplyMacChrome();
        ApplyMacChrome();
    }

    private void OnMacLookChanged() => Dispatcher.UIThread.Post(() =>
    {
        ApplyMacChrome();
        UpdateButtonBars();
    });

    private void ApplyMacChrome()
    {
        if (_vm is null)
        {
            return;
        }
        var on = MacLook.On;
        if (_macToolbar is not null && _macToolbar.ShowsKeys != _vm.Settings.MacToolbarKeys)
        {
            // the keys switched on or off: the bar is made again
            _macToolbar.Release();
            RootDock.Children.Remove(_macToolbar);
            _macToolbar = null;
        }
        if (on && _macToolbar is null)
        {
            _macToolbar = new MacToolbar(_vm);
            DockPanel.SetDock(_macToolbar, Dock.Top);
            RootDock.Children.Insert(0, _macToolbar);
        }
        else if (!on && _macToolbar is not null)
        {
            _macToolbar.Release();
            RootDock.Children.Remove(_macToolbar);
            _macToolbar = null;
        }
        var wasExtended = ExtendClientAreaToDecorationsHint;
        ExtendClientAreaToDecorationsHint = on;
        ExtendClientAreaTitleBarHeightHint = on ? _macToolbar!.Height : -1;
        if (wasExtended != on)
        {
            RelayoutAfterChrome();
        }

        var sidebar = MacLook.SidebarShown(_vm.Settings);
        if (sidebar && _macSidebarHost is null)
        {
            _macSidebar = new MacSidebar(_vm);
            var grip = new Border
            {
                Width = SidebarGripWidth,
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.SizeWestEast),
            };
            DockPanel.SetDock(grip, Dock.Right);
            WireSidebarGrip(grip);
            _macSidebarHost = new DockPanel { Children = { grip, _macSidebar } };
            DockPanel.SetDock(_macSidebarHost, Dock.Left);
            RootDock.Children.Insert(RootDock.Children.IndexOf(_macToolbar!) + 1, _macSidebarHost);
        }
        else if (!sidebar && _macSidebarHost is not null)
        {
            _macSidebar!.Release();
            RootDock.Children.Remove(_macSidebarHost);
            _macSidebarHost = null;
            _macSidebar = null;
        }
        ApplyVibrancy(sidebar);
    }

    /// <summary>
    /// macOS does not tell Avalonia that the client area changed when the content leaves the title bar again (or goes up
    /// into it): the content stayed under the title bar until the window was resized (user's report, 12 December 2026).
    /// The window is made a pixel wider and back once it has laid out, which gives it the new client area.
    /// </summary>
    private void RelayoutAfterChrome()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (WindowState == WindowState.Normal)
            {
                var width = Width;
                Width = width + 1;
                Dispatcher.UIThread.Post(() => Width = width, DispatcherPriority.Background);
            }
            else
            {
                InvalidateMeasure();
                InvalidateArrange();
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The see-through window with the system's blur behind the sidebar (only while the sidebar is shown).</summary>
    private void ApplyVibrancy(bool on)
    {
        if (on && _macRoot is null)
        {
            _macPlate = new Border();
            // the file lists' color: the gaps between the sidebar, the cards and the panels (where the splitters are) do not
            // show as lighter strips (user's request, 12 December 2026)
            _macPlate[!Border.BackgroundProperty] = _macPlate.GetResourceObservable("FmListBackgroundBrush").ToBinding();
            Content = null;
            _macRoot = new Panel { Children = { _macPlate, RootDock } };
            Content = _macRoot;
            TransparencyLevelHint = [WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None];
            Background = Brushes.Transparent;
        }
        else if (!on && _macRoot is not null)
        {
            Content = null;
            _macRoot.Children.Clear();
            _macRoot = null;
            _macPlate = null;
            Content = RootDock;
            ClearValue(TransparencyLevelHintProperty);
            ClearValue(BackgroundProperty);
        }
        if (_macPlate is not null && _macSidebarHost is not null)
        {
            // everything but the sidebar on the window color; the plate follows the sidebar's width
            // the sidebar's grip (its right edge) on the plate too, so it is no strip of its own
            _macPlate.Margin = new Thickness(_macSidebarHost.Bounds.Width > 0 ? _macSidebarHost.Bounds.Width - SidebarGripWidth : _macSidebar!.Width, 0, 0, 0);
            _macSidebarHost.SizeChanged -= OnSidebarSized;
            _macSidebarHost.SizeChanged += OnSidebarSized;
        }
    }

    /// <summary>The width of the sidebar's right edge that is dragged.</summary>
    private const double SidebarGripWidth = 5;

    private void OnSidebarSized(object? sender, SizeChangedEventArgs e)
    {
        if (_macPlate is not null)
        {
            _macPlate.Margin = new Thickness(Math.Max(0, e.NewSize.Width - SidebarGripWidth), 0, 0, 0);
        }
    }

    /// <summary>Dragging the sidebar's right edge changes its width (kept in the settings when let go).</summary>
    private void WireSidebarGrip(Border grip)
    {
        double? start = null;
        var startWidth = 0d;
        grip.PointerPressed += (_, e) =>
        {
            if (_macSidebar is null || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
            {
                return;
            }
            start = e.GetPosition(this).X;
            startWidth = _macSidebar.Width;
            e.Pointer.Capture(grip);
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (start is { } x && _macSidebar is not null)
            {
                _macSidebar.Width = Math.Clamp(startWidth + e.GetPosition(this).X - x, 150, 360);
            }
        };
        grip.PointerReleased += (_, e) =>
        {
            if (start is null || _macSidebar is null || _vm is null)
            {
                return;
            }
            start = null;
            e.Pointer.Capture(null);
            _vm.Settings.MacSidebarWidth = _macSidebar.Width;
            _vm.SaveSettings();
        };
    }
}
