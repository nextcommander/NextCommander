using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NextCommander.Platform.MacOS;

namespace NextCommander.App.Views;

/// <summary>
/// Quick Look (macOS, user's request, 20 December 2026): the real program gets the system's panel
/// (<see cref="Services.MacQuickLookService"/>); an arrow key pressed in the panel moves the active file list's cursor
/// as that key does in the list (the brief and thumbnail views move by column / row), and the panel follows the cursor
/// (<see cref="ViewModels.MainWindowViewModel.QuickLook"/>). Not in the headless tests (they set a fake).
/// </summary>
public partial class MainWindow
{
    private void WireQuickLook()
    {
        if (_vm is null || !RealMac)
        {
            return;
        }
        _vm.QuickLook ??= new Services.MacQuickLookService();
        MacQuickLook.KeyPressed = key =>
        {
            var view = ActiveView;
            view.FocusList();
            if (FocusManager?.GetFocusedElement() is not Interactive target)
            {
                return;
            }
            target.RaiseEvent(new KeyEventArgs
            {
                RoutedEvent = InputElement.KeyDownEvent,
                Source = target,
                Key = key switch
                {
                    QuickLookKey.Up => Key.Up,
                    QuickLookKey.Down => Key.Down,
                    QuickLookKey.Left => Key.Left,
                    _ => Key.Right,
                },
                KeyModifiers = KeyModifiers.None,
            });
        };
    }

    /// <summary>
    /// macOS: the menu bar shows Ctrl as Cmd, so Clear quick filter's Ctrl+Y would show Quick Look's Cmd+Y a second time;
    /// its key stays Ctrl+Y, only the menu bar does not show it.
    /// </summary>
    private static void HideQuickFilterKeyOnMac(MainMenuItems made)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        Hide(made.Items);

        static void Hide(ItemCollection items)
        {
            foreach (var item in items.OfType<MenuItem>())
            {
                if (item.CommandParameter is "nc_ClearQuickFilter")
                {
                    item.InputGesture = null;
                }
                Hide(item.Items);
            }
        }
    }
}
