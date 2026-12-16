using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace NextCommander.App.Views;

/// <summary>
/// On macOS the main menu is in the system's menu bar at the top of the screen (user's request, 11 December 2026),
/// or in the window when the setting <see cref="Core.Config.AppSettings.UseMacMenuBar"/> is off (same day).
/// </summary>
public partial class MainWindow
{
    private Services.NativeMainMenu? _macMenu;

    /// <summary>The menu bar's mirror of the main menu (null while the menu is in the window; tests make their own).</summary>
    internal Services.NativeMainMenu? MacMenu => _macMenu;

    /// <summary>
    /// macOS, the real program (not the headless tests, which look at the window's menu): the main menu in the menu bar
    /// and the window's own menu row hidden, or the other way round, by the setting; called at the start and when the
    /// settings change. The window's items stay the source (<see cref="Services.NativeMainMenu"/>).
    /// </summary>
    private void UseMacMenuBar()
    {
        if (_vm is null || !OperatingSystem.IsMacOS() || Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            return; // without the settings yet: again when the view model comes
        }
        if (_vm.UseMacMenuBar)
        {
            if (_macMenu is null)
            {
                EnsureMenus();
                _macMenu = new Services.NativeMainMenu(MainMenu, () => _vm?.ShowMenuIcons != false, Services.MacMenuKeys.ChosenByKey);
                NativeMenu.SetMenu(this, _macMenu.Root); // once: Avalonia's exporter refuses another menu later
            }
            _macMenu.Shown = true;
            MainMenu.IsVisible = false;
        }
        else
        {
            if (_macMenu is not null)
            {
                _macMenu.Shown = false; // the menu bar keeps only the program's own menu; the window's menu stays set
            }
            MainMenu.IsVisible = true;
        }
    }
}
