using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;
using NextCommander.Core.Localization;

namespace NextCommander.App.Views;

/// <summary>
/// The end of the path row (the user's template, 2 December 2026; the order of 3 December 2026): the favorite star (the
/// folder into the hotlist or out of it) and the Locations button, a line, then "\" (root) and ".." (parent); Locations an icon that opens one list of the favorites,
/// the folders the panel was in lately and the most frequently used ones: tabs, a filter, ↑ / ↓ and Enter, Tab to the
/// next tab, Esc closes. It takes the place of the hotlist and history buttons; Ctrl+D (the hotlist menu) and Alt+↓
/// (the history window) stay.
/// </summary>
public partial class FilePanelView
{
    private Button? _favoriteButton;
    private Button? _locationsButton;
    private Popup? _locations;
    private StackPanel? _locationTabs;
    private TextBox? _locationFilter;
    private ListBox? _locationList;
    private Button? _locationFoot;
    private LocationsTab _locationTab = LocationsTab.Favorites;

    /// <summary>The star of the path row (tests).</summary>
    public Button FavoriteButton => _favoriteButton!;

    /// <summary>The Locations button of the path row (tests).</summary>
    public Button LocationsButton => _locationsButton!;

    /// <summary>Whether the Locations list is open (tests).</summary>
    public bool IsLocationsOpen => _locations?.IsOpen == true;

    /// <summary>The tab the Locations list shows (tests).</summary>
    public LocationsTab LocationsTabShown => _locationTab;

    /// <summary>The folders the Locations list shows, as their paths (tests).</summary>
    public IReadOnlyList<string> LocationEntries =>
        _locationList is null ? [] : [.. _locationList.Items.OfType<ListBoxItem>().Select(i => i.DataContext).OfType<LocationEntry>().Select(e => e.PathText)];

    /// <summary>The Locations filter box (tests).</summary>
    public TextBox LocationsFilter => _locationFilter!;

    private MainWindowViewModel? MainViewModel => TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;

    private void InitializePathEnd()
    {
        // the hotlist and history buttons of the path bar are replaced by the Locations button
        foreach (var button in new[] { PathBar.HotlistButton, PathBar.HistoryButton })
        {
            ((Panel)button.Parent!).Children.Remove(button);
        }
        _favoriteButton = new Button
        {
            Name = "FavoriteButton",
            Focusable = false,
            Classes = { "pathbtn", "pathend", "favorite" },
            Content = new PathIcon { Width = 15, Height = 15, [!PathIcon.DataProperty] = Resource("MiStar") },
        };
        _favoriteButton.Click += (_, _) =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            if (_vm is { } panel && MainViewModel is { } main)
            {
                main.ToggleFavorite(panel);
                UpdateFavoriteButton();
            }
        };
        var separator = new Border { Classes = { "pathsep" }, Margin = new Thickness(4, 0) };
        // the star and Locations, a line, then the root ("\") and the parent ("..") of the folder shown (user's
        // request, 3 December 2026)
        PathEndButtons.Children.Add(_favoriteButton);
        _locationsButton = new Button { Name = "LocationsButton", Tag = "path.locations", Focusable = false, Classes = { "pathbtn", "pathend" } };
        ToolTip.SetTip(_locationsButton, "Favorites, recent and frequent folders");
        Avalonia.Automation.AutomationProperties.SetName(_locationsButton, "Locations");
        _locationsButton.Click += (_, _) =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            if (IsLocationsOpen)
            {
                _locations!.IsOpen = false;
            }
            else
            {
                OpenLocations();
            }
        };
        PathEndButtons.Children.Add(_locationsButton);
        PathEndButtons.Children.Add(separator);
        PathEndButtons.Children.Add(PathJumpButton("RootButton", "Root folder (Ctrl+Backspace)", "path.root", panel => panel.GoToRootAsync()));
        PathEndButtons.Children.Add(PathJumpButton("ParentButton", "Parent folder (Ctrl+PageUp)", "path.parent", panel => panel.GoUpAsync()));
        PathEndButtons.Children.Add(_locations = BuildLocations()); // last: the row's spacing after it keeps ".." under the new tab button
        // the star and Locations follow the setting of the hotlist / history buttons
        foreach (var control in new Control[] { separator, _favoriteButton, _locationsButton })
        {
            control.Bind(IsVisibleProperty, new Avalonia.Data.Binding(nameof(PanelViewModel.ShowPathButtons)));
        }

        void SetPathEndIcons()
        {
            foreach (var button in PathEndButtons.Children.OfType<Button>().Where(b => b.Tag is string))
            {
                // "\" and ".." a little smaller than the Locations icon (user's request, 29 November 2026)
                var size = button.Tag is "path.root" or "path.parent" ? 13 : 16;
                button.Content = button.Tag is string key && Services.MenuIcons.Create(key) is { } icon
                    ? new Viewbox { Width = size, Height = size, Child = icon }
                    : button.Tag switch { "path.root" => "\\", "path.parent" => "..", _ => "⌖" };
            }
        }
        SetPathEndIcons();
        AttachedToVisualTree += (_, _) =>
        {
            SetPathEndIcons(); // the icon pack may have changed
            UpdateFavoriteButton();
        };
    }

    /// <summary>The star filled while the panel's folder is in the hotlist.</summary>
    private void UpdateFavoriteButton()
    {
        if (_favoriteButton is null)
        {
            return;
        }
        var on = _vm is { } panel && MainViewModel?.IsFavorite(panel.CurrentPath) == true;
        _favoriteButton.Classes.Set("on", on);
        var tip = on ? "Remove this folder from favorites" : "Add this folder to favorites";
        ToolTip.SetTip(_favoriteButton, tip);
        Avalonia.Automation.AutomationProperties.SetName(_favoriteButton, tip);
    }

    private Popup BuildLocations()
    {
        _locationTabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(4, 4, 4, 0) };
        foreach (var (tab, text, icon) in new[]
        {
            (LocationsTab.Favorites, "Favorites", "nc_DirectoryHotlist"),
            (LocationsTab.Recent, "Recent", "nc_DirectoryHistory"),
            (LocationsTab.Frequent, "Frequent", "nc_FrequentDirectories"),
        })
        {
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (Services.MenuIcons.Create(icon) is { } glyph)
            {
                header.Children.Add(new Viewbox { Width = 13, Height = 13, Child = glyph });
            }
            header.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Tag = tab, Focusable = false, Classes = { "loctab" }, Content = header };
            button.Click += (_, _) =>
            {
                ShowLocationsTab(tab);
                _locationFilter?.Focus();
            };
            _locationTabs.Children.Add(button);
        }
        _locationFilter = new TextBox { PlaceholderText = "Search folders", Margin = new Thickness(6, 8, 6, 6), MinHeight = 30, FontSize = 13 };
        _locationFilter.TextChanged += (_, _) => FillLocations(0);
        _locationFilter.AddHandler(KeyDownEvent, OnLocationsKeyDown, RoutingStrategies.Tunnel);
        _locationList = new ListBox { Classes = { "drivelist" }, MaxHeight = 320, Margin = new Thickness(2, 0, 2, 2) };
        _locationList.AddHandler(KeyDownEvent, OnLocationsKeyDown, RoutingStrategies.Tunnel);
        _locationList.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left
                && (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: LocationEntry entry })
            {
                e.Handled = true;
                _ = OpenLocationAsync(entry);
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        _locationFoot = new Button { Classes = { "locfoot" }, Focusable = false, Margin = new Thickness(2, 4, 2, 2) };
        _locationFoot.Click += async (_, _) =>
        {
            _locations!.IsOpen = false;
            if (MainViewModel is { } main)
            {
                await main.ExecuteAsync(_locationTab switch
                {
                    LocationsTab.Favorites => "nc_ConfigDirHotlist",
                    LocationsTab.Recent => "nc_DirectoryHistory",
                    _ => "nc_FrequentDirectories",
                });
            }
        };
        var content = new DockPanel();
        DockPanel.SetDock(_locationTabs, Dock.Top);
        var tabLine = new Border { Height = 1, [!Border.BackgroundProperty] = Resource("NcMwStrokeBrush") };
        DockPanel.SetDock(tabLine, Dock.Top);
        DockPanel.SetDock(_locationFilter, Dock.Top);
        var footLine = new Border { Height = 1, Margin = new Thickness(0, 2, 0, 0), [!Border.BackgroundProperty] = Resource("NcMwStrokeBrush") };
        var foot = new StackPanel { Children = { footLine, _locationFoot } };
        DockPanel.SetDock(foot, Dock.Bottom);
        content.Children.Add(_locationTabs);
        content.Children.Add(tabLine);
        content.Children.Add(_locationFilter);
        content.Children.Add(foot);
        content.Children.Add(_locationList);
        var popup = new Popup
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            PlacementTarget = _locationsButton,
            HorizontalOffset = 8,
            IsLightDismissEnabled = true,
            Child = new Border { Classes = { "mwpopup" }, Width = 400, Child = content },
        };
        popup.Opened += (_, _) => _locationsButton!.Classes.Set("open", true);
        popup.Closed += (_, _) => _locationsButton!.Classes.Set("open", false);
        return popup;
    }

    /// <summary>Opens the Locations list on its favorites, the filter focused.</summary>
    public void OpenLocations(LocationsTab tab = LocationsTab.Favorites)
    {
        if (_locations is null || _vm is null)
        {
            return;
        }
        _locationFilter!.Text = string.Empty;
        ShowLocationsTab(tab);
        _locations.IsOpen = true;
        Dispatcher.UIThread.Post(() => _locationFilter.Focus(), DispatcherPriority.Input);
    }

    private void ShowLocationsTab(LocationsTab tab)
    {
        _locationTab = tab;
        foreach (var button in _locationTabs!.Children.OfType<Button>())
        {
            button.Classes.Set("selected", Equals(button.Tag, tab));
        }
        _locationFoot!.Content = tab switch
        {
            LocationsTab.Favorites => "Edit Hotlist...",
            LocationsTab.Recent => "Folder history...",
            _ => "Most frequently used...",
        };
        FillLocations(0);
    }

    private void FillLocations(int selectedIndex)
    {
        if (_locationList is null || _vm is not { } panel || MainViewModel is not { } main)
        {
            return;
        }
        _locationList.Items.Clear();
        var filter = _locationFilter?.Text?.Trim() ?? string.Empty;
        var entries = main.Locations(panel, _locationTab)
            .Where(e => filter.Length == 0 || e.PathText.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || e.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        foreach (var entry in entries)
        {
            _locationList.Items.Add(new ListBoxItem { DataContext = entry, Content = LocationRow(entry) });
        }
        if (entries.Count == 0)
        {
            var text = filter.Length > 0 ? "No matching folders"
                : _locationTab == LocationsTab.Favorites ? "No favorites yet: the star adds the panel's folder."
                : "Nothing here yet.";
            _locationList.Items.Add(new ListBoxItem
            {
                Classes = { "header" },
                Focusable = false,
                Content = new TextBlock { Text = text, Margin = new Thickness(0, 10), HorizontalAlignment = HorizontalAlignment.Center, [!TextBlock.ForegroundProperty] = Resource("NcFaintBrush") },
            });
            return;
        }
        _locationList.SelectedIndex = Math.Clamp(selectedIndex, 0, entries.Count - 1);
    }

    private Control LocationRow(LocationEntry entry)
    {
        var row = new DockPanel();
        var icon = new PathIcon { Width = 15, Height = 15, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center,
            [!PathIcon.DataProperty] = Resource("MiFolderOpen"), [!PathIcon.ForegroundProperty] = Resource("FmFolderBrush") };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        if (entry.Meta.Length > 0)
        {
            var meta = new TextBlock { Text = entry.Meta, Classes = { "locmeta", "noloc" }, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(meta, Dock.Right);
            row.Children.Add(meta);
        }
        if (entry.IsFavorite && _locationTab != LocationsTab.Favorites)
        {
            var star = new TextBlock { Text = "★", Foreground = new SolidColorBrush(Color.Parse("#F2C14E")), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(star, "In favorites");
            DockPanel.SetDock(star, Dock.Right);
            row.Children.Add(star);
        }
        row.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = entry.Name, Classes = { "noloc" }, FontSize = 13, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = entry.PathText, Classes = { "noloc", "locpath" } },
            },
        });
        return row;
    }

    private void OnLocationsKeyDown(object? sender, KeyEventArgs e)
    {
        var list = _locationList!;
        var count = list.Items.OfType<ListBoxItem>().Count(i => i.DataContext is LocationEntry);
        switch (e.Key)
        {
            case Key.Down or Key.Up when count > 0:
                list.SelectedIndex = ((list.SelectedIndex < 0 ? 0 : list.SelectedIndex) + (e.Key == Key.Down ? 1 : -1) + count) % count;
                list.ScrollIntoView(list.SelectedIndex);
                e.Handled = true;
                break;
            case Key.Enter:
                if ((list.SelectedItem as ListBoxItem)?.DataContext is LocationEntry entry)
                {
                    _ = OpenLocationAsync(entry);
                }
                e.Handled = true;
                break;
            case Key.Tab:
                var next = ((int)_locationTab + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 2 : 1)) % 3;
                ShowLocationsTab((LocationsTab)next);
                _locationFilter!.Focus();
                e.Handled = true;
                break;
            case Key.Escape:
                _locations!.IsOpen = false;
                FocusList();
                e.Handled = true;
                break;
        }
    }

    private async Task OpenLocationAsync(LocationEntry entry)
    {
        _locations!.IsOpen = false;
        Activated?.Invoke(this, EventArgs.Empty);
        await entry.Open();
        FocusList();
    }
}
