using Avalonia.Controls;
using Avalonia.Threading;
using NextCommander.App.Controls;
using NextCommander.App.Services;

namespace NextCommander.App.Views;

/// <summary>
/// The macOS look, phase 2: the window's content goes up into the title bar and <see cref="MacToolbar"/> takes the
/// title bar's place and the button bar's (the classic look gets both back).
/// </summary>
public partial class MainWindow
{
    private MacToolbar? _macToolbar;

    /// <summary>The macOS toolbar while it is shown (tests).</summary>
    internal MacToolbar? MacToolbar => _macToolbar;

    private void WireMacLook()
    {
        MacLook.Changed += OnMacLookChanged;
        Closed += (_, _) => MacLook.Changed -= OnMacLookChanged;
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
        ExtendClientAreaToDecorationsHint = on;
        ExtendClientAreaTitleBarHeightHint = on ? MacToolbar.BarHeight : -1;
    }
}
