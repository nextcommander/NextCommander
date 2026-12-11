using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace NextCommander.App.Views;

/// <summary>On macOS the main menu is in the system's menu bar at the top of the screen (user's request, 11 December 2026).</summary>
public partial class MainWindow
{
    private Services.NativeMainMenu? _macMenu;

    /// <summary>The menu bar's mirror of the main menu (null where the menu stays in the window; tests make their own).</summary>
    internal Services.NativeMainMenu? MacMenu => _macMenu;

    /// <summary>
    /// macOS, the real program (not the headless tests, which look at the window's menu): the main menu goes into the
    /// menu bar and the window's own menu row is hidden. Its items stay the source (<see cref="Services.NativeMainMenu"/>).
    /// </summary>
    private void UseMacMenuBar()
    {
        if (_macMenu is not null || !OperatingSystem.IsMacOS()
            || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            return;
        }
        EnsureMenus();
        _macMenu = new Services.NativeMainMenu(MainMenu, () => _vm?.ShowMenuIcons != false);
        NativeMenu.SetMenu(this, _macMenu.Root);
        MainMenu.IsVisible = false;
    }
}
