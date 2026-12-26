using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;

namespace NextCommander.App.Views;

public partial class FilePanelView : UserControl
{
    private static readonly (string Header, string? Gesture, string Command)[] s_menu =
    [
        ("Open", "Enter", "nc_Open"),
        ("Open in new tab", "Ctrl+Up", "nc_OpenDirInNewTab"),
        // the system's apps for the selection, filled when the submenu opens
        ("Open with", null, OpenWithTag),
        ("View", "F3", "nc_List"),
        // macOS: the system's Quick Look panel
        ("Quick Look", "Meta+Y", "nc_QuickLook"),
        // pictures, videos and PDFs one by one over the whole screen (shown while the panel has any)
        ("Gallery", "F11", "nc_Gallery"),
        ("Edit", "F4", "nc_Edit"),
        ("-", null, string.Empty),
        ("Copy (clipboard)", "Ctrl+C", "nc_CopyToClipboard"),
        ("Cut (clipboard)", "Ctrl+X", "nc_CutToClipboard"),
        ("Paste", "Ctrl+V", "nc_PasteFromClipboard"),
        ("-", null, string.Empty),
        ("Copy...", "F5", "nc_Copy"),
        ("Move...", "F6", "nc_RenMov"),
        ("Rename", "Shift+F6", "nc_RenameOnly"),
        ("Delete", "F8", "nc_Delete"),
        ("Pack...", "Alt+F5", "nc_PackFiles"),
        // shown only while the selection holds archives
        ("Compare archives...", null, "nc_CompareArchives"),
        // shown only on a disc image the system can mount (.iso)
        ("Mount disc image", null, "nc_MountImage"),
        ("Unmount disc image", null, "nc_UnmountImage"),
        // macOS: on a .dmg, an app or an installer package; Linux: on a .deb / .rpm
        ("Install...", null, "nc_InstallApp"),
        // macOS: on an external disk or a mounted disk image (the volume under the cursor or the panel's)
        ("Eject", null, "nc_Eject"),
        ("-", null, string.Empty),
        ("Copy full path", "Ctrl+Shift+C", "nc_CopyFullNamesToClip"),
        // shown only where links can be made (S3, Azure, cloud drives)
        ("Copy share link...", null, "nc_CopyShareLink"),
        // macOS: the system's share services (AirDrop, Messages, Mail ...) for local files, as a submenu
        ("Share", null, "nc_Share"),
        // macOS: the selected local files straight to the AirDrop window
        ("Send with AirDrop", null, "nc_AirDrop"),
        // macOS: iCloud Drive and the other cloud clients (shown by what the selection is)
        (OperatingSystem.IsWindows() ? "Always keep on this device" : "Download now", null, "nc_CloudDownload"),
        (OperatingSystem.IsWindows() ? "Free up space" : "Remove download", null, "nc_CloudRemoveDownload"),
        // Time Machine / shadow copies of the local item under the cursor
        ("Previous versions...", null, "nc_PreviousVersions"),
        ("Create link...", null, "nc_CreateLink"),
        // the programs keeping the local item open
        ("Who is using it?", null, "nc_WhoUsesFile"),
        // offline OCR of the selected pictures / PDFs
        ("Text in the picture", null, "nc_PictureText"),
        // photos, Office / OpenDocument files, PDFs of this computer (and local folders): their people and places
        ("Remove personal data...", null, "nc_RemovePersonalData"),
        // the selected songs' tags (shown while the selection holds songs TagLib# writes)
        ("Edit music tags...", null, "nc_EditMusicTags"),
        // documents to convert to PDF (LibreOffice), the selected local PDFs: merge, split, rotate, delete pages (a submenu)
        ("PDF tools", null, PdfToolsTag),
        // age / GnuPG: shown by what the selection is
        ("Encrypt...", null, "nc_Encrypt"),
        ("Decrypt...", null, "nc_Decrypt"),
        ("Add to Hotlist", null, "nc_AddToHotlist"),
        ("Add to pool...", "Alt+Insert", "nc_AddToPool"),
        ("Show in system file manager", "Ctrl+Shift+E", "nc_RevealInExplorer"),
        ("Open in the internal terminal", null, "nc_InternalTerminalHere"),
        // shown only while the panel shows the trash
        ("-", null, TrashOnly),
        ("Restore from the trash", null, "nc_RestoreFromTrash"),
        ("Empty the trash...", null, "nc_EmptyTrash"),
        // shown only while the panel shows a selection pool (in place of Delete, which takes items out of it there)
        ("-", null, PoolOnly),
        ("Remove from pool", "Delete", "nc_RemoveFromPool"),
        ("Delete the files...", null, "nc_DeletePoolFiles"),
        ("Empty the pool...", null, "nc_ClearPool"),
    ];

    private const string TrashOnly = "trash";

    private const string PdfToolsTag = "pdf.tools";

    private const string PoolOnly = "pool";

    private static bool IsTrashOnly(object? tag) => tag is TrashOnly or "nc_RestoreFromTrash" or "nc_EmptyTrash";

    private static bool IsPoolOnly(object? tag) => tag is PoolOnly or "nc_RemoveFromPool" or "nc_DeletePoolFiles" or "nc_ClearPool";

    private static bool IsImageOnly(object? tag) => tag is "nc_MountImage" or "nc_UnmountImage";

    /// <summary>The entry under the cursor is a disc image of this computer the system can mount (user's request, 21 November 2026).</summary>
    private bool CursorIsMountableImage() =>
        _vm?.CursorItem?.Entry is { IsDirectory: false, Path.IsLocal: true } entry && Platform.DiskImages.CanMount(entry.Name);

    /// <summary>macOS: the cursor on a .dmg, an app bundle or an installer package of this computer; Linux: on a .deb / .rpm (nc_InstallApp).</summary>
    private bool CursorIsInstallable() => CursorIsLinuxPackage() ||
        (OperatingSystem.IsMacOS() && _vm?.CursorItem?.Entry is { Path.IsLocal: true } entry
        && (Platform.DiskImages.IsAppleImage(entry.Name) || Platform.MacAppInstaller.IsPackage(entry.Name)
            || (Platform.MacApplications.IsBundle(entry.Path.Path) && !IsInstalled(entry.Path.Path))));

    /// <summary>Linux: the cursor on a .deb / .rpm of this computer (Enter offers to install it).</summary>
    private bool CursorIsLinuxPackage() =>
        Platform.Linux.LinuxPackageInstaller.Supported && _vm?.CursorItem?.Entry is { IsDirectory: false, Path.IsLocal: true } entry
        && Platform.Linux.LinuxPackageInstaller.IsPackage(entry.Name);

    /// <summary>An app already in an Applications folder: nothing to install (user's request, 12 December 2026).</summary>
    internal static bool IsInstalled(string app) =>
        Platform.MacApplications.Folders.Any(folder =>
            app.StartsWith(folder.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The menu's item Enter does, drawn bold as Finder and Explorer draw theirs (user's request, 12 December 2026):
    /// Install on a disk image or an installer package (Enter mounts the image and offers to install), else Open.
    /// </summary>
    private string DefaultMenuCommand() =>
        CursorIsLinuxPackage() || (OperatingSystem.IsMacOS() && _vm?.CursorItem?.Entry is { Path.IsLocal: true } entry
        && (Platform.DiskImages.IsAppleImage(entry.Name) || Platform.MacAppInstaller.IsPackage(entry.Name)))
            ? "nc_InstallApp"
            : "nc_Open";

    /// <summary>macOS: the volume nc_Eject would eject from this panel (the cursor's volume folder, else the panel's), or null.</summary>
    private string? VolumeHere()
    {
        if (!OperatingSystem.IsMacOS() || _vm is null)
        {
            return null;
        }
        if (_vm.CursorItem?.Entry is { IsDirectory: true, Path.IsLocal: true } folder && Platform.MacOS.MacVolumes.CanEject(folder.Path.Path))
        {
            return folder.Path.Path.TrimEnd('/');
        }
        return _vm.CurrentPath is { IsLocal: true } here ? Platform.MacOS.MacVolumes.VolumeOf(here.Path) : null;
    }

    private PanelViewModel? _vm;

    public FilePanelView()
    {
        InitializeComponent();
        WatchMacLook();
        InitializeFolderNotes();

        foreach (var list in new Control[] { Brief, Thumbs, Detail })
        {
            list.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
            list.AddHandler(PointerPressedEvent, (_, e) => CurrentModifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(KeyDownEvent, (_, e) => CurrentModifiers = e.KeyModifiers, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerMovedEvent, OnListPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerReleasedEvent, OnListPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.GotFocus += (_, _) => Activated?.Invoke(this, EventArgs.Empty);
            list.AddHandler(PointerReleasedEvent, OnRightButtonReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.AddHandler(PointerMovedEvent, OnRightPaintMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            list.ContextRequested += (_, e) =>
            {
                // Right button selection: a click marks; only a long press opens the menu (the timer opens it)
                if (_suppressContextMenu)
                {
                    _suppressContextMenu = false;
                    e.Handled = true;
                    return;
                }
                // the column headers have their own menu; the scroll bars none (the system's would be the folder's)
                if (list == Detail && e.TryGetPosition(Detail, out var headerAt) && Detail.IsHeader(headerAt))
                {
                    e.Handled = true;
                    ShowHeaderMenu(headerAt);
                    return;
                }
                if (IsListChrome(e.Source))
                {
                    e.Handled = true;
                    return;
                }
                var at = e.TryGetPosition(list, out var point) ? point : (Point?)null;
                if (TryShowSystemMenu(list, at))
                {
                    e.Handled = true;
                }
            };
            list.ContextMenu = BuildContextMenu();
        }
        Brief.Tapped += (_, e) => OpenOnSingleClick(Brief.HitTest(e.GetPosition(Brief)), e);
        Thumbs.Tapped += (_, e) => OpenOnSingleClick(Thumbs.HitTest(e.GetPosition(Thumbs)), e);
        Brief.AddHandler(PointerPressedEvent, (s, e) => OnDrawnListPointerPressed(Brief, Brief.HitTest(e.GetPosition(Brief)), e), RoutingStrategies.Tunnel);
        Brief.DoubleTapped += (_, e) => OpenIfHit(Brief.HitTest(e.GetPosition(Brief)));
        Thumbs.AddHandler(PointerPressedEvent, (s, e) => OnDrawnListPointerPressed(Thumbs, Thumbs.HitTest(e.GetPosition(Thumbs)), e), RoutingStrategies.Tunnel);
        Thumbs.DoubleTapped += (_, e) => OpenIfHit(Thumbs.HitTest(e.GetPosition(Thumbs)));
        Thumbs.ZoomRequested += OnThumbnailZoom;
        Detail.AddHandler(PointerPressedEvent, OnDetailPointerPressed, RoutingStrategies.Tunnel);
        Detail.Tapped += (_, e) => OpenOnSingleClick(Detail.HitTest(e.GetPosition(Detail)), e);
        Detail.DoubleTapped += (_, e) => OpenIfHit(Detail.HitTest(e.GetPosition(Detail)));
        Detail.AddHandler(PointerMovedEvent, OnDetailPointerMovedForTip, RoutingStrategies.Bubble, handledEventsToo: true);
        Brief.AddHandler(PointerMovedEvent, (_, e) => SetItemTip(Brief, Brief.HitTest(e.GetPosition(Brief))), RoutingStrategies.Bubble, handledEventsToo: true);
        Thumbs.AddHandler(PointerMovedEvent, (_, e) => SetItemTip(Thumbs, Thumbs.HitTest(e.GetPosition(Thumbs))), RoutingStrategies.Bubble, handledEventsToo: true);
        Detail.PointerExited += (_, _) => _detailTipCell = null;
        Detail.HeaderClicked += (_, key) => SortBy(key);
        Detail.ColumnResized += (_, resized) => OnDetailColumnResized(resized.Key, resized.Width);

        PathBar.Activated += (_, _) => Activated?.Invoke(this, EventArgs.Empty);
        PathBar.Done += (_, _) => FocusList();
        InitializeDriveBox();
        foreach (var bar in new Control[] { DriveButtons, ShortcutButtons })
        bar.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { Tag: Platform.DriveItem drive } && _vm is not null)
            {
                Activated?.Invoke(this, EventArgs.Empty);
                _ = _vm.ChangeDriveAsync(drive);
                FocusList();
            }
        });
        DriveBarMarks.Watch(DriveButtons);
        DriveBarMarks.Watch(ShortcutButtons);
        foreach (var bar in new Control[] { DriveButtons, ShortcutButtons })
        {
            bar.AddHandler(ContextRequestedEvent, OnDriveContextRequested, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        InitializeDragDrop();
        InitializeQuickSearch();
        InitializeTree();
    }

    /// <summary>The user clicked/focused this panel.</summary>
    public event EventHandler? Activated;

    /// <summary>Raised for context menu commands; the main window executes them.</summary>
    public event EventHandler<string>? CommandRequested;

    /// <summary>Files dropped on this panel (from the other panel, this panel's subfolders, the tree or the OS).</summary>
    public event EventHandler<DropRequest>? DropRequested;

    /// <summary>True when the last key was consumed by the list (its text input must not reach the command line).</summary>
    public bool LastKeyHandled { get; private set; }

    public PanelViewModel? ViewModel => _vm;

    private Control ActiveList => _vm?.ViewMode switch
    {
        PanelViewMode.Brief => Brief,
        PanelViewMode.Thumbnails => Thumbs,
        _ => Detail,
    };

    /// <summary>
    /// Marks the panel for a moment (its frame thicker in the accent color): a file another view showed here, such as
    /// the map of photos' Show in the panel (7 December 2026).
    /// </summary>
    public void Flash()
    {
        PanelFrame.Classes.Add("found");
        Avalonia.Threading.DispatcherTimer.RunOnce(() => PanelFrame.Classes.Remove("found"), TimeSpan.FromMilliseconds(1200));
    }

    /// <summary>Whether the panel is being marked by <see cref="Flash"/>.</summary>
    internal bool IsFlashing => PanelFrame.Classes.Contains("found");

    public void FocusList()
    {
        // Getting the focus must not move the cursor: the list can select its own "current row" (or the row under the
        // mouse) when it is focused for the first time, and the selection is bound to the cursor.
        var cursor = _vm?.CursorItem;
        var path = _vm?.CurrentPath;
        ActiveList.Focus();
        if (_vm is not null && cursor is not null && Equals(path, _vm.CurrentPath) && !ReferenceEquals(_vm.CursorItem, cursor) && _vm.Items.Contains(cursor))
        {
            _vm.CursorItem = cursor;
        }
        ScrollToCursor();
    }

    public void BeginEditPath() => PathBar.BeginEdit();

    /// <summary>The cell the tool tip was made for, so it is made again only when the mouse enters another.</summary>
    private (FileItemViewModel Item, int Column)? _detailTipCell;

    private void OnDetailPointerMovedForTip(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(Detail);
        var cell = Detail.CellAt(at);
        if (cell == _detailTipCell)
        {
            return;
        }
        _detailTipCell = cell;
        ToolTip.SetTip(Detail, TipAt(at));
    }

    /// <summary>The item the brief / thumbnail view's tool tip was made for.</summary>
    private FileItemViewModel? _itemTipFor;

    /// <summary>The brief and thumbnail views' tool tip: the comment and a plugin's badge (Git's state), as on the full view's name.</summary>
    private void SetItemTip(Control list, FileItemViewModel? item)
    {
        if (ReferenceEquals(item, _itemTipFor))
        {
            return;
        }
        _itemTipFor = item;
        ToolTip.SetTip(list, item is null ? null : ItemTip(item));
    }

    /// <summary>The comment and the badge's text of an item, under its name; null when it has neither.</summary>
    internal string? ItemTip(FileItemViewModel item)
    {
        if (_vm is null || item.IsParent || item.IsGroupHeader)
        {
            return null;
        }
        var lines = new List<string>();
        if (_vm.Settings.ShowCommentTips && _vm.CommentOf(item) is { Length: > 0 } comment)
        {
            lines.Add(comment);
        }
        if (item.Badge is { Tip: { Length: > 0 } badgeTip })
        {
            lines.Add(badgeTip);
        }
        return lines.Count == 0 ? null : string.Join('\n', [item.FullName, .. lines]);
    }

    /// <summary>
    /// Display > tool tips in the file list: the whole text of a cell that does not fit, and the descript.ion comment on
    /// the name. The text for the cell under a point (the list's coordinates), or null.
    /// </summary>
    public string? TipAt(Point point)
    {
        if (_vm is null || Detail.CellAt(point) is not { } cell || Detail.Columns is not { } columns)
        {
            return null;
        }
        var column = columns[cell.Column];
        var item = cell.Item;
        var isName = column.Key == "Name";
        var text = column.Text(item);
        var settings = _vm.Settings;
        var lines = new List<string>();
        if (settings.ShowTruncatedNameTips && Detail.IsTruncated(item, cell.Column))
        {
            lines.Add(isName ? item.FullName : text);
        }
        if (settings.ShowCommentTips && isName && _vm.CommentOf(item) is { Length: > 0 } comment)
        {
            if (lines.Count == 0)
            {
                lines.Add(item.FullName);
            }
            lines.Add(comment);
        }
        if (isName && item.Badge is { Tip: { Length: > 0 } badgeTip })
        {
            // a plugin's badge on the icon (Git's state of the file)
            if (lines.Count == 0)
            {
                lines.Add(item.FullName);
            }
            lines.Add(badgeTip);
        }
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    /// <summary>Runs a main window command for this panel (\ and .. buttons).</summary>
    private async Task RunAsync(string command)
    {
        Activated?.Invoke(this, EventArgs.Empty);
        if (TopLevel.GetTopLevel(this)?.DataContext is MainWindowViewModel main)
        {
            await main.ExecuteAsync(command);
        }
        FocusList();
    }

    private void OnThumbnailCaptionsChanged(object? sender, EventArgs e) => Thumbs.InvalidateVisual();

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.CursorMoved -= OnCursorMoved;
            _vm.DriveMenuRequested -= OnDriveMenuRequested;
            _vm.SortChanged -= OnSortChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
            _vm.Navigated -= OnVmNavigated;
            _vm.ColumnsChanged -= OnColumnsChanged;
            _vm.ThumbnailCaptionsChanged -= OnThumbnailCaptionsChanged;
        }
        CloseQuickSearch(clearFilter: false);
        _vm = DataContext as PanelViewModel;
        if (_vm is not null)
        {
            _vm.CursorMoved += OnCursorMoved;
            // a named handler, taken off again above (memory audit, 4 December 2026: a lambda was added at every tab
            // switch and kept the old views alive)
            _vm.ThumbnailCaptionsChanged += OnThumbnailCaptionsChanged;
            _vm.DriveMenuRequested += OnDriveMenuRequested;
            _vm.SortChanged += OnSortChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
            _vm.Navigated += OnVmNavigated;
            _vm.ColumnsChanged += OnColumnsChanged;
            UpdateFolderNote();
            MarkCurrentDrive(); // another tab: its drive
            UpdateFavoriteButton();
            ApplyViewModeBackground();
            Brief.ColumnWidth = _vm.Settings.BriefColumnWidth;
            var sideName = _vm.Name == "right" ? "Right panel" : "Left panel";
            foreach (var list in new Control[] { Brief, Thumbs, Detail })
            {
                Avalonia.Automation.AutomationProperties.SetName(list, sideName);
            }
            Thumbs.TileSize = _vm.Settings.ThumbnailSize;
            Thumbs.Service = _vm.Thumbnails;
            RefreshDetailColumns();
            SyncTree();
            if (_vm.IsActive)
            {
                Dispatcher.UIThread.Post(FocusList, DispatcherPriority.Background);
            }
        }
    }

    private ContextMenu BuildContextMenu()
    {
        var menu = new ContextMenu();
        foreach (var (header, gesture, command) in s_menu)
        {
            if (header == "-")
            {
                menu.Items.Add(new Separator { Tag = command });
                continue;
            }
            if (command == OpenWithTag)
            {
                menu.Items.Add(OpenWithMenu());
                continue;
            }
            if (command == PdfToolsTag)
            {
                menu.Items.Add(PdfToolsMenu());
                continue;
            }
            if (command == "nc_Share" && ViewModels.MainWindowViewModel.ShareHasServices)
            {
                menu.Items.Add(ShareMenu());
                continue;
            }
            var item = new MenuItem { Header = header, Tag = command };
            if (gesture is not null)
            {
                item.InputGesture = KeyGesture.Parse(gesture);
            }
            item.Click += OnMenuItemClick;
            menu.Items.Add(item);
        }
        // Opening comes only when Avalonia opens the menu itself (context request); the panel opens it in code
        // (ContextMenu.Open, after the Explorer menu was not shown), and then only Opened comes
        menu.Opening += (_, _) => PrepareMenu(menu);
        menu.Opened += (_, _) => PrepareMenu(menu);
        return menu;
    }

    /// <summary>
    /// Before the file list menu shows: commands for the selection are disabled while nothing is selected (as in the
    /// main menu), and the icons are made anew (the icon pack may have changed since).
    /// </summary>
    private void PrepareMenu(ContextMenu menu)
    {
        var selected = _vm?.GetSelectedEntries().Count > 0;
        var icons = _vm?.Settings.ShowMenuIcons != false;
        var inTrash = _vm?.CurrentPath?.Scheme == Platform.Trash.TrashFileSystemProvider.TrashScheme;
        var inPool = _vm?.InPool == true;
        var image = CursorIsMountableImage();
        var shares = CanShareHere();
        var installable = CursorIsInstallable();
        var volume = VolumeHere();
        var defaultCommand = DefaultMenuCommand();
        var cloud = selected && _vm is { } cloudPanel ? MainWindowViewModel.CloudChoices(cloudPanel) : (Download: false, Remove: false);
        PutDefaultBack(menu);
        AddPluginActions(menu);
        DefaultFirst(menu, defaultCommand);
        foreach (var control in menu.Items.OfType<Control>())
        {
            if (IsTrashOnly(control.Tag))
            {
                control.IsVisible = inTrash;
            }
            else if (IsPoolOnly(control.Tag))
            {
                control.IsVisible = inPool;
            }
            else if (control.Tag is "nc_Delete")
            {
                control.IsVisible = !inPool; // in a pool: Remove from pool / Delete the files
            }
            else if (control.Tag is OpenWithTag)
            {
                control.IsVisible = selected; // nothing to open on ".."
            }
            else if (control.Tag is "nc_CopyShareLink")
            {
                control.IsVisible = shares;
            }
            else if (control.Tag is "nc_Share")
            {
                control.IsVisible = selected && ViewModels.MainWindowViewModel.ShareAvailable && SelectionIsLocal();
            }
            else if (control.Tag is "nc_AirDrop")
            {
                control.IsVisible = selected && ViewModels.MainWindowViewModel.AirDropAvailable && SelectionIsLocal();
            }
            else if (control.Tag is "nc_Gallery")
            {
                control.IsVisible = _vm is { } galleryOf && ViewModels.MainWindowViewModel.GalleryAvailable(galleryOf);
            }
            else if (control.Tag is "nc_QuickLook")
            {
                control.IsVisible = selected && OperatingSystem.IsMacOS();
            }
            else if (control.Tag is "nc_CloudDownload")
            {
                control.IsVisible = cloud.Download;
            }
            else if (control.Tag is "nc_CloudRemoveDownload")
            {
                control.IsVisible = cloud.Remove;
            }
            else if (control.Tag is "nc_CreateLink")
            {
                control.IsVisible = selected && _vm is { } linkFrom && ViewModels.MainWindowViewModel.LinksAvailable(linkFrom);
            }
            else if (control.Tag is "nc_WhoUsesFile")
            {
                control.IsVisible = selected && _vm is { } usedFrom && ViewModels.MainWindowViewModel.FileUsersAvailable(usedFrom);
            }
            else if (control.Tag is "nc_CompareArchives")
            {
                control.IsVisible = selected && _vm is { } archivesOf
                    && TopLevel.GetTopLevel(this)?.DataContext is ViewModels.MainWindowViewModel archivesVm && archivesVm.CompareArchivesAvailable(archivesOf);
            }
            else if (control.Tag is "nc_PictureText")
            {
                control.IsVisible = selected && _vm is { } readFrom && ViewModels.MainWindowViewModel.PictureTextAvailable(readFrom);
            }
            else if (control.Tag is "nc_RemovePersonalData")
            {
                control.IsVisible = selected && _vm is { } cleanFrom && ViewModels.MainWindowViewModel.PersonalDataAvailable(cleanFrom);
            }
            else if (control.Tag is "nc_EditMusicTags")
            {
                control.IsVisible = selected && _vm is { } songsOf && ViewModels.MainWindowViewModel.MusicTagsAvailable(songsOf);
            }
            else if (control.Tag is "nc_Encrypt")
            {
                control.IsVisible = selected && _vm is { } encryptFrom && ViewModels.MainWindowViewModel.EncryptAvailable(encryptFrom);
            }
            else if (control.Tag is "nc_Decrypt")
            {
                control.IsVisible = selected && _vm is { } decryptFrom && ViewModels.MainWindowViewModel.DecryptAvailable(decryptFrom);
            }
            else if (control.Tag is PdfToolsTag)
            {
                control.IsVisible = selected && _vm is { } pdfsOf
                    && (ViewModels.MainWindowViewModel.PdfToolsAvailable(pdfsOf) || ViewModels.MainWindowViewModel.ConvertToPdfAvailable(pdfsOf));
            }
            else if (control.Tag is "nc_PreviousVersions")
            {
                control.IsVisible = selected && _vm is { } versionsOf && ViewModels.MainWindowViewModel.PreviousVersionsAvailable(versionsOf);
            }
            else if (control.Tag is "nc_InstallApp")
            {
                control.IsVisible = installable;
            }
            else if (control.Tag is "nc_Eject")
            {
                control.IsVisible = volume is not null;
                if (volume is not null && control is MenuItem eject)
                {
                    eject.Header = $"Eject “{Path.GetFileName(volume)}”"; // the volume's name: it may not be the folder shown
                }
            }
            else if (IsImageOnly(control.Tag))
            {
                control.IsVisible = image;
            }
        }
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            if (item.Tag is NextCommander.Core.Plugins.PluginAction action)
            {
                item.Icon = icons ? Services.MenuIcons.Create("plugin." + action.Icon) : null;
                continue;
            }
            if (item.Tag is Services.PluginActionGroup)
            {
                item.Icon = icons ? Services.MenuIcons.Create("nc_Plugins") : null;
                continue;
            }
            item.IsEnabled = selected || item.Tag is not string command || !MainWindowViewModel.SelectionCommands.Contains(command.Split(' ', 2)[0]);
            item.FontWeight = item.Tag is string bold && bold == defaultCommand ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal;
            item.Icon = icons && item.Tag is string tagged ? Services.MenuIcons.Create(tagged) : null;
        }
    }

    /// <summary>A new file list menu (tests: opened again with <see cref="MenuShown"/>).</summary>
    internal ContextMenu NewMenu() => BuildContextMenu();

    /// <summary>The item Enter runs moved to the top (Install... on a .dmg; user's request, 12 December 2026): the item and the one it followed.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ContextMenu, Tuple<MenuItem, Control?>> s_movedDefault = [];

    /// <summary>The item Enter runs goes to the top of the menu (it is drawn bold), its place kept for the next opening.</summary>
    private static void DefaultFirst(ContextMenu menu, string defaultCommand)
    {
        if (menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Tag is string tag && tag == defaultCommand) is not { } item)
        {
            return;
        }
        var at = menu.Items.IndexOf(item);
        if (at <= 0)
        {
            return;
        }
        s_movedDefault.AddOrUpdate(menu, Tuple.Create(item, menu.Items[at - 1] as Control));
        menu.Items.RemoveAt(at);
        menu.Items.Insert(0, item);
        if (menu.Items.Count > 1 && menu.Items[1] is MenuItem { Tag: NextCommander.Core.Plugins.PluginAction or Services.PluginActionGroup })
        {
            menu.Items.Insert(1, new Separator { Tag = PluginActionsSeparator }); // the plugins' actions between lines (taken away with them)
        }
    }

    /// <summary>The item moved to the top by <see cref="DefaultFirst"/> goes back to its place.</summary>
    private static void PutDefaultBack(ContextMenu menu)
    {
        if (!s_movedDefault.TryGetValue(menu, out var moved))
        {
            return;
        }
        s_movedDefault.Remove(menu);
        var (item, previous) = (moved.Item1, moved.Item2);
        menu.Items.Remove(item);
        var at = previous is null ? -1 : menu.Items.IndexOf(previous);
        menu.Items.Insert(at < 0 ? 0 : at + 1, item);
    }

    /// <summary>The file list menu as it would show now: each item's text, boldness and visibility (tests).</summary>
    internal IReadOnlyList<(string Text, bool Bold, bool Visible)> MenuShown(ContextMenu? reused = null)
    {
        var menu = reused ?? BuildContextMenu();
        PrepareMenu(menu);
        return [.. menu.Items.OfType<MenuItem>().Select(i => (i.Header switch
        {
            string text => text,
            TextBlock block => block.Text ?? string.Empty,
            var other => other?.ToString() ?? string.Empty,
        }, i.FontWeight == Avalonia.Media.FontWeight.Bold, i.IsVisible))];
    }

    /// <summary>The submenus of the file list menu by their text, with their items' texts (tests).</summary>
    internal IReadOnlyDictionary<string, IReadOnlyList<string>> MenuSubmenus()
    {
        var menu = BuildContextMenu();
        PrepareMenu(menu);
        return menu.Items.OfType<MenuItem>().Where(i => i.Tag is Services.PluginActionGroup)
            .ToDictionary(i => (i.Header as TextBlock)?.Text ?? string.Empty,
                i => (IReadOnlyList<string>)[.. i.Items.OfType<MenuItem>().Select(c => c.Header as string ?? string.Empty)]);
    }

    /// <summary>The panel's place can make share links (Copy share link... is shown).</summary>
    /// <summary>Something of this computer is selected (the system's share menu takes local files only).</summary>
    /// <summary>The Share submenu: the system's services for the selection, filled each time it opens, then More... (the picker).</summary>
    /// <summary>The PDF tools as a submenu (its items' icons set when it opens).</summary>
    private MenuItem PdfToolsMenu()
    {
        var menu = new MenuItem { Header = "PDF tools", Tag = PdfToolsTag };
        foreach (var (header, command) in new[]
        {
            ("Convert to PDF...", "nc_ConvertToPdf"), ("-", string.Empty),
            ("Merge PDF files...", "nc_PdfMerge"), ("Split PDF files...", "nc_PdfSplit"), ("Rotate pages...", "nc_PdfRotate"), ("Delete pages...", "nc_PdfDeletePages"),
        })
        {
            if (header == "-")
            {
                menu.Items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = header, Tag = command };
            item.Click += OnMenuItemClick;
            menu.Items.Add(item);
        }
        menu.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, menu))
            {
                var icons = _vm?.Settings.ShowMenuIcons != false;
                foreach (var item in menu.Items.OfType<MenuItem>())
                {
                    item.Icon = icons && item.Tag is string command ? Services.MenuIcons.Create(command) : null;
                    item.IsEnabled = item.Tag switch
                    {
                        "nc_ConvertToPdf" => _vm is { } convertFrom && ViewModels.MainWindowViewModel.ConvertToPdfAvailable(convertFrom),
                        "nc_PdfMerge" => _vm?.GetSelectedEntries().Count(e => e.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) >= 2,
                        _ => _vm is { } pdfsOf && ViewModels.MainWindowViewModel.PdfToolsAvailable(pdfsOf),
                    };
                }
            }
        };
        return menu;
    }

    private MenuItem ShareMenu()
    {
        var item = new MenuItem { Header = "Share", Tag = "nc_Share" };
        item.Items.Add(new MenuItem { Header = "…", IsEnabled = false }); // a submenu needs an item to show its arrow
        item.SubmenuOpened += (_, e) =>
        {
            if (ReferenceEquals(e.Source, item) && _vm is { } panel && MainViewModel is { } main)
            {
                Services.ShareMenu.Fill(item.Items, main, panel, () => Activated?.Invoke(this, EventArgs.Empty));
            }
        };
        return item;
    }

    private bool SelectionIsLocal() => _vm?.GetSelectedEntries().Any(e => e.Path.IsLocal) == true;

    private bool CanShareHere()
    {
        try
        {
            return _vm?.Provider is NextCommander.Core.Vfs.IShareLinkSupport;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    private const string PluginActionsSeparator = "plugin-actions";

    /// <summary>
    /// The plugin's actions for the entry under the cursor and the plugins' actions for the folder at the top of the menu,
    /// made anew each time; a plugin with many of them (Git) as a submenu of its name.
    /// </summary>
    private void AddPluginActions(ContextMenu menu)
    {
        foreach (var old in menu.Items.OfType<Control>()
                     .Where(c => c.Tag is NextCommander.Core.Plugins.PluginAction or Services.PluginActionGroup or PluginActionsSeparator).ToList())
        {
            menu.Items.Remove(old);
        }
        var groups = _vm?.PluginActionGroupsForCursor() ?? [];
        if (groups.Count == 0)
        {
            return;
        }
        var icons = _vm?.Settings.ShowMenuIcons != false;
        var index = 0;
        foreach (var item in Services.PluginActionGroup.MenuItems(groups, action =>
                 {
                     var item = new MenuItem { Header = action.Name, Tag = action, Icon = icons ? Services.MenuIcons.Create("plugin." + action.Icon) : null };
                     item.Click += (_, _) =>
                     {
                         Activated?.Invoke(this, EventArgs.Empty);
                         _ = _vm?.RunPluginActionAsync(action);
                     };
                     return item;
                 }))
        {
            menu.Items.Insert(index++, item);
        }
        menu.Items.Insert(index, new Separator { Tag = PluginActionsSeparator });
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }
        if (e.PropertyName == nameof(PanelViewModel.CurrentPath))
        {
            UpdateFavoriteButton(); // the star of the path row
        }
        if (e.PropertyName is nameof(PanelViewModel.FolderNote) or nameof(PanelViewModel.ShowFolderNote))
        {
            UpdateFolderNote();
        }
        if (e.PropertyName == nameof(PanelViewModel.IsActive) && _vm.IsActive && !IsKeyboardFocusWithin)
        {
            FocusList();
        }
        if (e.PropertyName is nameof(PanelViewModel.ColumnLayout) or nameof(PanelViewModel.FolderColumnWidths))
        {
            RefreshDetailColumns();
        }
        else if (e.PropertyName == nameof(PanelViewModel.CursorItem))
        {
            KeepLinesAroundCursor();
        }
        else if (e.PropertyName == nameof(PanelViewModel.ViewMode) && _vm.IsActive)
        {
            Dispatcher.UIThread.Post(FocusList, DispatcherPriority.Background);
        }
        else if (e.PropertyName is nameof(PanelViewModel.SelectedDrive) or nameof(PanelViewModel.DriveBarItems))
        {
            MarkCurrentDrive();
        }
    }

    /// <summary>The panel's drive changed (another drive, or the drive list): its button on the drive bar(s) is marked.</summary>
    public event EventHandler? CurrentDriveChanged;

    private void MarkCurrentDrive()
    {
        DriveBarMarks.Mark(DriveButtons, _vm?.SelectedDrive);
        DriveBarMarks.Mark(ShortcutButtons, _vm?.SelectedDrive);
        CurrentDriveChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnCursorMoved(object? sender, EventArgs e) => ScrollToCursor();

    private void ScrollToCursor()
    {
        // Let the list process a new ItemsSource first.
        Dispatcher.UIThread.Post(() =>
        {
            if (_vm?.CursorItem is not { } item)
            {
                return;
            }
            switch (_vm.ViewMode)
            {
                case PanelViewMode.Brief:
                    Brief.ScrollIntoView(item);
                    break;
                case PanelViewMode.Thumbnails:
                    Thumbs.ScrollIntoView(item);
                    break;
                default:
                    Detail.ScrollIntoView(item);
                    break;
            }
        }, DispatcherPriority.Background);
    }

    private void OnDriveMenuRequested(object? sender, EventArgs e)
    {
        OpenDriveBox();
    }

    private void OnSortChanged(object? sender, EventArgs e) => RefreshDetailColumns();

    /// <summary>The full view's columns and sort arrow, from the Data formats options, the folder's own widths and the active column set.</summary>
    private void RefreshDetailColumns()
    {
        if (_vm is not { } vm)
        {
            return;
        }
        _detailTipCell = null;
        Detail.Columns = Controls.DetailColumns.For(vm);
        Detail.SortKey = Controls.DetailColumns.SortKeyOf(vm);
        Detail.SortDescending = vm.SortDescending;
    }

    private void OnColumnsChanged(object? sender, EventArgs e)
    {
        RefreshDetailColumns();
        ApplyViewModeBackground();
    }

    /// <summary>View mode background: overrides the list background keys for this panel only.</summary>
    private void ApplyViewModeBackground()
    {
        foreach (var key in new[] { "FmListBackgroundBrush", "FmListBackground2Brush" })
        {
            if (_vm?.ViewModeBackground is { } brush)
            {
                Resources[key] = brush;
            }
            else
            {
                Resources.Remove(key);
            }
        }
    }

    private void OnThumbnailZoom(object? sender, int direction)
    {
        if (_vm is null)
        {
            return;
        }
        var size = Math.Clamp(_vm.Settings.ThumbnailSize + (direction * 16), 32, 400);
        _vm.Settings.ThumbnailSize = size;
        Thumbs.TileSize = size;
    }

    private void SortBy(string? tag)
    {
        if (tag == Controls.DetailColumns.KindKey)
        {
            tag = nameof(SortColumn.Extension); // the macOS look's Kind: by type, as near as the built-in sorts come
        }
        if (_vm is not null && tag is not null && Enum.TryParse<SortColumn>(tag, out var col))
        {
            _vm.SetSort(col);
        }
        else if (_vm is not null && tag is not null && tag.StartsWith(Controls.DetailColumns.CustomPrefix, StringComparison.Ordinal))
        {
            _vm.SetSortField(tag[Controls.DetailColumns.CustomPrefix.Length..]);
        }
    }

    private void OnDetailColumnResized(string key, double width)
    {
        if (_vm is null)
        {
            return;
        }
        _vm.RecordColumnWidth(key, Math.Round(width));
        if (_vm.FolderColumnWidths.TryGetValue(key, out var kept) && Math.Abs(kept - Math.Round(width)) < 0.5)
        {
            RefreshDetailColumns();
        }
    }

    private void OpenOnSingleClick(FileItemViewModel? item, TappedEventArgs e)
    {
        if (_vm is { Settings.SingleClickOpen: true } && item is { IsGroupHeader: false } && e.KeyModifiers == KeyModifiers.None)
        {
            _vm.CursorItem = item;
            _ = _vm.OpenCursorAsync();
        }
    }

    /// <summary>Configuration > Operation: keep some rows visible below and above the cursor (full view).</summary>
    private void KeepLinesAroundCursor()
    {
        if (_vm is not { Settings.ExtraLinesAroundCursor: > 0 } vm || vm.CursorItem is not { } item || vm.ViewMode != PanelViewMode.Full)
        {
            return;
        }
        var index = vm.IndexOf(item);
        var extra = vm.Settings.ExtraLinesAroundCursor;
        if (index < 0)
        {
            return;
        }
        Dispatcher.UIThread.Post(() =>
        {
            Detail.ScrollIntoView(vm.Items[Math.Max(0, index - extra)]);
            Detail.ScrollIntoView(vm.Items[Math.Min(vm.Items.Count - 1, index + extra)]);
        }, DispatcherPriority.Background);
    }

    /// <summary>The area of the file list (below drive bar, tabs, path and header line; the column headers belong to it).</summary>
    public Control ListArea => Body;

    /// <summary>How long the right button is held before the context menu opens (right button selection).</summary>
    public static readonly TimeSpan RightHoldDelay = TimeSpan.FromMilliseconds(600);

    /// <summary>
    /// Whether a press marks (selection mode "right button marks"): the right mouse button, or with "only for touch" a
    /// finger (the mouse then works as usual).
    /// </summary>
    public static bool SelectionModeApplies(AppSettings settings, PointerType pointer, bool rightButton) =>
        settings.RightButtonSelects && (settings.SelectionModeTouchOnly ? pointer == PointerType.Touch : rightButton);

    /// <summary>Operation > select by clicking the icon: marks the item and moves the cursor to it.</summary>
    private bool HandleIconClick(FileItemViewModel item, PointerPoint point, bool onIcon)
    {
        if (_vm is not { Settings.IconClickSelects: true } vm || !onIcon || !point.Properties.IsLeftButtonPressed || item.IsParent)
        {
            return false;
        }
        vm.ToggleMark(item);
        vm.CursorItem = item;
        return true;
    }

    private bool _suppressContextMenu;
    private IDisposable? _rightHoldTimer;

    /// <summary>
    /// A column header or a scroll bar of the list: no context menu there, neither the system's nor the application's
    /// (the user's request, 22 November 2026: only on the files and the empty space of the list).
    /// </summary>
    internal static bool IsListChrome(object? source) =>
        source is Visual visual && visual.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is not null;

    /// <summary>Mac clicks: the secondary click opens the context menu, Cmd+click marks (tests set it on other systems).</summary>
    public bool? MacClicksOverride { get; set; }

    private bool MacClicks => MacClicksOverride ?? OperatingSystem.IsMacOS();

    /// <summary>
    /// macOS: the secondary click (right button, two-finger click on a trackpad, Ctrl+click) opens the context menu at once,
    /// on the clicked file, as in Finder (right button selection does not apply there). Returns true when handled.
    /// </summary>
    private bool HandleMacContextClick(Control list, FileItemViewModel? item, PointerPressedEventArgs e)
    {
        if (!MacClicks || e.Pointer.Type == PointerType.Touch || IsListChrome(e.Source))
        {
            return false;
        }
        var properties = e.GetCurrentPoint(list).Properties;
        var secondary = properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed || properties.IsRightButtonPressed
            || (properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Control));
        if (!secondary || list.ContextMenu is not { } menu)
        {
            return false;
        }
        if (item is not null && _vm is { } vm && !item.IsMarked)
        {
            vm.CursorItem = item; // the menu works on the clicked file (marked files keep being the selection)
        }
        _suppressContextMenu = true; // the release must not open it a second time
        e.Pointer.Capture(null);
        e.Handled = true;
        Serilog.Log.Debug("Context menu by secondary click ({Kind}, {Modifiers})", properties.PointerUpdateKind, e.KeyModifiers);
        var at = e.GetPosition(list);
        Dispatcher.UIThread.Post(() =>
        {
            if (!TryShowSystemMenu(list, at))
            {
                menu.Open(list);
            }
        });
        return true;
    }

    /// <summary>
    /// The system's context menu of the selection (Windows Explorer's) instead of the application's, when wanted
    /// (Configuration > Operation) and possible: local files, no Shift (Shift+right click opens the application's menu).
    /// </summary>
    private bool TryShowSystemMenu(Control list, Point? at)
    {
        if (_vm is not { } vm || !vm.Settings.SystemContextMenu || CurrentModifiers.HasFlag(KeyModifiers.Shift)
            || TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle)
        {
            return false;
        }
        var entries = vm.CursorItem is { IsParent: true } && !vm.Items.Any(i => i.IsMarked)
            ? []
            : vm.GetSelectedEntries();
        // the entries of the Computer view are their shell names: a drive root ("C:\"), the Recycle Bin, a phone
        var natives = entries.Select(e => e.Path.IsLocal ? e.Path.Path : ShellNameOfOverviewEntry(vm, e.Path)).ToList();
        IReadOnlyList<string> paths = entries.Count > 0
            // one menu is for items of one shell folder: the Recycle Bin or a phone only on its own
            ? (natives.All(n => n is not null) && (natives.Count == 1 || !natives.Any(n => n!.StartsWith("::", StringComparison.Ordinal))) ? [.. natives!] : [])
            : vm.CurrentPath is { IsLocal: true } folder ? [folder.Path] : [];
        if (paths.Count == 0)
        {
            return false;
        }
        var point = at ?? new Point(list.Bounds.Width / 3, list.Bounds.Height / 3);
        var screen = list.PointToScreen(point);
        var icons = vm.Settings.ShowMenuIcons ? Services.ShellMenuIcons.ForScale(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) : null;
        // the application's items at the top of Explorer's menu (the native menu is not translated by the text hook: done here)
        var extras = new List<Platform.SystemMenuItem>();
        if (entries.Count > 0 && entries.All(e => e.Path.IsLocal))
        {
            extras.Add(new(Core.Localization.Localizer.T("Pack..."), "nc_PackFiles", () => _ = RunAsync("nc_PackFiles")));
        }
        if (entries.Count == 1 && CursorIsMountableImage())
        {
            // a disc image: mount it (the panel opens its drive) or unmount it
            extras.Add(new(Core.Localization.Localizer.T("Mount disc image"), "nc_MountImage", () => _ = RunAsync("nc_MountImage")));
            extras.Add(new(Core.Localization.Localizer.T("Unmount disc image"), "nc_UnmountImage", () => _ = RunAsync("nc_UnmountImage")));
        }
        // Set ShellOperationPending BEFORE the blocking call: the shell's confirmation dialog closes
        // and fires Activated while InvokeCommand is still running — before RefreshAfterShell can set it.
        var mainVm = TopLevel.GetTopLevel(this)?.DataContext as ViewModels.MainWindowViewModel;
        if (mainVm is not null) mainVm.ShellOperationPending = true;
        if (!vm.Platform.ShowSystemContextMenu(handle.Handle, paths, screen.X, screen.Y, extended: false, icons, extras))
        {
            if (mainVm is not null) mainVm.ShellOperationPending = false;
            return false;
        }
        RefreshAfterShell(vm); // immediate + delayed refreshes; ShellOperationPending already set above
        return true;
    }

    /// <summary>
    /// Refreshes the panel after the shell's context menu ran a command. A delete, rename or paste by the shell may finish
    /// after the menu returns (confirmation / progress window, change notified late), so one refresh at once can still show
    /// the old list (user's report, 3 December 2026). Callers set ShellOperationPending before the blocking shell call so
    /// that the Activated event — which fires when the shell's dialog closes, while InvokeCommand is still running — already
    /// sees the flag and schedules a refresh continuation that runs after InvokeCommand returns.
    /// </summary>
    private void RefreshAfterShell(ViewModels.PanelViewModel vm)
    {
        // Start the refresh now: InvokeCommand completed the shell operation synchronously (the file is gone/renamed
        // when Show returns), so reading the directory here sees the final state.
        _ = vm.RefreshAsync();
        // Extra shots at Normal priority cover the rare case where the shell delegates the operation asynchronously
        // (a progress dialog closes after Show returns, or an AV scans the destination before the rename commits).
        foreach (var delay in new[] { 400, 900, 2000 })
        {
            DispatcherTimer.RunOnce(() => _ = vm.RefreshAsync(), TimeSpan.FromMilliseconds(delay), DispatcherPriority.Normal);
        }
        // For long-running shell operations: also refresh when focus returns
        if (TopLevel.GetTopLevel(this)?.DataContext is ViewModels.MainWindowViewModel main)
        {
            main.ShellOperationPending = true;
        }
    }

    /// <summary>Right click on a drive button or an entry of the drive box (open or closed): the drive's menu.</summary>
    private void OnDriveContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (e.Source is not Control { DataContext: Platform.DriveItem drive } source)
        {
            return;
        }
        e.Handled = true;
        var at = e.TryGetPosition(source, out var point) ? point : new Point(source.Bounds.Width / 2, source.Bounds.Height / 2);
        var screen = source.PointToScreen(at);
        var fromDropDown = DrivePopup.IsOpen;
        DrivePopup.IsOpen = false; // the menu replaces the list
        ShowDriveMenu(fromDropDown || !source.IsAttachedToVisualTree() ? DriveBox : source, drive, screen);
    }

    /// <summary>The path the system's menu of a drive box entry is made for (Windows shell names for Computer, Network, Recycle Bin, phones); null for none.</summary>
    private static string? SystemMenuPath(Platform.DriveItem drive) => Services.Icons.DriveIconConverter.ShellName(drive);

    /// <summary>
    /// The menu of a drive at a screen point: the system's (Explorer's menu of the drive: open, format, eject, properties ...)
    /// when the file list uses the system's menu too, otherwise the application's (open; empty for the trash).
    /// </summary>
    public void ShowDriveMenu(Control target, Platform.DriveItem drive, PixelPoint screen)
    {
        if (_vm is not { } vm)
        {
            return;
        }
        if (vm.Settings.SystemContextMenu && !CurrentModifiers.HasFlag(KeyModifiers.Shift) && SystemMenuPath(drive) is { } path
            && TopLevel.GetTopLevel(this)?.TryGetPlatformHandle() is { HandleDescriptor: "HWND" } handle)
        {
            var icons = vm.Settings.ShowMenuIcons ? Services.ShellMenuIcons.ForScale(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) : null;
            var driveMainVm = TopLevel.GetTopLevel(this)?.DataContext as ViewModels.MainWindowViewModel;
            if (driveMainVm is not null) driveMainVm.ShellOperationPending = true;
            if (vm.Platform.ShowSystemContextMenu(handle.Handle, [path], screen.X, screen.Y, extended: false, icons))
            {
                // a label changed, a disk ejected or formatted, the Recycle Bin emptied ...
                Dispatcher.UIThread.Post(vm.RefreshDrives, DispatcherPriority.Background);
                RefreshAfterShell(vm);
                return;
            }
            if (driveMainVm is not null) driveMainVm.ShellOperationPending = false;
        }
        var menu = new ContextMenu();
        void Add(string header, string command, Action run)
        {
            var item = new MenuItem { Header = header, Tag = command };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Add("Open", "nc_Open", () =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            _ = vm.ChangeDriveAsync(drive);
            FocusList();
        });
        if (drive.Kind == Platform.DriveKind.Trash)
        {
            Add("Empty the trash...", "nc_EmptyTrash", () => _ = RunAsync("nc_EmptyTrash"));
        }
        // macOS: an external disk, a card, a disk image or a network share is ejected from its drive's menu
        if (OperatingSystem.IsMacOS() && drive.RootPath.Length > 0 && Platform.MacOS.MacVolumes.CanEject(drive.RootPath)
            && TopLevel.GetTopLevel(this)?.DataContext is ViewModels.MainWindowViewModel ejectVm)
        {
            Add($"Eject “{drive.Name}”", "nc_Eject", () => _ = ejectVm.EjectAsync(drive.RootPath.TrimEnd('/')));
        }
        void SetIcons()
        {
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                item.Icon = vm.Settings.ShowMenuIcons && item.Tag is string command ? Services.MenuIcons.Create(command) : null;
            }
        }
        menu.Opening += (_, _) => SetIcons();
        menu.Opened += (_, _) => SetIcons();
        menu.Open(target);
    }

    /// <summary>The Windows shell name of an entry of the Computer view (drive root, Recycle Bin, phone); null for other paths.</summary>
    internal static string? ShellNameOfOverviewEntry(PanelViewModel vm, Core.Vfs.VfsPath path)
    {
        if (Platform.ComputerFileSystemProvider.LocalRootOf(path) is not { } root)
        {
            return null;
        }
        var drive = vm.Drives.Append(Platform.DriveItem.TrashEntry).FirstOrDefault(d => string.Equals(d.RootPath, root, StringComparison.OrdinalIgnoreCase))
            ?? (root.Contains("://", StringComparison.Ordinal) ? null : new Platform.DriveItem(root, root, null, 0, 0, Platform.DriveKind.Fixed, true));
        return drive is null ? null : Services.Icons.DriveIconConverter.ShellName(drive);
    }

    /// <summary>Opens the context menu at a point of the list: the system's when wanted, otherwise the application's.</summary>
    private void OpenListMenu(Control list, Point? at)
    {
        if (!TryShowSystemMenu(list, at))
        {
            list.ContextMenu?.Open(list);
        }
    }

    /// <summary>The keyboard modifiers of the last input (Shift+right click opens the application's menu).</summary>
    private KeyModifiers CurrentModifiers { get; set; }

    /// <summary>Right button selection (classic two-panel style): marks the row; held (<see cref="RightHoldDelay"/>), opens the context menu.</summary>
    private bool HandleRightButtonSelect(Control list, FileItemViewModel item, PointerPressedEventArgs e)
    {
        if (_vm is not { } vm || item.IsParent
            || !SelectionModeApplies(vm.Settings, e.Pointer.Type, e.GetCurrentPoint(list).Properties.IsRightButtonPressed))
        {
            return false;
        }
        vm.ToggleMark(item);
        vm.CursorItem = item;
        _rightPaint = (list, item.IsMarked, item);
        _suppressContextMenu = true;
        _rightHoldTimer?.Dispose();
        var pointer = e.Pointer;
        var at = e.GetPosition(list);
        _rightHoldTimer = DispatcherTimer.RunOnce(() =>
        {
            _rightHoldTimer = null;
            _rightPaint = null;
            vm.ToggleMark(item); // the long press was for the menu, not for marking
            // the list holds the pointer capture while the button is down: give it up so the menu gets the pointer
            pointer.Capture(null);
            _suppressContextMenu = true; // the release must not open the menu a second time
            Dispatcher.UIThread.Post(() => OpenListMenu(list, at));
        }, RightHoldDelay);
        e.Handled = true;
        return true;
    }

    private void OnRightButtonReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            _rightPaint = null;
        }
        if (e.InitialPressMouseButton == MouseButton.Right && _rightHoldTimer is not null)
        {
            _rightHoldTimer.Dispose();
            _rightHoldTimer = null;
        }
    }

    /// <summary>
    /// Right button selection held down and dragged: the rows passed over get the mark of the first one (marked or
    /// unmarked), as in the classic two-panel managers (user's request, 23 November 2026). Leaving the first row also
    /// means no context menu.
    /// </summary>
    private (Control List, bool Mark, FileItemViewModel Last)? _rightPaint;

    private void OnRightPaintMoved(object? sender, PointerEventArgs e)
    {
        if (_rightPaint is not { } paint || _vm is not { } vm || sender != paint.List)
        {
            return;
        }
        if (!e.GetCurrentPoint(paint.List).Properties.IsRightButtonPressed)
        {
            _rightPaint = null;
            return;
        }
        var at = e.GetPosition(paint.List);
        var item = paint.List == Brief ? Brief.HitTest(at)
            : paint.List == Thumbs ? Thumbs.HitTest(at)
            : Detail.HitTest(at);
        if (item is null || item == paint.Last)
        {
            return;
        }
        _rightHoldTimer?.Dispose(); // dragging, not holding for the menu
        _rightHoldTimer = null;
        // every row between the last one and this one (a fast move skips rows)
        var from = vm.IndexOf(paint.Last);
        var to = vm.IndexOf(item);
        if (from >= 0 && to >= 0)
        {
            var step = Math.Sign(to - from);
            for (var i = from + step; i != to + step; i += step)
            {
                vm.SetMark(vm.Items[i], paint.Mark);
            }
        }
        else
        {
            vm.SetMark(item, paint.Mark);
        }
        vm.NotifyMarksChanged();
        vm.CursorItem = item;
        _rightPaint = paint with { Last = item };
        e.Handled = true;
    }

    private async void OpenIfHit(FileItemViewModel? item)
    {
        if (_vm is { Settings.SingleClickOpen: false } && item is { IsGroupHeader: false })
        {
            await _vm.OpenCursorAsync();
        }
    }

    private void OnDetailPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetPosition(Detail);
        if (Detail.IsHeader(at))
        {
            Activated?.Invoke(this, EventArgs.Empty);
            Detail.Focus();
            return;
        }
        var item = Detail.HitTest(at);
        if (item is null && _vm is not null && e.GetCurrentPoint(Detail).Properties.IsLeftButtonPressed)
        {
            Activated?.Invoke(this, EventArgs.Empty);
            _suppressContextMenu = false;
            BeginRubberBand(e);
            return;
        }
        OnDrawnListPointerPressed(Detail, item, e);
    }

    /// <summary>Brief and thumbnail views draw their rows themselves: hit testing gives the item.</summary>
    private void OnDrawnListPointerPressed(Control list, FileItemViewModel? item, PointerPressedEventArgs e)
    {
        NoteClickForRename(item, e); // before the focus and the cursor change
        Activated?.Invoke(this, EventArgs.Empty);
        _suppressContextMenu = false;
        list.Focus();
        if (_vm is null || HandleMacContextClick(list, item, e) || item is null)
        {
            return;
        }
        var point = e.GetCurrentPoint(list);
        if (item.IsGroupHeader && point.Properties.IsLeftButtonPressed)
        {
            HandleGroupHeaderClick(list, item, e);
            return;
        }
        if (point.Properties.IsLeftButtonPressed && HandleClickModifiers(item, e.KeyModifiers))
        {
            e.Handled = true;
            return;
        }
        if (HandleRightButtonSelect(list, item, e))
        {
            return;
        }
        if (HandleIconClick(item, point, (list == Brief && Brief.IsOnIcon(e.GetPosition(Brief))) || (list == Detail && Detail.IsOnIcon(e.GetPosition(Detail)))))
        {
            e.Handled = true;
            return;
        }
        _vm.CursorItem = item;
        if (point.Properties.IsLeftButtonPressed)
        {
            BeginDragCandidate(item, e);
        }
    }

    /// <summary>
    /// A click on a group's header (Show > Group by), like Explorer's: the chevron folds the group, the rest of the header
    /// selects its files (Ctrl+click adds or removes them, Shift+click marks a range).
    /// </summary>
    private void HandleGroupHeaderClick(Control list, FileItemViewModel header, PointerPressedEventArgs e)
    {
        var vm = _vm!;
        var at = e.GetPosition(list);
        var onChevron = (list == Brief && Brief.IsOnChevron(at)) || (list == Detail && Detail.IsOnChevron(at));
        if (onChevron)
        {
            vm.CursorItem = header;
            vm.ToggleGroup(header);
        }
        else if (!HandleClickModifiers(header, e.KeyModifiers))
        {
            vm.SelectGroup(header);
            vm.CursorItem = header;
        }
        e.Handled = true;
    }

    /// <summary>Ctrl+click toggles a mark, Shift+click marks a range. Returns true when handled.</summary>
    private bool HandleClickModifiers(FileItemViewModel item, KeyModifiers modifiers)
    {
        var vm = _vm!;
        if (modifiers.HasFlag(MacClicks ? KeyModifiers.Meta : KeyModifiers.Control))
        {
            vm.ToggleMark(item);
            vm.CursorItem = item;
            return true;
        }
        if (modifiers.HasFlag(KeyModifiers.Shift) && vm.CursorItem is { } anchor)
        {
            var a = vm.IndexOf(anchor);
            var b = vm.IndexOf(item);
            for (var i = Math.Min(a, b); i <= Math.Max(a, b); i++)
            {
                vm.SetMark(vm.Items[i], true);
            }
            vm.NotifyMarksChanged();
            vm.CursorItem = item;
            return true;
        }
        return false;
    }

    private void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (UpdateRubberBand(e))
        {
            return;
        }
        TryStartDrag(e);
    }

    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndRubberBand(e);
        CancelDragCandidate();
        ReleaseClickForRename(e);
    }

    private async void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        LastKeyHandled = false;
        CancelClickRename();
        var vm = _vm;
        if (vm is null)
        {
            return;
        }
        var mods = e.KeyModifiers;
        var mode = vm.ViewMode;
        // Step sizes: brief view moves by column (rows per column), thumbnails by row (columns per row).
        var horizontal = mode == PanelViewMode.Brief ? Brief.RowsPerColumn : 1;
        var vertical = mode == PanelViewMode.Thumbnails ? Thumbs.Columns : 1;
        var page = mode switch
        {
            PanelViewMode.Brief => Brief.RowsPerColumn * Math.Max(1, (int)(Brief.Bounds.Width / Brief.ColumnWidth)),
            PanelViewMode.Thumbnails => Thumbs.Columns * Thumbs.VisibleRows,
            _ => 0,
        };
        if (mode == PanelViewMode.Full)
        {
            page = Detail.VisibleRows;
        }
        switch (e.Key)
        {
            case Key.Enter when mods == KeyModifiers.None:
                e.Handled = true;
                LastKeyHandled = true;
                await vm.OpenCursorAsync();
                return;
            case Key.Back when mods == KeyModifiers.None:
                e.Handled = true;
                LastKeyHandled = true;
                await vm.GoUpAsync();
                return;
            case Key.Space when mods == KeyModifiers.None && vm.SpaceKey?.Invoke() == true:
                e.Handled = true;
                LastKeyHandled = true;
                return;
            case Key.Space when mods == KeyModifiers.None:
                e.Handled = true;
                vm.ToggleMarkAndAdvance(calculateDirectorySize: vm.Settings.SpaceCalculatesFolderSize);
                break;
            case Key.Insert when mods == KeyModifiers.None:
                e.Handled = true;
                vm.ToggleMarkAndAdvance(calculateDirectorySize: false);
                break;
            case Key.Up when mods == KeyModifiers.Shift:
                e.Handled = true;
                vm.ToggleMark(vm.CursorItem);
                vm.MoveCursorBy(-vertical);
                break;
            case Key.Down when mods == KeyModifiers.Shift:
                e.Handled = true;
                vm.ToggleMark(vm.CursorItem);
                vm.MoveCursorBy(vertical);
                break;
            case Key.Home or Key.End when mods is KeyModifiers.Shift or (KeyModifiers.Shift | KeyModifiers.Control):
                e.Handled = true;
                vm.MarkToEdge(e.Key == Key.End);
                break;
            case Key.Home when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorTo(0);
                break;
            case Key.End when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorTo(int.MaxValue);
                break;
            case Key.Left or Key.Right when mods == KeyModifiers.None && mode == PanelViewMode.Full:
                e.Handled = true; // no cell navigation in the full view
                if (vm.CursorItem is { IsGroupHeader: true } header && header.IsCollapsed == (e.Key == Key.Right))
                {
                    vm.ToggleGroup(header); // Left folds the group of the header, Right opens it
                }
                break;
            case Key.Up when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(-vertical);
                break;
            case Key.Down when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(vertical);
                break;
            case Key.Left when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(-horizontal);
                break;
            case Key.Right when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(horizontal);
                break;
            case Key.PageUp or Key.PageDown when mods == KeyModifiers.Shift:
                e.Handled = true;
                vm.MarkByPage(e.Key == Key.PageUp ? -page : page);
                break;
            case Key.PageUp when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(-page);
                break;
            case Key.PageDown when mods == KeyModifiers.None:
                e.Handled = true;
                vm.MoveCursorBy(page);
                break;
        }
        LastKeyHandled = e.Handled;
    }

    private void OnMenuItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string command })
        {
            Activated?.Invoke(this, EventArgs.Empty);
            if (command == "nc_Open")
            {
                _ = _vm?.OpenCursorAsync();
                return;
            }
            CommandRequested?.Invoke(this, command);
        }
    }
}
