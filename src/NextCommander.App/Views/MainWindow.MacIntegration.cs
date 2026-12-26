using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using NextCommander.App.ViewModels;
using NextCommander.Platform.MacOS;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.Views;

/// <summary>
/// The program in macOS beyond its window (user's request, 20 December 2026): folders dropped on the Dock icon or opened
/// with it from Finder open in a panel, Finder's Services menu has "Open in NextCommander" (<see cref="MacServices"/>),
/// the Dock icon's menu lists the favorites and the recent files, and an icon in the menu bar (a setting) has the same
/// menu with Show and Quit. Only in the real program on macOS (not the headless tests).
/// </summary>
public partial class MainWindow
{
    private TrayIcon? _menuBarIcon;
    private bool _macIntegrated;

    private static bool RealMac => OperatingSystem.IsMacOS() && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime;

    /// <summary>At the start: the Dock's menu, the service, files from Finder; the menu bar icon by the setting.</summary>
    private void StartMacIntegration()
    {
        if (_vm is null || !RealMac || _macIntegrated || Application.Current is not { } app)
        {
            return;
        }
        _macIntegrated = true;
        var dock = new NativeMenu();
        dock.NeedsUpdate += (_, _) => FillQuickMenu(dock, menuBar: false);
        FillQuickMenu(dock, menuBar: false);
        NativeDock.SetMenu(app, dock);
        MacServices.Register(paths => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = OpenFromFinderAsync(paths)));
        if (app.TryGetFeature<IActivatableLifetime>() is { } activatable)
        {
            activatable.Activated += (_, e) =>
            {
                if (e is FileActivatedEventArgs files)
                {
                    var paths = files.Files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
                    _ = OpenFromFinderAsync(paths);
                }
                else if (e.Kind == ActivationKind.Reopen)
                {
                    BringBack();
                }
            };
        }
        _vm.SettingsApplied += (_, _) => ApplyMenuBarIcon();
        ApplyMenuBarIcon();
    }

    private async Task OpenFromFinderAsync(IReadOnlyList<string> paths)
    {
        if (_vm is null || paths.Count == 0)
        {
            return;
        }
        BringBack();
        await _vm.ShowFromOtherProgramAsync(paths, properties: false);
    }

    /// <summary>The window shown and in front (also from the menu bar while it was in the tray or hidden).</summary>
    private void BringBack()
    {
        if (IsInTray)
        {
            RestoreFromTray();
            return;
        }
        if (!IsVisible)
        {
            Show();
        }
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    /// <summary>The menu bar icon shown or taken away by <see cref="Core.Config.AppSettings.MacMenuBarIcon"/>.</summary>
    private void ApplyMenuBarIcon()
    {
        if (_vm is null || Application.Current is not { } app)
        {
            return;
        }
        if (_vm.Settings.MacMenuBarIcon && _menuBarIcon is null)
        {
            var menu = new NativeMenu();
            menu.NeedsUpdate += (_, _) => FillQuickMenu(menu, menuBar: true);
            FillQuickMenu(menu, menuBar: true);
            _menuBarIcon = new TrayIcon { Icon = Icon, ToolTipText = "NextCommander", Menu = menu, IsVisible = true };
            Closed += (_, _) =>
            {
                _menuBarIcon?.Dispose();
                _menuBarIcon = null;
            };
        }
        else if (!_vm.Settings.MacMenuBarIcon && _menuBarIcon is not null)
        {
            _menuBarIcon.IsVisible = false;
            _menuBarIcon.Dispose();
            _menuBarIcon = null;
        }
        SetTrayIcons(app);
    }

    /// <summary>The application's icons: the menu bar's and the one of minimizing to the tray, when there.</summary>
    private void SetTrayIcons(Application app)
    {
        var icons = new TrayIcons();
        if (_trayIcon is not null)
        {
            icons.Add(_trayIcon);
        }
        if (_menuBarIcon is not null)
        {
            icons.Add(_menuBarIcon);
        }
        TrayIcon.SetIcons(app, icons);
    }

    /// <summary>
    /// The Dock's and the menu bar's menu: the favorites, the recent files, Quick open; the menu bar's also Show
    /// NextCommander and Quit (the Dock has its own).
    /// </summary>
    internal void FillQuickMenu(NativeMenu menu, bool menuBar)
    {
        if (_vm is not { } vm)
        {
            return;
        }
        menu.Items.Clear();
        if (menuBar)
        {
            menu.Items.Add(Item(L.T("Show NextCommander"), () => BringBack()));
            menu.Items.Add(new NativeMenuItemSeparator());
        }
        var favorites = vm.Locations(vm.ActivePanel, LocationsTab.Favorites);
        if (favorites.Count > 0)
        {
            menu.Items.Add(new NativeMenuItem(L.T("Favorites")) { IsEnabled = false });
            foreach (var favorite in favorites.Take(15))
            {
                menu.Items.Add(Item(favorite.Name, () =>
                {
                    BringBack();
                    _ = favorite.Open();
                }));
            }
            menu.Items.Add(new NativeMenuItemSeparator());
        }
        var recent = vm.RecentFiles;
        if (recent.Count > 0)
        {
            menu.Items.Add(new NativeMenuItem(L.T("Recent files")) { IsEnabled = false });
            for (var i = 0; i < recent.Count && i < 10; i++)
            {
                var number = i + 1;
                menu.Items.Add(Item(recent[i].Name, () =>
                {
                    BringBack();
                    _ = vm.ExecuteAsync("nc_OpenRecentFile " + number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                }));
            }
            menu.Items.Add(new NativeMenuItemSeparator());
        }
        menu.Items.Add(Item(L.T("Quick open..."), () =>
        {
            BringBack();
            _ = vm.ExecuteAsync("nc_QuickOpen");
        }));
        if (menuBar)
        {
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(Item(L.T("Quit NextCommander"), Close));
        }
    }

    private static NativeMenuItem Item(string header, Action click)
    {
        // a command (not Click): the tests run it as a choice would
        return new NativeMenuItem(header) { Command = new CommunityToolkit.Mvvm.Input.RelayCommand(click) };
    }
}
