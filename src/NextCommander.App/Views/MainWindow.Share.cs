using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NextCommander.App.Views;

/// <summary>
/// The system's share menu (nc_Share, macOS): shown where the file list's menu was opened, else at the top of the active
/// panel (the menu bar, a key).
/// </summary>
public partial class MainWindow
{
    // the last right-click in the window and when (the file list menu's Share... opens the picker there)
    private Point? _lastRightPress;
    private DateTime _lastRightPressTime;

    private void WireShare()
    {
        if (_vm is null || !ViewModels.MainWindowViewModel.ShareAvailable)
        {
            return;
        }
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
            {
                _lastRightPress = e.GetPosition(this);
                _lastRightPressTime = DateTime.UtcNow;
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        _vm.ShowSharePicker = ShowSharePicker;
    }

    private bool ShowSharePicker(IReadOnlyList<string> paths)
    {
        if (TryGetPlatformHandle() is not { } handle)
        {
            return false;
        }
        var at = SharePoint();
        return NextCommander.Platform.MacOS.MacShare.Show(handle.Handle, handle.HandleDescriptor ?? string.Empty, paths, at.X, at.Y, ClientSize.Height);
    }

    /// <summary>The right-click of the last half minute, else the top middle of the active panel's list.</summary>
    private Point SharePoint()
    {
        if (_lastRightPress is { } press && DateTime.UtcNow - _lastRightPressTime < TimeSpan.FromSeconds(30))
        {
            return press;
        }
        var panel = _vm is null ? ActiveView : LeftSideView.PanelOf(_vm.ActivePanel) ?? RightSideView.PanelOf(_vm.ActivePanel) ?? ActiveView;
        return panel.TranslatePoint(new Point(panel.Bounds.Width / 2, 60), this) ?? new Point(ClientSize.Width / 2, 80);
    }
}
