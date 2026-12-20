using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NextCommander.App.Views;

/// <summary>
/// The system's share services (macOS): the Share submenus' services (<see cref="Services.ShareMenu"/>), and the share menu
/// (nc_Share) shown where the file list's menu was opened, else at the top of the active panel (the menu bar, a key).
/// </summary>
public partial class MainWindow
{
    // the last right-click in the window and when (the file list menu's Share... opens the picker there)
    private Point? _lastRightPress;
    private DateTime _lastRightPressTime;

    private void WireShare()
    {
        if (_vm is not null)
        {
            // the notification of a long job that ended in the background (MainWindowViewModel.JobNotices.cs)
            _vm.WindowIsActive = () => IsActive;
            // another program's "Show in folder" (Linux, MainWindowViewModel.FileManager.cs): the window comes forward
            _vm.BringToFront = () =>
            {
                if (!IsVisible)
                {
                    Show();
                }
                if (WindowState == WindowState.Minimized)
                {
                    WindowState = WindowState.Normal;
                }
                Activate();
            };
        }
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
        if (!ViewModels.MainWindowViewModel.ShareHasServices)
        {
            return; // Windows: the share window only
        }
        _vm.ShareTargetsOf = paths =>
        [
            .. NextCommander.Platform.MacOS.MacShare.Services(paths).Select(service => new ViewModels.ShareTarget(
                service.Title,
                Services.Icons.SystemFolderIcons.MacImageOf(service.Image, 32),
                () => NextCommander.Platform.MacOS.MacShare.Share(service, paths))),
        ];
    }

    /// <summary>Files > Share: the services for the active panel's selection, then More....</summary>
    internal void FillShareMenu()
    {
        if (_vm is not null)
        {
            Services.ShareMenu.Fill(Menus.ShareMenu.Items, _vm, _vm.ActivePanel);
        }
    }

    private bool ShowSharePicker(IReadOnlyList<string> paths)
    {
        if (TryGetPlatformHandle() is not { } handle)
        {
            ShareProblem = "the window has no handle";
            Serilog.Log.Information("Share: {Problem}", ShareProblem);
            return false;
        }
        ShareProblem = null;
        if (OperatingSystem.IsWindows())
        {
            // the Share item of Explorer's menu (Windows 10 / 11): Windows' share window over this one; the menu takes the
            // items of one folder, so items of several are gathered into a folder of their own first
            if (NextCommander.Platform.ShareGathering.NeedsGathering(paths))
            {
                try
                {
                    paths = NextCommander.Platform.ShareGathering.Gather(paths, NextCommander.Core.Config.PrivateTemp.Folder("NextCommander-share"));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    ShareProblem = e.Message;
                    return false;
                }
            }
            var shared = NextCommander.Platform.Windows.ShellContextMenu.InvokeVerb(handle.Handle, paths, "Windows.ModernShare");
            if (!shared)
            {
                ShareProblem = "Explorer's menu has no Share item for these files";
                Serilog.Log.Information("Share: {Problem} ({Count} files)", ShareProblem, paths.Count);
            }
            return shared;
        }
        var at = SharePoint();
        var shown = NextCommander.Platform.MacOS.MacShare.Show(handle.Handle, handle.HandleDescriptor ?? string.Empty, paths, at.X, at.Y, ClientSize.Height);
        if (!shown)
        {
            ShareProblem = NextCommander.Platform.MacOS.MacShare.LastProblem;
            Serilog.Log.Information("Share: {Problem} (handle {Descriptor}, {Count} files)", ShareProblem, handle.HandleDescriptor, paths.Count);
        }
        return shown;
    }

    /// <summary>Why the last share menu could not be shown (told with the message).</summary>
    internal string? ShareProblem
    {
        get => _vm?.ShareProblem;
        set
        {
            if (_vm is not null)
            {
                _vm.ShareProblem = value;
            }
        }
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
