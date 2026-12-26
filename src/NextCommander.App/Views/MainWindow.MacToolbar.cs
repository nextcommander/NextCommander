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
    private Border? _macTopTint;
    private Border? _macTopPlate;

    /// <summary>The macOS toolbar while it is shown (tests).</summary>
    internal MacToolbar? MacToolbar => _macToolbar;

    /// <summary>The macOS sidebar while it is shown (tests).</summary>
    internal MacSidebar? MacSidebar => _macSidebar;

    private void WireMacLook()
    {
        StartMacIntegration(); // the Dock's menu, Finder's service, the menu bar icon (macOS, the real program)
        // Shift held: the toolbar's keys show their Shift commands (seen before the lists handle the key)
        AddHandler(KeyDownEvent, (_, e) => _macToolbar?.SetShift(e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Key is Key.LeftShift or Key.RightShift),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyUpEvent, (_, e) => _macToolbar?.SetShift(e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is not (Key.LeftShift or Key.RightShift)),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) => _macToolbar?.SetShift(false);
        MacLook.Changed += OnMacLookChanged;
        Closed += (_, _) => MacLook.Changed -= OnMacLookChanged;
        _vm!.MacSidebarToggled += (_, _) => ApplyMacChrome();
        _vm.MacToolbarChanged += (_, _) => ApplyMacChrome();
        _vm.CustomizeToolbarRequested += async (_, _) => await ShowCustomizeToolbarAsync(this);
        Dialogs.SettingsView.CustomizeMacToolbar = async owner =>
        {
            await ShowCustomizeToolbarAsync(owner);
            return (NextCommander.Core.Config.MacToolbarLayout.Of(_vm.Settings), _vm.Settings.MacToolbarKeys);
        };
        ApplyMacChrome();
    }

    private void OnMacLookChanged() => Dispatcher.UIThread.Post(() =>
    {
        ApplyMacChrome();
        UpdateButtonBars();
    });

    /// <summary>The customize window over <paramref name="owner"/> (the main window, or the settings window's Customize...); changes are applied at once.</summary>
    internal async Task ShowCustomizeToolbarAsync(Window owner)
    {
        if (_vm is null)
        {
            return;
        }
        var window = new Dialogs.MacToolbarCustomizeWindow(NextCommander.Core.Config.MacToolbarLayout.Of(_vm.Settings), _vm.Settings.MacToolbarKeys,
            (items, keys) => _vm.SetMacToolbar(items, keys));
        CustomizeToolbarOpened?.Invoke(window);
        await window.ShowDialog(owner);
    }

    /// <summary>The customize window was opened (tests).</summary>
    internal static Action<Dialogs.MacToolbarCustomizeWindow>? CustomizeToolbarOpened { get; set; }

    private void ApplyMacChrome()
    {
        if (_vm is null)
        {
            return;
        }
        var on = MacLook.On;
        MacMenus.Update(on); // the menus see-through like macOS's
        if (_macToolbar is not null && (_macToolbar.ShowsKeys != _vm.Settings.MacToolbarKeys
            || !_macToolbar.Items.SequenceEqual(NextCommander.Core.Config.MacToolbarLayout.Of(_vm.Settings))))
        {
            // the keys switched on or off, or other items (Customize toolbar): the bar is made again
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
        // Before the window is shown the hint goes into the new native window: no nudge, which restored a maximized
        // window and maximized it again at every start (user's report, 13 December 2026: it grew, shrank and grew)
        if (wasExtended != on && IsVisible)
        {
            RelayoutAfterChrome();
        }

        var sidebar = MacLook.SidebarShown(_vm.Settings);
        if (sidebar && _macSidebarHost is null)
        {
            _macSidebar = new MacSidebar(_vm);
            var grip = new Border
            {
                Width = 5,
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
    /// The window is made a pixel wider and back once it has laid out (a maximized one restored and maximized again),
    /// which gives it the new client area.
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
            else if (WindowState == WindowState.Maximized)
            {
                // a maximized window does not take a width: restored and maximized again (user's report, 12 December
                // 2026: the classic look's button bar stayed under the title bar of a maximized window)
                WindowState = WindowState.Normal;
                Dispatcher.UIThread.Post(() => WindowState = WindowState.Maximized, DispatcherPriority.Background);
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
            _macPlate[!Border.BackgroundProperty] = _macPlate.GetResourceObservable("SystemRegionBrush").ToBinding();
            // the toolbar's row: the sidebar's tint above the sidebar (Finder's sidebar goes up to the window's top;
            // user's report, 12 December 2026: the bar's own color there was darker), the bar's color and line beside it
            _macTopTint = new Border { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Background = Controls.MacSidebar.TintFor(ActualThemeVariant) };
            _macTopPlate = new Border { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, BorderThickness = new Thickness(0, 0, 0, 1) };
            _macTopPlate[!Border.BackgroundProperty] = _macTopPlate.GetResourceObservable("FmToolBarBrush").ToBinding();
            _macTopPlate[!Border.BorderBrushProperty] = _macTopPlate.GetResourceObservable("NcMwStrokeBrush").ToBinding();
            ActualThemeVariantChanged += OnMacTintTheme;
            Content = null;
            _macRoot = new Panel { Children = { _macPlate, _macTopTint, _macTopPlate, RootDock } };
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
            _macTopTint = null;
            _macTopPlate = null;
            ActualThemeVariantChanged -= OnMacTintTheme;
            Content = RootDock;
            ClearValue(TransparencyLevelHintProperty);
            ClearValue(BackgroundProperty);
        }
        _macToolbar?.SetOverSidebar(_macRoot is not null);
        if (_macSidebarHost is null)
        {
            _macToolbar?.SetSidebarWidth(null);
        }
        if (_macPlate is not null && _macSidebarHost is not null)
        {
            // everything but the sidebar on the window color; the plate follows the sidebar's width
            PlaceMacPlates(_macSidebarHost.Bounds.Width > 0 ? _macSidebarHost.Bounds.Width : _macSidebar!.Width + 5);
            _macSidebarHost.SizeChanged -= OnSidebarSized;
            _macSidebarHost.SizeChanged += OnSidebarSized;
        }
    }

    private void OnSidebarSized(object? sender, SizeChangedEventArgs e) => PlaceMacPlates(e.NewSize.Width);

    private void PlaceMacPlates(double sidebarWidth)
    {
        var barHeight = _macToolbar?.Height ?? 0;
        _macToolbar?.SetSidebarWidth(sidebarWidth);
        if (_macPlate is not null)
        {
            _macPlate.Margin = new Thickness(sidebarWidth, 0, 0, 0);
        }
        if (_macTopTint is not null)
        {
            _macTopTint.Width = sidebarWidth;
            _macTopTint.Height = barHeight;
        }
        if (_macTopPlate is not null)
        {
            _macTopPlate.Margin = new Thickness(sidebarWidth, 0, 0, 0);
            _macTopPlate.Height = barHeight;
        }
    }

    private void OnMacTintTheme(object? sender, EventArgs e)
    {
        if (_macTopTint is not null)
        {
            _macTopTint.Background = Controls.MacSidebar.TintFor(ActualThemeVariant);
        }
    }

    /// <summary>The toolbar row's parts while the sidebar is shown: its part above the sidebar, its part beside it (tests).</summary>
    internal (Border? AboveSidebar, Border? Beside) MacTopPlates => (_macTopTint, _macTopPlate);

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
