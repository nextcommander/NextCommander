using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services.Icons;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Platform;

namespace NextCommander.App.Controls;

/// <summary>
/// The macOS look's sidebar (phase 3; the template docs/plans/macos-look-template.html), like Finder's: Favorites (the
/// user folders, Applications, then the hotlist's folders), Locations (the drives with a used-space bar and an eject
/// button for what can be ejected, the network, the trash) and Tags (colored dots: a click shows only the files with
/// the tag in the active panel, again shows all); Recent above them, Remotes (the saved connections) before Tags. A click opens the place in the active panel; the place the active
/// panel is in is marked. Its background is see-through: the window's vibrancy shows behind it.
/// </summary>
public sealed partial class MacSidebar : Border
{
    private readonly MainWindowViewModel _vm;
    private readonly StackPanel _list = new() { Spacing = 1, Margin = new Thickness(8, 6, 8, 10) };
    private readonly Dictionary<string, IImage?> _icons = [];
    private PanelViewModel? _panel;
    private bool _rebuildQueued;

    public MacSidebar(MainWindowViewModel vm)
    {
        _vm = vm;
        Width = Math.Clamp(vm.Settings.MacSidebarWidth, 150, 360);
        Tint();
        ActualThemeVariantChanged += (_, _) => Tint();
        Child = new ScrollViewer
        {
            Content = new Panel { Children = { _list, _overlay } },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        _vm.PropertyChanged += OnVmChanged;
        _vm.ButtonBarsChanged += OnSettingsApplied;
        _vm.HotlistChanged += OnSettingsApplied;
        _vm.SettingsApplied += OnSettingsApplied;
        _vm.Left.PropertyChanged += OnDrivesChanged;
        InitializeEditing();
        Follow(_vm.ActivePanel);
        Rebuild();
    }

    /// <summary>
    /// A see-through layer in the theme's own lightness over the system's blur: the blur follows the system's light / dark
    /// mode, not the program's theme, so a dark theme on a light system showed white text on light gray.
    /// </summary>
    private void Tint() => Background = TintFor(ActualThemeVariant);

    /// <summary>The sidebar's see-through layer for a theme variant (also the toolbar's part above the sidebar).</summary>
    internal static IBrush TintFor(Avalonia.Styling.ThemeVariant variant) => new SolidColorBrush(variant == Avalonia.Styling.ThemeVariant.Dark
        ? Color.FromArgb(0xC8, 0x24, 0x24, 0x24)
        : Color.FromArgb(0xB4, 0xEC, 0xEC, 0xEC));

    /// <summary>Stops following the view model (the sidebar is thrown away).</summary>
    public void Release()
    {
        _vm.PropertyChanged -= OnVmChanged;
        _vm.ButtonBarsChanged -= OnSettingsApplied;
        _vm.HotlistChanged -= OnSettingsApplied;
        _vm.SettingsApplied -= OnSettingsApplied;
        _vm.Left.PropertyChanged -= OnDrivesChanged;
        Follow(null);
    }

    /// <summary>The texts of the rows (tests).</summary>
    internal IEnumerable<string> RowTexts => _list.Children.OfType<Border>().Select(b => b.Tag as string ?? string.Empty);

    /// <summary>The tips of a row's buttons (tests: "Eject", "Disconnect").</summary>
    internal IEnumerable<string> ButtonTips(string row) => _list.Children.OfType<Border>().Where(b => b.Tag as string == row)
        .SelectMany(b => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(b).Concat(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(b).OfType<Avalonia.Visual>()))
        .OfType<Button>().Distinct().Select(b => ToolTip.GetTip(b) as string ?? string.Empty);

    /// <summary>Presses a row's button with this tip (tests).</summary>
    internal void PressButton(string row, string tip) => _list.Children.OfType<Border>().Where(b => b.Tag as string == row)
        .SelectMany(b => Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(b)).OfType<Button>()
        .First(b => ToolTip.GetTip(b) as string == tip).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    /// <summary>The section headers in their order (tests).</summary>
    internal IEnumerable<string> HeaderTexts => _list.Children.OfType<DockPanel>().Select(d => (d.Tag as string ?? string.Empty).Replace("header:", string.Empty, StringComparison.Ordinal));

    /// <summary>Opens the row with this text as a click would (tests).</summary>
    internal void Click(string text) =>
        _list.Children.OfType<Border>().First(b => b.Tag as string == text).RaiseEvent(new RoutedClick());

    private void OnSettingsApplied(object? sender, EventArgs e) => QueueRebuild();

    private void OnDrivesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PanelViewModel.Drives))
        {
            QueueRebuild();
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainWindowViewModel.ActivePanel) or nameof(MainWindowViewModel.ActiveSide))
        {
            Follow(_vm.ActivePanel);
            QueueRebuild();
        }
    }

    private void Follow(PanelViewModel? panel)
    {
        if (ReferenceEquals(panel, _panel))
        {
            return;
        }
        if (_panel is not null)
        {
            _panel.PropertyChanged -= OnPanelChanged;
        }
        _panel = panel;
        if (_panel is not null)
        {
            _panel.PropertyChanged += OnPanelChanged;
        }
    }

    private void OnPanelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PanelViewModel.CurrentPath) or nameof(PanelViewModel.TagFilter) or nameof(PanelViewModel.VirtualTitle))
        {
            QueueRebuild();
        }
    }

    private void QueueRebuild()
    {
        if (_rebuildQueued)
        {
            return;
        }
        _rebuildQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _rebuildQueued = false;
            Rebuild();
        }, DispatcherPriority.Background);
    }

    /// <summary>Makes the rows again (cheap: a few dozen; the icons are kept).</summary>
    internal void Rebuild()
    {
        _rebuildQueued = false;
        _list.Children.Clear();
        _rows.Clear();
        _favoritesEnd = 0;
        var panel = _vm.ActivePanel;
        var here = panel.CurrentPath is { IsLocal: true } local ? local.Path.TrimEnd('/') : null;
        if (here is { Length: 0 })
        {
            here = "/";
        }

        // Finder's Recents: the recently opened files in the panel (user's request, 12 December 2026), above the groups
        // named "Recents" as in Finder (user's request, 20 December 2026: the sidebar as Finder's)
        if (Shows(MacSidebarItems.Recents))
        {
            Row("Recents", null, panel.VirtualTitle == MainWindowViewModel.RecentFilesTitle, _vm.ShowRecentFilesAsync, custom: StrokedGlyph(RecentGlyph),
                info: new RowInfo(MacSidebarItems.Recents));
        }
        if ((OperatingSystem.IsMacOS() || _vm.SharedFilesOverride is not null) && Shows(MacSidebarItems.Shared))
        {
            // Finder's Shared below it (user's request, 13 December 2026)
            Row("Shared", null, panel.VirtualTitle == MainWindowViewModel.SharedFilesTitle, _vm.ShowSharedFilesAsync, custom: StrokedGlyph(SharedGlyph),
                info: new RowInfo(MacSidebarItems.Shared));
        }
        if (Header("Favorites"))
        {
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (id, name, path, symbol) in UserFolders())
            {
                if (Shows(id) && Directory.Exists(path) && shown.Add(path))
                {
                    // Finder's sidebar symbols in the accent color, not the folders' icons (user's request, 13 December 2026);
                    // Applications as Finder shows it: every app, Apple's own in /System/Applications too (16 December 2026)
                    var isApplications = path == "/Applications";
                    Row(name, null, isApplications ? panel.VirtualTitle == MainWindowViewModel.ApplicationsTitle || path == here : path == here,
                        isApplications ? _vm.ShowApplicationsAsync : () => panel.NavigateAsync(VfsPath.Local(path)), custom: StrokedGlyph(symbol),
                        info: new RowInfo(id, VfsPath.Local(path), InFavorites: true));
                }
            }
            foreach (var favorite in _vm.Locations(panel, LocationsTab.Favorites))
            {
                if (!shown.Add(favorite.PathText))
                {
                    continue;
                }
                var isHere = panel.CurrentPath is { } current && current.ToDisplayString().TrimEnd('/') == favorite.PathText.TrimEnd('/');
                Row(favorite.Name, Directory.Exists(favorite.PathText) ? Icon(favorite.PathText) : null, isHere, favorite.Open,
                    info: new RowInfo(null, VfsPath.TryParse(favorite.PathText, out var target) ? target : null, favorite.Hotlist, InFavorites: true));
            }
            _favoritesEnd = _list.Children.Count;
        }

        if (Header("Locations"))
        {
            // as Finder's (user's request, 20 December 2026): iCloud Drive, the home folder, the disks, AirDrop, Trash, each
            // with Finder's gray symbol; the used-space bars kept
            var iCloud = ICloudDrivePath();
            if (iCloud is not null && Shows(MacSidebarItems.ICloudDrive))
            {
                // always there, as in Finder (user's request, 20 December 2026); while iCloud Drive is not on this Mac
                // (its folder missing) the row opens the system's iCloud settings
                Row("iCloud Drive", null, here is not null && IsAtOrUnder(here, iCloud),
                    () => Directory.Exists(iCloud) ? panel.NavigateAsync(VfsPath.Local(iCloud)) : OpenICloudSettingsAsync(),
                    custom: StrokedGlyph(CloudGlyph, muted: true),
                    info: new RowInfo(MacSidebarItems.ICloudDrive, Directory.Exists(iCloud) ? VfsPath.Local(iCloud) : null));
            }
            var home = KnownFolders.Home;
            if (Shows(MacSidebarItems.Home) && Directory.Exists(home))
            {
                Row(Services.MacUser.NameOf(home), null, home.TrimEnd('/') == here, () => panel.NavigateAsync(VfsPath.Local(home)),
                    custom: StrokedGlyph(HomeGlyph, muted: true), noloc: true, // the account's full name, as Finder
                    info: new RowInfo(MacSidebarItems.Home, VfsPath.Local(home)));
            }
            foreach (var drive in _vm.Left.Drives.Where(d => d.Kind is DriveKind.Fixed or DriveKind.Removable or DriveKind.Network or DriveKind.Optical
                         or DriveKind.Phone or DriveKind.CloudFolder or DriveKind.Other))
            {
                var root = drive.RootPath.Length > 1 ? drive.RootPath.TrimEnd('/') : drive.RootPath;
                if (iCloud is not null && root == iCloud.TrimEnd('/'))
                {
                    continue; // shown above
                }
                var name = root == "/" && SystemDiskName() is { } disk ? disk : string.IsNullOrEmpty(drive.Label) ? drive.Name : drive.Label;
                var ejectable = OperatingSystem.IsMacOS() && root.Length > 0 && Platform.MacOS.MacVolumes.CanEject(root);
                var itemId = DriveItemId(drive, ejectable);
                if (!Shows(itemId))
                {
                    continue;
                }
                var driveInfo = new RowInfo(itemId, root.Length > 0 && VfsPath.TryParse(drive.RootPath, out var drivePath) ? drivePath : null);
                Func<Task>? eject = ejectable ? () => _vm.EjectAsync(root) : null;
                double? usage = drive.TotalSize > 0 && !ejectable ? 1 - ((double)drive.FreeSpace / drive.TotalSize) : null; // kept (user's request)
                if (drive.Kind is DriveKind.Fixed or DriveKind.Removable or DriveKind.Optical or DriveKind.Network)
                {
                    Row(name, null, root == here, () => panel.ChangeDriveAsync(drive), usage: usage, eject: eject, noloc: true,
                        custom: StrokedGlyph(drive.Kind == DriveKind.Network ? NetworkDiskGlyph : DiskGlyph, muted: true), info: driveInfo);
                    continue;
                }
                // a phone or another cloud client's folder keeps its own picture
                var icon = (root.Length > 0 && Directory.Exists(root) ? Icon(root) : null) ?? DriveIconConverter.IconFor(drive);
                Row(name, icon, root == here, () => panel.ChangeDriveAsync(drive), usage: usage, eject: eject, noloc: true,
                    glyph: icon is null ? IconPacks.Glyph(DriveIconConverter.GlyphKeyOf(drive)) : null, info: driveInfo);
            }
            if (Shows(MacSidebarItems.AirDrop) && (Directory.Exists(AirDropApp) || AirDropOverride is not null))
            {
                Row("AirDrop", null, false, OpenAirDropAsync, custom: StrokedGlyph(AirDropGlyph, muted: true),
                    info: new RowInfo(MacSidebarItems.AirDrop, IsAirDrop: true));
            }
            if (Shows(MacSidebarItems.Network))
            {
                // left out at first, as in Finder; Settings > Layout > Sidebar shows it
                Row("Network", null, panel.CurrentPath?.Scheme == new Uri(DriveItem.NetworkEntry.RootPath).Scheme,
                    () => panel.ChangeDriveAsync(DriveItem.NetworkEntry), custom: StrokedGlyph(NetworkGlyph, muted: true),
                    info: new RowInfo(MacSidebarItems.Network));
            }
            if (Shows(MacSidebarItems.Trash))
            {
                Row("Trash", null, panel.CurrentPath?.Scheme == Platform.Trash.TrashFileSystemProvider.TrashScheme,
                    () => panel.ChangeDriveAsync(DriveItem.TrashEntry), custom: StrokedGlyph(TrashGlyph, muted: true),
                    info: new RowInfo(MacSidebarItems.Trash, IsTrash: true));
            }
        }
        if (Shows(MacSidebarItems.Remotes))
        {
            Remotes();
        }
        if (Shows(MacSidebarItems.Tags))
        {
            Tags(panel);
        }
    }

    /// <summary>The saved connections (user's request, 12 December 2026): a click connects the active panel.</summary>
    private void Remotes()
    {
        if (_vm.SavedConnections is not { Count: > 0 } connections || !Header("Remotes"))
        {
            return;
        }
        foreach (var connection in connections.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var name = connection.Name;
            // an open one ends with Finder's eject button, which disconnects it (user's request, 13 December 2026)
            Row(name, null, _vm.IsOnConnection(connection), () => _vm.ExecuteAsync("nc_OpenConnection \"" + name + "\""), noloc: true,
                custom: Services.Icons.BrandIcons.Create(connection.Protocol),
                eject: _vm.IsConnectionOpen(connection) ? () => _vm.DisconnectConnectionAsync(connection) : null, ejectTip: "Disconnect",
                info: new RowInfo(MacSidebarItems.Remotes));
        }
    }

    private void Tags(PanelViewModel panel)
    {
        if (_vm.Settings.Tags is { Count: > 0 } tags && Header("Tags"))
        {
            foreach (var tag in tags.Where(t => !string.IsNullOrWhiteSpace(t.Name)))
            {
                var name = tag.Name;
                var on = string.Equals(panel.TagFilter, name, StringComparison.OrdinalIgnoreCase);
                Row(name, null, on, () =>
                {
                    panel.TagFilter = on ? null : name;
                    return Task.CompletedTask;
                }, dot: Color.TryParse(tag.Color, out var color) ? color : Colors.Gray, noloc: true, info: new RowInfo(MacSidebarItems.Tags));
            }
        }
    }

    private static string? s_systemDiskName;

    /// <summary>The system disk's name as Finder shows it ("Macintosh HD"): the link in /Volumes that leads to "/".</summary>
    internal static string? SystemDiskName()
    {
        if (s_systemDiskName is not null || !OperatingSystem.IsMacOS())
        {
            return s_systemDiskName;
        }
        try
        {
            s_systemDiskName = new DirectoryInfo("/Volumes").EnumerateDirectories()
                .FirstOrDefault(d => d.LinkTarget is "/" or "/System/Volumes/Data")?.Name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return s_systemDiskName;
    }

    private static IEnumerable<(string Id, string Name, string Path, string Symbol)> UserFolders()
    {
        yield return (MacSidebarItems.Applications, "Applications", "/Applications", ApplicationsGlyph);
        yield return (MacSidebarItems.Desktop, "Desktop", KnownFolders.Desktop, DesktopGlyph);
        yield return (MacSidebarItems.Documents, "Documents", KnownFolders.Documents, DocumentsGlyph);
        yield return (MacSidebarItems.Downloads, "Downloads", KnownFolders.Downloads, DownloadsGlyph);
    }

    // Finder's sidebar symbols (16 × 16, stroked): the App Store's A of Applications, SF Symbols' menubar.dock.rectangle,
    // doc, arrow.down.circle and house
    private const string ApplicationsGlyph = "M3,14.5 L9.4,3.2 M6.6,3.2 L13,14.5 M2,11.5 L14,11.5";
    private const string DesktopGlyph = "M2.5,3 H13.5 A1.5,1.5 0 0 1 15,4.5 V11.5 A1.5,1.5 0 0 1 13.5,13 H2.5 A1.5,1.5 0 0 1 1,11.5 V4.5 A1.5,1.5 0 0 1 2.5,3 Z M3.5,10.5 H12.5";
    private const string DocumentsGlyph = "M4.5,1.5 H9 L13,5.5 V13 A1.5,1.5 0 0 1 11.5,14.5 H4.5 A1.5,1.5 0 0 1 3,13 V3 A1.5,1.5 0 0 1 4.5,1.5 Z M9,1.5 V5.5 H13";
    private const string DownloadsGlyph = "M14.5,8 A6.5,6.5 0 1 1 1.5,8 A6.5,6.5 0 1 1 14.5,8 Z M8,4.5 V11 M5.3,8.4 L8,11.1 L10.7,8.4";
    private const string HomeGlyph = "M1.5,7.8 L8,2.2 L14.5,7.8 M3.5,6.3 V13.5 H12.5 V6.3 M6.5,13.5 V10 H9.5 V13.5";

    // Finder's gray Locations symbols (16 × 16, stroked): icloud, internaldrive, a network disk, airdrop and trash
    private const string CloudGlyph = "M4.6,12.5 H11.8 A2.9,2.9 0 0 0 12.2,6.7 A4.2,4.2 0 0 0 4.2,7.4 A2.55,2.55 0 0 0 4.6,12.5 Z";
    private const string DiskGlyph = "M3,4 H13 A1.5,1.5 0 0 1 14.5,5.5 V10.5 A1.5,1.5 0 0 1 13,12 H3 A1.5,1.5 0 0 1 1.5,10.5 V5.5 A1.5,1.5 0 0 1 3,4 Z M1.5,8.6 H14.5 M3.8,10.3 H4.4 M5.6,10.3 H6.2";
    private const string NetworkDiskGlyph = "M3,2.5 H13 A1.5,1.5 0 0 1 14.5,4 V7.5 A1.5,1.5 0 0 1 13,9 H3 A1.5,1.5 0 0 1 1.5,7.5 V4 A1.5,1.5 0 0 1 3,2.5 Z M8,9 V12 M2.5,13.5 H13.5 M8,12 V13.5";
    private const string AirDropGlyph = "M9.2,8 A1.2,1.2 0 1 1 6.8,8 A1.2,1.2 0 1 1 9.2,8 Z M5.5,10.5 A3.5,3.5 0 1 1 10.5,10.5 M3.4,12.6 A6.5,6.5 0 1 1 12.6,12.6";
    private const string NetworkGlyph = "M14.5,8 A6.5,6.5 0 1 1 1.5,8 A6.5,6.5 0 1 1 14.5,8 Z M1.5,8 H14.5 M8,1.5 C5.8,3.6 5.8,12.4 8,14.5 M8,1.5 C10.2,3.6 10.2,12.4 8,14.5";
    private const string TrashGlyph = "M2.5,4 H13.5 M6,4 V2.5 H10 V4 M3.8,4 L4.6,14 H11.4 L12.2,4 M6.5,6.5 V11.5 M9.5,6.5 V11.5";

    /// <summary>Finder's AirDrop window, opened by the AirDrop row.</summary>
    private const string AirDropApp = "/System/Library/CoreServices/Finder.app/Contents/Applications/AirDrop.app";

    /// <summary>iCloud Drive's folder ("~/Library/Mobile Documents/com~apple~CloudDocs"), null outside macOS.</summary>
    internal static string? ICloudDrivePath() => OperatingSystem.IsMacOS()
        ? Path.Combine(KnownFolders.Home, "Library", "Mobile Documents", "com~apple~CloudDocs")
        : null;

    private static bool IsAtOrUnder(string path, string folder) =>
        path == folder.TrimEnd('/') || path.StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal);

    /// <summary>Tests: what the AirDrop row opens instead of Finder's window.</summary>
    internal static Func<Task>? AirDropOverride { get; set; }

    private static Task OpenAirDropAsync() => AirDropOverride is { } fake ? fake() : OpenAsync("-a", AirDropApp);

    /// <summary>Tests: what the iCloud Drive row opens instead of the system's settings while the folder is missing.</summary>
    internal static Func<Task>? ICloudSettingsOverride { get; set; }

    /// <summary>System Settings at the Apple Account's iCloud page, where iCloud Drive is turned on.</summary>
    private static Task OpenICloudSettingsAsync() => ICloudSettingsOverride is { } fake
        ? fake()
        : OpenAsync("x-apple.systempreferences:com.apple.systempreferences.AppleIDSettings?iCloud");

    private static Task OpenAsync(params string[] arguments)
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("open", arguments) { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Serilog.Log.Warning(ex, "{Target} could not be opened", string.Join(' ', arguments));
        }
        return Task.CompletedTask;
    }

    private IImage? Icon(string path)
    {
        if (!_icons.TryGetValue(path, out var icon))
        {
            icon = OperatingSystem.IsMacOS() ? SystemFolderIcons.MacIcon(path, 32) : null;
            _icons[path] = icon;
        }
        return icon;
    }

    /// <summary>Finder's clock of Recents (16 × 16, stroked).</summary>
    private const string SharedGlyph = "M6,7 A2.5,2.5 0 1 1 6,2 A2.5,2.5 0 1 1 6,7 Z M1.5,13.5 C1.5,10.5 3.5,9 6,9 C8.5,9 10.5,10.5 10.5,13.5 M11,7 A2,2 0 1 0 11,3 M12,9.2 C13.6,9.6 14.5,11 14.5,13";

    private const string RecentGlyph = "M14.5,8 A6.5,6.5 0 1 1 1.5,8 A6.5,6.5 0 1 1 14.5,8 Z M8,4.5 V8 L10.5,9.5";

    private bool Collapsed(string section) => _vm.Settings.MacSidebarCollapsed.Contains(section);

    /// <summary>
    /// A section's header; a click folds or unfolds the section (user's request, 12 December 2026; kept in the
    /// settings), its chevron shown while the mouse is over it, as in Finder. True: the section's rows follow.
    /// </summary>
    private bool Header(string text)
    {
        var collapsed = Collapsed(text);
        var chevron = new TextBlock
        {
            Text = collapsed ? "›" : "⌄",
            FontSize = collapsed ? 14 : 12,
            Opacity = 0,
            Classes = { "noloc" },
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, collapsed ? 0 : -6, 6, 0),
        };
        DockPanel.SetDock(chevron, Dock.Right);
        var header = new DockPanel
        {
            Background = Brushes.Transparent,
            Margin = new Thickness(8, _list.Children.Count == 0 ? 2 : 12, 0, 4),
            Tag = "header:" + text,
            Cursor = new Cursor(StandardCursorType.Arrow),
            Children =
            {
                chevron,
                new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        header.PointerEntered += (_, _) => chevron.Opacity = 0.6;
        header.PointerExited += (_, _) => chevron.Opacity = 0;
        header.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                ToggleSection(text);
            }
        };
        _list.Children.Add(header);
        return !collapsed;
    }

    /// <summary>Folds or unfolds a section (tests call it as a click on the header would).</summary>
    internal void ToggleSection(string section)
    {
        var folded = _vm.Settings.MacSidebarCollapsed;
        if (!folded.Remove(section))
        {
            folded.Add(section);
        }
        _vm.SaveSettings();
        Rebuild();
    }

    private void Row(string text, IImage? icon, bool selected, Func<Task> open, double? usage = null, Func<Task>? eject = null, Color? dot = null,
        bool noloc = false, Geometry? glyph = null, Control? custom = null, string ejectTip = "Eject", RowInfo? info = null)
    {
        var line = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
        if (eject is not null)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = "⏏", FontSize = 12, Classes = { "noloc" } },
                Padding = new Thickness(4, 0),
                Background = Brushes.Transparent,
                BorderThickness = default,
                Focusable = false,
                Opacity = 0.6,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(button, ejectTip);
            Avalonia.Automation.AutomationProperties.SetName(button, ejectTip);
            button.Click += async (_, e) =>
            {
                e.Handled = true;
                await eject();
                Rebuild();
            };
            DockPanel.SetDock(button, Dock.Right);
            line.Children.Add(button);
        }
        else if (usage is { } used)
        {
            var bar = new Border
            {
                Width = 30,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 2, 0),
                ClipToBounds = true,
                Child = new Border
                {
                    Width = 30 * Math.Clamp(used, 0, 1),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    CornerRadius = new CornerRadius(2),
                },
            };
            bar[!BackgroundProperty] = bar.GetResourceObservable("NcMwStrokeBrush").ToBinding();
            ((Border)bar.Child)[!BackgroundProperty] = bar.GetResourceObservable("NcMutedBrush").ToBinding();
            DockPanel.SetDock(bar, Dock.Right);
            line.Children.Add(bar);
        }
        Control mark = custom is not null
            ? Sized(custom)
            : dot is { } color
            ? new Ellipse(color)
            : icon is not null
                ? new Image { Source = icon, Width = 16, Height = 16 }
                : glyph is not null
                    ? Glyph(glyph)
                    : new Border { Width = 16, Height = 16 };
        mark.Margin = new Thickness(0, 0, 8, 0);
        mark.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(mark, Dock.Left);
        line.Children.Add(mark);
        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = selected ? FontWeight.Medium : FontWeight.Normal,
        };
        if (noloc)
        {
            label.Classes.Add("noloc");
        }
        line.Children.Add(label);

        var row = new Border
        {
            Height = 28,
            Padding = new Thickness(8, 0, 4, 0),
            CornerRadius = new CornerRadius(7),
            Child = line,
            Tag = text,
            Cursor = new Cursor(StandardCursorType.Arrow),
            Classes = { "macsb" },
        };
        row.Classes.Set("on", selected);
        row.PointerReleased += async (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left && !EndsDrag(row))
            {
                await OpenAsync(open);
            }
        };
        row.AddHandler(RoutedClick.Event, async (_, _) => await OpenAsync(open));
        _list.Children.Add(row);
        AttachEditing(row, info ?? new RowInfo(null));
    }

    private static Control Sized(Control control)
    {
        control.Width = 16;
        control.Height = 16;
        return control;
    }

    /// <summary>A stroked symbol: the accent color (Favorites), or Finder's gray of Locations (<paramref name="muted"/>).</summary>
    private static Avalonia.Controls.Shapes.Path StrokedGlyph(string data, bool muted = false)
    {
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = Geometry.Parse(data),
            Width = 16,
            Height = 16,
            StrokeThickness = 1.5,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
        };
        path[!Avalonia.Controls.Shapes.Shape.StrokeProperty] = path.GetResourceObservable(muted ? "SystemControlForegroundBaseMediumBrush" : "SystemControlHighlightAccentBrush").ToBinding();
        return path;
    }

    /// <summary>The program's own glyph of a place the system gives no picture for (a phone).</summary>
    private static PathIcon Glyph(Geometry data)
    {
        var icon = new PathIcon { Data = data, Width = 16, Height = 16 };
        icon[!PathIcon.ForegroundProperty] = icon.GetResourceObservable("SystemControlHighlightAccentBrush").ToBinding();
        return icon;
    }

    private async Task OpenAsync(Func<Task> open)
    {
        await open();
        _vm.RequestPaneFocus();
        Rebuild();
    }

    /// <summary>A colored tag dot.</summary>
    private sealed class Ellipse : Border
    {
        public Ellipse(Color color)
        {
            // a little larger than before (user's request, 12 December 2026)
            Width = 13;
            Height = 13;
            CornerRadius = new CornerRadius(6.5);
            Background = new SolidColorBrush(color);
            Margin = new Thickness(1.5, 0, 1.5, 0);
        }
    }

    /// <summary>A click from code (tests).</summary>
    private sealed class RoutedClick : Avalonia.Interactivity.RoutedEventArgs
    {
        public static readonly Avalonia.Interactivity.RoutedEvent<RoutedClick> Event =
            Avalonia.Interactivity.RoutedEvent.Register<Border, RoutedClick>("MacSidebarClick", Avalonia.Interactivity.RoutingStrategies.Direct);

        public RoutedClick()
            : base(Event)
        {
        }
    }
}
