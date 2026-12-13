using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using NextCommander.App.Services;

namespace NextCommander.App.Views;

/// <summary>
/// The macOS look of a panel (<see cref="MacLook"/>): the path row moves under the list, above the status line, like
/// Finder's path bar; back to the top in the classic look.
/// </summary>
public partial class FilePanelView
{
    private bool? _pathRowAtBottom;

    private void WatchMacLook()
    {
        AttachedToVisualTree += (_, _) =>
        {
            MacLook.Changed += OnMacLookChanged;
            ApplyMacLook();
        };
        DetachedFromVisualTree += (_, _) => MacLook.Changed -= OnMacLookChanged;
    }

    private void OnMacLookChanged() => Dispatcher.UIThread.Post(ApplyMacLook);

    /// <summary>Puts the path row where the current look wants it.</summary>
    internal void ApplyMacLook()
    {
        var bottom = MacLook.On;
        if (_pathRowAtBottom == bottom)
        {
            return;
        }
        _pathRowAtBottom = bottom;
        var children = FrameContent.Children;
        children.Remove(PathRow);
        // DockPanel docks in the order of its children: after the status line = right above it; after the tab strip = under it
        children.Insert(children.IndexOf(bottom ? StatusRow : TabSlot) + 1, PathRow);
        DockPanel.SetDock(PathRow, bottom ? Dock.Bottom : Dock.Top);
        PathRow.BorderThickness = bottom ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1);
        PathRow.MinHeight = bottom ? 30 : 38;
        PathRow.Padding = bottom ? new Thickness(8, 2, 4, 2) : new Thickness(8, 5, 4, 5);
    }
}
