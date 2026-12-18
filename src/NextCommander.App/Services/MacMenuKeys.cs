using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NextCommander.App.Services;

/// <summary>
/// The shortcuts of the macOS menu bar (user's request, 16 December 2026: Finder's menus show them, ours did not). A
/// native item's gesture is shown at its right, and macOS also makes it a key equivalent the menu takes before the
/// window. So a key the menu took is handed to the focused control of the active window, as if the menu had not been
/// there: the program's keys (<see cref="HotkeyMap"/>), a text box's Cmd+C and the terminal behave as before. Keys that
/// type text are never given to the menu (<see cref="Shown"/>): a typed character cannot be handed on.
/// </summary>
public static partial class MacMenuKeys
{
    /// <summary>
    /// The gesture a menu bar item shows, or null: function keys and the editing keys, else only with Ctrl or Cmd (a
    /// letter alone, Space, or Option + a letter types a character: Option+Q is "@" on a Turkish keyboard). Ctrl is
    /// shown as Cmd, as Finder's menus show it: the program's keys take Cmd for Ctrl on macOS (<see cref="HotkeyMap"/>).
    /// </summary>
    public static KeyGesture? Shown(KeyGesture? gesture)
    {
        if (gesture is null || gesture.Key == Key.None)
        {
            return null;
        }
        var modifiers = gesture.KeyModifiers;
        if ((modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) == KeyModifiers.Control)
        {
            gesture = new KeyGesture(gesture.Key, (modifiers & ~KeyModifiers.Control) | KeyModifiers.Meta);
        }
        if (IsSystemKey(gesture))
        {
            return null; // the application menu's own (Quit, Hide ...): Ctrl+Q's Quick View took Cmd+Q from Quit
        }
        if (gesture.Key is >= Key.F1 and <= Key.F24
            or Key.Delete or Key.Insert or Key.Back or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            return gesture;
        }
        return (gesture.KeyModifiers & KeyModifiers.Meta) != 0 ? gesture : null;
    }

    /// <summary>
    /// A key of the macOS application menu (user's report, 18 December 2026: Cmd+Q opened the Quick View, as Ctrl+Q
    /// shown as Cmd+Q in the Show menu took it from Quit): Cmd+Q Quit, Cmd+H Hide, Cmd+Option+H Hide Others, Cmd+,
    /// Settings. The program's Ctrl keys are neither shown with them nor taken for them (<see cref="HotkeyMap.Find(KeyEventArgs)"/>).
    /// </summary>
    public static bool IsSystemKey(KeyGesture gesture) =>
        (gesture.Key, gesture.KeyModifiers) is (Key.Q, KeyModifiers.Meta) or (Key.H, KeyModifiers.Meta)
            or (Key.H, KeyModifiers.Meta | KeyModifiers.Alt) or (Key.OemComma, KeyModifiers.Meta);

    /// <summary>
    /// The menu was chosen through a key (its key equivalent), not with the mouse or with Return / Space in the open
    /// menu: the event macOS is handling is a key press of another key.
    /// </summary>
    public static bool ChosenByKey()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }
        try
        {
            var app = Send(objc_getClass("NSApplication"), Sel("sharedApplication"));
            var current = app == IntPtr.Zero ? IntPtr.Zero : Send(app, Sel("currentEvent"));
            if (current == IntPtr.Zero || (long)Send(current, Sel("type")) != 10) // NSEventTypeKeyDown
            {
                return false;
            }
            var keyCode = (long)Send(current, Sel("keyCode")) & 0xFFFF; // an unsigned short
            return keyCode is not (36 or 76 or 49); // Return, keypad Enter, Space: a choice in the open menu
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Hands <paramref name="gesture"/> to the focused control of the active window as the key press it was.</summary>
    /// <param name="fallback">The window when none is known to be active (the menu's own).</param>
    /// <returns>Whether a window took it.</returns>
    public static bool PassOn(KeyGesture gesture, TopLevel? fallback = null)
    {
        var window = (Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Windows
            .FirstOrDefault(w => w.IsActive) as TopLevel ?? fallback;
        if (window is null)
        {
            return false;
        }
        var target = window.FocusManager?.GetFocusedElement() as Interactive ?? window;
        target.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Source = target,
            Key = gesture.Key,
            KeyModifiers = gesture.KeyModifiers,
        });
        return true;
    }

    private static IntPtr Sel(string name) => sel_registerName(name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr objc_getClass(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr sel_registerName(string name);

    [LibraryImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static partial IntPtr Send(IntPtr receiver, IntPtr selector);
}
