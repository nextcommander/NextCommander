using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NextCommander.App.Services.Icons;
using NextCommander.Core.Config;
using NextCommander.Core.Formatting;
using NextCommander.Core.Localization;
using NextCommander.Core.Matching;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Platform.Mtp;
using Serilog;

namespace NextCommander.App.ViewModels;

/// <summary>One clickable part of the breadcrumb path bar.</summary>
public sealed record BreadcrumbSegment(string Name, VfsPath Path, bool IsLast)
{
    /// <summary>Separator drawn after the segment ("\" or "/"; none after a root like "C:\").</summary>
    public string Separator => Name.EndsWith('\\') || Name.EndsWith('/') ? string.Empty : Path.IsLocal && OperatingSystem.IsWindows() ? "\\" : "/";
}

/// <summary>Entries dropped onto a panel folder (drag &amp; drop).</summary>
public sealed record DropRequest(IReadOnlyList<VfsEntry> Sources, VfsPath Target, bool Move, PanelViewModel? SourcePanel);

/// <summary>
/// One file panel (one tab): current directory, sorted rows, cursor and marked items, history, quick filter,
/// and "virtual lists" (branch view, LOADLIST, later search results).
/// </summary>
public sealed partial class PanelViewModel : ObservableObject, IDisposable
{
    private const int MaxHistory = 60;

    private readonly ProviderRegistry _registry;

    /// <summary>The providers this panel reads through.</summary>
    internal ProviderRegistry Registry => _registry;
    private readonly IPlatformService _platform;
    private readonly IFileIconService _icons;
    private readonly AppSettings _settings;
    private readonly PanelSettings _panelSettings;
    /// <summary>Back and Forward of this tab: the nearest folder at the end; at most <see cref="AppSettings.BackForwardLength"/> each.</summary>
    private readonly List<VfsPath> _back = [];
    private readonly List<VfsPath> _forward = [];
    private readonly List<VfsPath> _recent = [];
    private readonly Dictionary<VfsPath, string> _cursorMemory = [];
    private readonly Dictionary<string, long> _directorySizes = new(StringComparer.Ordinal);
    private List<VfsEntry> _entries = [];
    private Dictionary<VfsEntry, string>? _virtualNames;

    /// <summary>The virtual list shows its files by their own names (the branch view; user's request, 16 December 2026):
    /// <see cref="_virtualNames"/> stay the rows' identity, the name column, sorting and the filter use the file name.</summary>
    private bool _virtualPlainNames;
    private Func<CancellationToken, Task<IReadOnlyList<VfsEntry>>>? _virtualSource;
    private VfsPath? _virtualBase;
    private string? _readError;
    private IDisposable? _watcher;
    private CancellationTokenSource? _loadCts;
    private HashSet<string>? _savedSelection;
    private DateTime _enteredAt = DateTime.UtcNow;
    private bool _workedHere;
    private bool _suspended;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(KnownFolderKind), nameof(IsKnownFolder), nameof(IsDriveRoot), nameof(HasOwnTabIcon), nameof(ShowTabIcon), nameof(TabIcon), nameof(TabGlyph))]
    private VfsPath? _currentPath;

    [ObservableProperty]
    private string _pathText = string.Empty;

    [ObservableProperty]
    private IReadOnlyList<BreadcrumbSegment> _breadcrumbs = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BriefItems), nameof(ThumbnailItems), nameof(DetailItems))]
    private IReadOnlyList<FileItemViewModel> _items = [];

    /// <summary>
    /// The rows for the brief view, only while it is shown: the hidden drawn views subscribed to every row of every
    /// new list and drew again on every change.
    /// </summary>
    public IReadOnlyList<FileItemViewModel>? BriefItems => IsBrief ? Items : null;

    /// <summary>The rows for the thumbnail view, only while it is shown (see <see cref="BriefItems"/>).</summary>
    public IReadOnlyList<FileItemViewModel>? ThumbnailItems => IsThumbnails ? Items : null;

    [ObservableProperty]
    private FileItemViewModel? _cursorItem;

    [ObservableProperty]
    private bool _isActive;

    /// <summary>This tab is the visible one of its side (tab strip highlight).</summary>
    [ObservableProperty]
    private bool _isCurrentTab = true;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _freeSpaceText = string.Empty;

    /// <summary>The free and total bytes of the folder's volume (0 / 0: not known); the path row's bar and text.</summary>
    private (long Free, long Total) _space;

    public bool HasSpace => _space.Total > 0;

    /// <summary>"484 GB free of 931 GB" (the path row of the panel).</summary>
    public string FreeShortText => HasSpace
        ? string.Format(CultureInfo.CurrentCulture, "{0} free of {1}", NextCommander.Core.Formatting.SizeFormatter.Human(_space.Free), NextCommander.Core.Formatting.SizeFormatter.Human(_space.Total))
        : string.Empty;

    /// <summary>How much of the volume is used, 0 to 1.</summary>
    public double UsedFraction => HasSpace ? Math.Clamp(1 - (double)_space.Free / _space.Total, 0, 1) : 0;

    /// <summary>Less than a tenth of the volume is free (the bar turns red).</summary>
    public bool SpaceIsLow => HasSpace && (double)_space.Free / _space.Total < 0.1;

    /// <summary>80 to 90% of the volume used (the status line's bar turns orange; red from 90%).</summary>
    public bool SpaceIsTight => HasSpace && !SpaceIsLow && UsedFraction >= 0.8;

    /// <summary>"348 GB free" (the disk chip of the status line).</summary>
    public string FreeChipText => HasSpace
        ? string.Format(CultureInfo.CurrentCulture, "{0} free", NextCommander.Core.Formatting.SizeFormatter.Human(_space.Free))
        : string.Empty;

    /// <summary>"605 GB used of 953 GB · 63% full" (the disk chip's tooltip).</summary>
    public string SpaceTipText => HasSpace
        ? string.Format(CultureInfo.CurrentCulture, "{0} used of {1} · {2}% full",
            NextCommander.Core.Formatting.SizeFormatter.Human(_space.Total - _space.Free), NextCommander.Core.Formatting.SizeFormatter.Human(_space.Total),
            (int)Math.Round(UsedFraction * 100))
        : string.Empty;

    private void SetSpace(long free, long total)
    {
        _space = (Math.Max(0, free), Math.Max(0, total));
        OnPropertyChanged(nameof(HasSpace));
        OnPropertyChanged(nameof(FreeShortText));
        OnPropertyChanged(nameof(UsedFraction));
        OnPropertyChanged(nameof(SpaceIsLow));
        OnPropertyChanged(nameof(SpaceIsTight));
        OnPropertyChanged(nameof(FreeChipText));
        OnPropertyChanged(nameof(SpaceTipText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DriveChoices))]
    [NotifyPropertyChangedFor(nameof(DriveBarItems))]
    private IReadOnlyList<DriveItem> _drives = [];

    /// <summary>The drive button bar: the drives, then Network (the machines of the local network) and the trash (Configuration > Layout).</summary>
    public IReadOnlyList<DriveItem> DriveBarItems => _settings.DriveBarTrash ? [.. Drives, DriveItem.NetworkEntry, DriveItem.TrashEntry] : [.. Drives, DriveItem.NetworkEntry];

    /// <summary>Folder shortcuts at the right end of the drive bar (Configuration > Layout).</summary>
    public IReadOnlyList<DriveItem> FolderShortcutItems =>
        [.. DriveItem.FolderShortcuts(_settings.DriveBarHome, _settings.DriveBarDocuments, _settings.DriveBarDownloads, _settings.DriveBarDesktop),
            .. _settings.DriveBarSyncFolders ? _platform.GetShortcutFolders() : []];

    public bool HasFolderShortcuts => FolderShortcutItems.Count > 0;

    /// <summary>The drive box: the drives, then Computer (+), Network (\) and the trash (×).</summary>
    public IReadOnlyList<DriveItem> DriveChoices => [.. Drives, .. DriveItem.SpecialEntries];

    /// <summary>
    /// Opens a service of a network machine (network:///host/sftp ...): the window asks the user name (or takes a saved
    /// connection) and gives the path to go to; null cancels.
    /// </summary>
    public Func<NetworkTarget, Task<VfsPath?>>? ResolveNetworkTarget { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TabIcon), nameof(TabGlyph))]
    private DriveItem? _selectedDrive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrief))]
    [NotifyPropertyChangedFor(nameof(IsFull))]
    [NotifyPropertyChangedFor(nameof(IsThumbnails))]
    [NotifyPropertyChangedFor(nameof(BriefItems), nameof(ThumbnailItems), nameof(DetailItems))]
    private PanelViewMode _viewMode;

    /// <summary>Title of a virtual list ("Branch view", "List: x.txt"); null for a normal directory.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVirtual))]
    [NotifyPropertyChangedFor(nameof(Title))]
    private string? _virtualTitle;

    public PanelViewModel(string name, ProviderRegistry registry, IPlatformService platform, AppSettings settings, PanelSettings panelSettings,
        IFileIconService? icons = null)
    {
        Name = name;
        _registry = registry;
        _platform = platform;
        _settings = settings;
        _panelSettings = panelSettings;
        _icons = icons ?? new BuiltInIconService();
        _viewMode = panelSettings.ViewMode;
        // Back and Forward as they were saved
        foreach (var (saved, list) in new[] { (panelSettings.BackHistory, _back), (panelSettings.ForwardHistory, _forward) })
        {
            foreach (var text in saved ?? [])
            {
                if (VfsPath.TryParse(text, out var path))
                {
                    list.Add(path!);
                }
            }
            Trim(list);
        }
    }

    /// <summary>Back: the folders, the nearest first (the list of the Back button).</summary>
    public IReadOnlyList<VfsPath> BackHistory => [.. Enumerable.Reverse(_back)];

    /// <summary>Forward: the folders, the nearest first.</summary>
    public IReadOnlyList<VfsPath> ForwardHistory => [.. Enumerable.Reverse(_forward)];

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Keeps the newest <see cref="AppSettings.BackForwardLength"/> folders.</summary>
    private void Trim(List<VfsPath> list)
    {
        var max = Math.Max(1, _settings.BackForwardLength);
        if (list.Count > max)
        {
            list.RemoveRange(0, list.Count - max);
        }
    }

    private void PushBack(VfsPath path)
    {
        _back.Add(path);
        Trim(_back);
    }

    /// <summary>Back / Forward changed: the buttons and the saved state of the tab follow.</summary>
    private void BackForwardChanged()
    {
        Trim(_back);
        Trim(_forward);
        var keep = _settings.SaveFolderHistoryOnExit;
        _panelSettings.BackHistory = keep && _back.Count > 0 ? [.. _back.Select(p => p.ToString())] : null;
        _panelSettings.ForwardHistory = keep && _forward.Count > 0 ? [.. _forward.Select(p => p.ToString())] : null;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    /// <summary>The setting changed (fewer steps): both lists are cut to it.</summary>
    public void ApplyBackForwardLength() => BackForwardChanged();

    public string Name { get; }

    /// <summary>Persisted state of this tab.</summary>
    public PanelSettings State => _panelSettings;

    public SortColumn SortColumn => _panelSettings.SortColumn;

    public bool SortDescending => _panelSettings.SortDescending;

    public bool IsBrief => ViewMode == PanelViewMode.Brief;

    public bool IsFull => ViewMode == PanelViewMode.Full;

    /// <summary>The rows of the full view, only while it is shown (see <see cref="BriefItems"/>).</summary>
    public IReadOnlyList<FileItemViewModel>? DetailItems => IsFull ? Items : null;

    public bool IsThumbnails => ViewMode == PanelViewMode.Thumbnails;

    public bool IsVirtual => VirtualTitle is not null;

    public AppSettings Settings => _settings;

    public IFileIconService Icons => _icons;

    /// <summary>Shared thumbnail loader (thumbnail view); null in tests that do not need it.</summary>
    public Services.ThumbnailService? Thumbnails { get; init; }

    /// <summary>The tags of files (their color labels and the tag filter); null: none (tests without them).</summary>
    public Core.Tags.TagStore? Tags { get; init; }

    /// <summary>Show only the files and folders with this tag (Mark > Tags); null: all.</summary>
    public string? TagFilter
    {
        get => _panelSettings.TagFilter;
        set
        {
            _panelSettings.TagFilter = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            OnPropertyChanged();
            OnPropertyChanged(nameof(FilterMaskText));
            RebuildItems(CursorItem?.FullName, MarkedNames());
        }
    }

    /// <summary>Tab caption: custom title or folder name; '*' marks a locked tab.</summary>
    /// <summary>
    /// The name of the drive whose folder <paramref name="path"/> is (Linux / macOS: a disk mounted at
    /// /run/media/user/ACE84A32E849FB5A shows as its label or "500 GB volume", not as the id the desktop named the folder after).
    /// </summary>
    private string? DriveNameAt(VfsPath path)
    {
        if (OperatingSystem.IsWindows() || !path.IsLocal)
        {
            return null;
        }
        var folder = path.Path.TrimEnd('/');
        return Drives.FirstOrDefault(d => d.Kind is DriveKind.Fixed or DriveKind.Removable or DriveKind.Optical or DriveKind.Phone && d.RootPath.TrimEnd('/') == folder && folder.Length > 0)?.Name;
    }

    public string Title
    {
        get
        {
            var name = _panelSettings.Title;
            if (string.IsNullOrEmpty(name))
            {
                var p = ShownPath;
                name = p is null ? "?" : p.IsRoot ? p.ToDisplayString() : DriveNameAt(p) ?? ICloudNameOf(p) ?? p.Name;
            }
            if (_settings.TabShowDriveLetter && CurrentPath is { IsLocal: true, IsRoot: false } local && OperatingSystem.IsWindows()
                && Path.GetPathRoot(local.ToDisplayString()) is { Length: >= 2 } root && root[1] == ':')
            {
                name = root[..2] + " " + name;
            }
            if (_settings.TabTitleMaxLength > 0 && name.Length > _settings.TabTitleMaxLength)
            {
                name = name[..Math.Max(1, _settings.TabTitleMaxLength - 1)] + "…";
            }
            if (IsVirtual)
            {
                name = "[" + name + "]";
            }
            return _panelSettings.LockMode == TabLockMode.None || !_settings.ShowLockedTabStar ? name : "*" + name;
        }
    }

    /// <summary>
    /// Folder tabs: icon on the tab (a lock for locked tabs), by the kind of place (user's request, 20 November 2026): the
    /// root of a drive shows the operating system's icon of the drive (fixed, removable, network ...), a user folder of the
    /// system (home, documents, downloads, desktop, pictures, music, videos) the icon the system gives it, both even when
    /// icons on tabs are off; any other folder the folder icon.
    /// </summary>
    public bool ShowTabIcon => _settings.ShowTabIcons || HasOwnTabIcon;

    /// <summary>The user folder of the system shown in the panel; null for any other folder.</summary>
    public UserFolder? KnownFolderKind => ShownPath is { IsLocal: true } path ? KnownFolders.KindOf(path.Path) : null;

    public bool IsKnownFolder => KnownFolderKind is not null;

    /// <summary>The panel shows the root of a drive of this computer (C:\, /, a mounted disk's root).</summary>
    public bool IsDriveRoot => ShownPath is { IsLocal: true } path && (path.IsRoot || (SelectedDrive is { IsSpecial: false } d
        && d.RootPath.Length > 0 && string.Equals(d.RootPath.TrimEnd('\\', '/'), path.Path.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)));

    /// <summary>A drive or a user folder: the tab shows its own icon instead of the folder icon.</summary>
    public bool HasOwnTabIcon => IsKnownFolder || IsDriveRoot;

    /// <summary>The operating system's icon of the drive or user folder shown in the panel; null when it has none.</summary>
    public Avalonia.Media.Imaging.Bitmap? TabIcon => KnownFolderKind is { } kind ? SystemFolderIcons.Icon(kind)
        : IsDriveRoot && ShownPath is { } root ? (SelectedDrive is { IsSpecial: false } drive && drive.RootPath.Length > 0 ? DriveIconConverter.IconFor(drive) : DriveIconConverter.IconFor(root.Path))
        : null;

    /// <summary>The built-in glyph of the drive or user folder when the system gives no icon.</summary>
    public Geometry? TabGlyph => TabIcon is not null ? null
        : KnownFolderKind is { } kind ? IconPacks.Glyph(SystemFolderIcons.GlyphKey(kind))
        : IsDriveRoot ? IconPacks.Glyph("MiDrive")
        : null;

    public bool IsLocked => _panelSettings.LockMode != TabLockMode.None;

    public TabLockMode LockMode
    {
        get => _panelSettings.LockMode;
        set
        {
            _panelSettings.LockMode = value;
            _panelSettings.LockedPath = value == TabLockMode.None ? null : CurrentPath?.ToString();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsLocked));
            OnPropertyChanged(nameof(Title));
        }
    }

    public string? CustomTitle
    {
        get => _panelSettings.Title;
        set
        {
            _panelSettings.Title = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            OnPropertyChanged();
            OnPropertyChanged(nameof(Title));
        }
    }

    /// <summary>Quick filter (Ctrl+S) of this tab; null/empty = no filter.</summary>
    public string? Filter
    {
        get => _panelSettings.Filter;
        set
        {
            var normalized = string.IsNullOrEmpty(value) ? null : value;
            if (normalized == _panelSettings.Filter)
            {
                return;
            }
            _panelSettings.Filter = normalized;
            OnPropertyChanged();
            RebuildItems(CursorItem?.FullName, MarkedNames());
        }
    }

    /// <summary>Base directory for relative target paths when copying out of a virtual list.</summary>
    public VfsPath? RelativeBase => IsVirtual ? _virtualBase : null;

    /// <summary>Directories visited, most recent first (with "thinning": folders only passed through are dropped).</summary>
    public IReadOnlyList<VfsPath> History => _recent;

    /// <summary>Set by the tab container: a locked tab opens directory changes in a new tab.</summary>
    public Func<VfsPath, string?, Task>? LockedNavigation { get; set; }

    /// <summary>Raised after a successful directory change (not for refreshes).</summary>
    public event EventHandler<VfsPath>? Navigated;

    /// <summary>Raised when the view should bring <see cref="CursorItem"/> into view (and focus).</summary>
    public event EventHandler? CursorMoved;

    public event EventHandler? DriveMenuRequested;

    public event EventHandler? SortChanged;

    /// <summary>The custom column set changed (the view rebuilds its columns).</summary>
    public event EventHandler? ColumnsChanged;

    /// <summary>The view mode (column set) changed: old and new, either may be null (standard view).</summary>
    public event EventHandler<(NextCommander.Core.Columns.ColumnSet? Old, NextCommander.Core.Columns.ColumnSet? New)>? ViewModeSwitched;

    /// <summary>View mode background of the list (null = the normal colors).</summary>
    public Avalonia.Media.IBrush? ViewModeBackground =>
        Services.ColorThemes.Parse(ActiveColumnSet?.Background) is { } c ? new Avalonia.Media.SolidColorBrush(c) : null;

    /// <summary>Tab color of the view mode (null = the normal tab).</summary>
    public Avalonia.Media.IBrush? TabBrush =>
        Services.ColorThemes.Parse(ActiveColumnSet?.TabColor) is { } c ? new Avalonia.Media.SolidColorBrush(c) : null;

    /// <summary>Custom column values (set by the main window; null in tests without columns).</summary>
    public NextCommander.App.Services.ColumnValueService? ColumnValues { get; set; }

    /// <summary>Internal associations: returns true when it opened the file (set by the main window).</summary>
    public Func<VfsEntry, Task<bool>>? OpenHandler { get; set; }

    /// <summary>Names hidden by "mark newer, hide same files" until the folder is re-read (Ctrl+R) or left.</summary>
    public HashSet<string>? HiddenNames
    {
        get => _hiddenNames;
        set
        {
            _hiddenNames = value;
            Reapply();
        }
    }

    private HashSet<string>? _hiddenNames;

    /// <summary>Entries of the folder (not filtered by the view).</summary>
    public IReadOnlyList<VfsEntry> AllEntries => _entries;

    /// <summary>Custom columns shown now (null = standard view).</summary>
    public NextCommander.Core.Columns.ColumnSet? ActiveColumnSet { get; private set; }

    public string? SortField => _panelSettings.SortField;

    private CancellationTokenSource? _columnCts;
    private CancellationTokenSource? _captionCts;

    /// <summary>Captions under thumbnails arrived (the thumbnail view redraws).</summary>
    public event EventHandler? ThumbnailCaptionsChanged;

    /// <summary>The fields under the thumbnail of <paramref name="entry"/>: the first matching rule by type, else the general ones.</summary>
    private string[] ThumbnailFieldsOf(VfsEntry entry)
    {
        var rule = _settings.ThumbnailFieldsByType.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Mask) && WildcardMatcher.Parse(r.Mask).MatchesFile(entry.Name));
        var text = rule?.Fields ?? _settings.ThumbnailFields;
        return string.IsNullOrWhiteSpace(text) ? [] : text.Split([' ', ';', ','], StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>Thumbnail view: computes the fields shown under the thumbnails in the background.</summary>
    private void StartThumbnailCaptions()
    {
        _captionCts?.Cancel();
        if (!IsThumbnails || ColumnValues is not { } service
            || (string.IsNullOrWhiteSpace(_settings.ThumbnailFields) && _settings.ThumbnailFieldsByType.Count == 0))
        {
            return;
        }
        var work = Items.Where(i => i.Entry is { IsDirectory: false }).Select(i => (Item: i, Fields: ThumbnailFieldsOf(i.Entry!))).Where(w => w.Fields.Length > 0).ToList();
        if (work.Count == 0)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _captionCts = cts;
        string Caption(VfsEntry entry, string[] fields) => string.Join("  ", fields
            .Select(f => service.TryGet(entry, f, out var v) && v is not null
                ? NextCommander.Core.Columns.ColumnRegistry.Format(v, service.Columns.Find(f)?.Kind ?? NextCommander.Core.Columns.ColumnKind.Text)
                : null)
            .Where(t => !string.IsNullOrEmpty(t)));
        var fieldsOf = new Dictionary<VfsEntry, string[]>(ReferenceEqualityComparer.Instance);
        var itemOf = new Dictionary<VfsEntry, FileItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var (item, fields) in work)
        {
            fieldsOf[item.Entry!] = fields;
            itemOf[item.Entry!] = item;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                var all = work.SelectMany(w => w.Fields).Distinct(StringComparer.Ordinal).ToList();
                await service.LoadAsync([.. work.Select(w => w.Item.Entry!)], all, entry =>
                {
                    if (itemOf.TryGetValue(entry, out var item))
                    {
                        var caption = Caption(entry, fieldsOf[entry]);
                        Dispatcher.UIThread.Post(() =>
                        {
                            item.ThumbnailCaption = caption;
                            ThumbnailCaptionsChanged?.Invoke(this, EventArgs.Empty);
                        }, DispatcherPriority.Background);
                    }
                }, cts.Token);
            }
            catch (OperationCanceledException)
            {
                // a newer list
            }
        });
    }

    /// <summary>Chooses the column set for this tab: "" standard, a name, or null = automatic by folder.</summary>
    public void ChooseColumnSet(string? name)
    {
        _panelSettings.ColumnSet = name;
        UpdateColumnSet();
    }

    /// <summary>A view mode the application brings for a kind of folder (automatic mode, when no view mode of the user matches): the trash's original location.</summary>
    private static Core.Columns.ColumnSet? BuiltInColumnSet(VfsPath path) =>
        path.Scheme == NextCommander.Platform.Trash.TrashFileSystemProvider.TrashScheme && path.Path == "/" ? NextCommander.Platform.Trash.TrashColumns.ViewMode
        : Core.Pools.PoolFileSystemProvider.PoolOf(path) is not null ? Core.Pools.PoolColumns.ViewMode // the items' location
        : null;

    /// <summary>Applies the chosen or (automatic mode) path-matching column set.</summary>
    /// <param name="rebuild">False when the caller builds the list next anyway (a folder just listed).</param>
    public void UpdateColumnSet(bool rebuild = true)
    {
        var name = _panelSettings.ColumnSet;
        var set = name is null
            ? (CurrentPath is { } p ? _settings.ColumnSets.FirstOrDefault(s => s.MatchesPath(p)) ?? BuiltInColumnSet(p) : null)
            : _settings.ColumnSets.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        if (set?.Columns.Count == 0)
        {
            set = null;
        }
        if (ReferenceEquals(set, ActiveColumnSet) && (set is null || ColumnSetFingerprint(set) == _columnFingerprint))
        {
            return;
        }
        var old = ActiveColumnSet;
        ActiveColumnSet = set;
        _columnFingerprint = set is null ? null : ColumnSetFingerprint(set);
        OnPropertyChanged(nameof(ViewModeBackground));
        OnPropertyChanged(nameof(TabBrush));
        if (!ReferenceEquals(old, set))
        {
            ViewModeSwitched?.Invoke(this, (old, set));
        }
        if (_panelSettings.SortField is { } field && !ShownFields.Contains(field, StringComparer.OrdinalIgnoreCase))
        {
            _panelSettings.SortField = null;
        }
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
        if (rebuild)
        {
            Reapply();
        }
    }

    private string? _columnFingerprint;

    private static string ColumnSetFingerprint(NextCommander.Core.Columns.ColumnSet set) =>
        set.KeepStandardColumns + "|" + set.Background + "|" + set.TabColor + "|" + string.Join("|", set.Columns.Select(c => c.Field + ":" + c.Header + ":" + c.Width));

    /// <summary>The six columns a folder can show by choice (Show > Columns, the header's menu), in this order.</summary>
    public static readonly string[] OptionalColumns = ["file.created", "file.modified", "file.kind", "file.version", "comment.text", "tags.names"];

    /// <summary>The extra columns the current folder shows (field ids), whether or not the column set has them too.</summary>
    public IReadOnlyList<string> ExtraColumns => _panelSettings.Columns;

    /// <summary>The custom columns of the full view: the column set's, then the folder's extra ones it does not have.</summary>
    public IReadOnlyList<string> ShownFields
    {
        get
        {
            var fields = ActiveColumnSet?.Columns.Select(c => c.Field).ToList() ?? [];
            foreach (var extra in _panelSettings.Columns)
            {
                if (!fields.Contains(extra, StringComparer.OrdinalIgnoreCase))
                {
                    fields.Add(extra);
                }
            }
            return fields;
        }
    }

    /// <summary>The fields computed in the background: the shown ones and the field the list is grouped by (unless it is read at once).</summary>
    private IReadOnlyList<string> LoadFields
    {
        get
        {
            var fields = ShownFields;
            return GroupedInBackground is { } group && !fields.Contains(group, StringComparer.OrdinalIgnoreCase)
                ? [.. fields, group]
                : fields;
        }
    }

    /// <summary>The field the list is grouped by when its values come from the background loader; null otherwise.</summary>
    private string? GroupedInBackground => GroupKeys.FieldOf(_panelSettings.GroupBy) is { } grouped && !IsReadAtOnce(grouped) ? grouped : null;

    /// <summary>Fields <see cref="GroupValue"/> reads at once: the file's own data (but its version) and its tags.</summary>
    private static bool IsReadAtOnce(string field) =>
        string.Equals(field, "tags.names", StringComparison.OrdinalIgnoreCase)
        || (field.StartsWith("file.", StringComparison.OrdinalIgnoreCase) && !string.Equals(field, "file.version", StringComparison.OrdinalIgnoreCase));

    /// <summary>Shows a column in the current folder, or hides it again (kept with the folder's view).</summary>
    public void ToggleColumn(string field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return;
        }
        var columns = _panelSettings.Columns;
        var index = columns.FindIndex(c => string.Equals(c, field, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            columns.RemoveAt(index);
            if (string.Equals(GroupKeys.FieldOf(_panelSettings.GroupBy), field, StringComparison.OrdinalIgnoreCase)
                && !ShownFields.Contains(field, StringComparer.OrdinalIgnoreCase))
            {
                _panelSettings.GroupBy = null; // grouped by the column just hidden
                _collapsedGroups.Clear();
                OnPropertyChanged(nameof(Grouping));
            }
        }
        else
        {
            columns.Add(field);
        }
        var sortEnded = _panelSettings.SortField is { } sort && !ShownFields.Contains(sort, StringComparer.OrdinalIgnoreCase);
        if (sortEnded)
        {
            _panelSettings.SortField = null; // before the folder's view is kept: no sorting by a column it does not show
        }
        RecordFolderView();
        ColumnsShownChanged();
        if (sortEnded)
        {
            SortChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The shown columns changed: the view's columns and the list are built again.</summary>
    private void ColumnsShownChanged()
    {
        OnPropertyChanged(nameof(ExtraColumns));
        ColumnsChanged?.Invoke(this, EventArgs.Empty);
        Reapply();
    }

    private string[] CustomTexts(VfsEntry entry) => CustomTexts(entry, ShownFields);

    private string[] CustomTexts(VfsEntry entry, IReadOnlyList<string> fields)
    {
        if (ColumnValues is not { } values || fields.Count == 0)
        {
            return [];
        }
        var texts = new string[fields.Count];
        for (var i = 0; i < texts.Length; i++)
        {
            texts[i] = values.TryGet(entry, fields[i], out var v)
                ? NextCommander.Core.Columns.ColumnRegistry.Format(v, values.Columns.Find(fields[i])?.Kind ?? NextCommander.Core.Columns.ColumnKind.Text)
                : (entry.IsDirectory ? string.Empty : "…");
        }
        return texts;
    }

    /// <summary>Computes the values of the custom columns in the background and fills the rows as they arrive.</summary>
    private void StartColumnLoad()
    {
        _columnCts?.Cancel();
        if (ColumnValues is not { } service || LoadFields is not { Count: > 0 } fields)
        {
            return;
        }
        var items = Items.Where(i => i.Entry is not null).ToList();
        var pending = items.Where(i => !service.HasAll(i.Entry!, fields)).ToList();
        if (pending.Count == 0)
        {
            return;
        }
        var shown = ShownFields;
        var cts = new CancellationTokenSource();
        _columnCts = cts;
        var byEntry = new Dictionary<VfsEntry, FileItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var item in pending)
        {
            byEntry[item.Entry!] = item;
        }
        // the rows filled in batches: one UI post per file was 100,000 posts for a big folder
        var done = new System.Collections.Concurrent.ConcurrentQueue<(VfsEntry Entry, FileItemViewModel Item)>();
        var flushQueued = 0;
        void Flush()
        {
            Interlocked.Exchange(ref flushQueued, 0);
            while (done.TryDequeue(out var row))
            {
                row.Item.Custom = CustomTexts(row.Entry, shown);
            }
        }
        _ = Task.Run(async () =>
        {
            try
            {
                await service.LoadAsync(pending.Select(i => i.Entry!).ToList(), fields, entry =>
                {
                    if (byEntry.TryGetValue(entry, out var item))
                    {
                        done.Enqueue((entry, item));
                        if (Interlocked.Exchange(ref flushQueued, 1) == 0)
                        {
                            Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
                        }
                    }
                }, cts.Token);
                if ((_panelSettings.SortField is not null || GroupedInBackground is not null) && !cts.IsCancellationRequested)
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (ReferenceEquals(_columnCts, cts))
                        {
                            Reapply(); // sorted or grouped by a custom column: order and groups are known now
                        }
                    });
                }
            }
            catch (OperationCanceledException)
            {
                // navigated away
            }
        });
    }

    /// <summary>Header click on a custom column.</summary>
    public void SetSortField(string field)
    {
        if (_panelSettings.SortField == field)
        {
            _panelSettings.SortDescending = !_panelSettings.SortDescending;
        }
        else
        {
            _panelSettings.SortField = field;
            _panelSettings.SortDescending = false;
        }
        RecordFolderView();
        RebuildItems(CursorItem?.FullName, MarkedNames());
        SortChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drive buttons above the panel (setting).</summary>
    public bool ShowDriveButtons => _settings.ShowDriveButtons && _settings.TwoDriveBars && !Services.MacLook.SidebarShown(_settings); // the sidebar lists the drives

    public bool FlatDriveButtons => _settings.FlatDriveButtons;

    public bool ShowDriveCombo => _settings.ShowDriveCombo;

    /// <summary>The path row of the panel (drive box, path, free space) is shown while the drive box or the path line is on.</summary>
    public bool ShowPathRow => ShowDriveCombo || ShowPathLine;

    public bool ShowDriveLabels => _settings.ShowDriveLabels;

    public bool InvertedSelection => _settings.InvertedSelection;

    /// <summary>Column layout of the full view (Data formats): extension column, widths, fit to width.</summary>
    public (bool ExtensionColumn, bool Fit, double Name, double Extension, double Size, double Date, double Attributes) ColumnLayout =>
        (!_settings.ExtensionInName, _settings.FitColumnsToWidth, _settings.NameColumnWidth, _settings.ExtensionColumnWidth, _settings.SizeColumnWidth,
            _settings.DateColumnWidth, _settings.AttributesColumnWidth);

    private (string Directory, Dictionary<string, string> Comments)? _commentCache;

    /// <summary>descript.ion comment of a row (tool tips), read once per folder; null when there is none.</summary>
    public string? CommentOf(FileItemViewModel item)
    {
        if (item.Entry is not { } entry || entry.Path.Parent is not { IsLocal: true } dir)
        {
            return null;
        }
        if (_commentCache is not { } cache || cache.Directory != dir.Path)
        {
            Dictionary<string, string> comments;
            try
            {
                comments = Core.Tools.Descriptions.Read(dir.Path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                comments = [];
            }
            cache = (dir.Path, comments);
            _commentCache = cache;
        }
        return cache.Comments.TryGetValue(entry.Name, out var comment) ? comment : null;
    }

    /// <summary>Path line text without breadcrumbs: the folder with a trailing separator ("C:\x\").</summary>
    partial void OnBreadcrumbsChanged(IReadOnlyList<BreadcrumbSegment> value)
    {
        OnPropertyChanged(nameof(PlainPathText));
        OnPropertyChanged(nameof(IsRemoteConnection));
        OnPropertyChanged(nameof(ConnectionName));
    }

    /// <summary>The panel shows a server or cloud connection (the path line offers to disconnect it).</summary>
    public bool IsRemoteConnection => CurrentPath is { LocalAnchor: null } path && Core.Config.RemoteProtocols.FromScheme(path.Scheme) is not null;

    /// <summary>The saved name of the panel's connection, else its address ("user@server").</summary>
    public string ConnectionName => CurrentPath is { } path && IsRemoteConnection
        ? _settings.Connections.FirstOrDefault(c => c.Scheme == path.Scheme && c.Authority == path.Authority)?.Name ?? path.Authority
        : string.Empty;

    public string PlainPathText => Breadcrumbs is { Count: > 0 } crumbs
        ? string.Concat(crumbs.Select(c => c.Name + c.Separator))
        : PathText;

    public bool ShowPathLine => _settings.ShowPathLine;

    public bool ShowBreadcrumbs => _settings.ShowBreadcrumbs;

    public bool ShowPathButtons => _settings.ShowPathButtons;

    public bool ShowColumnHeaders => _settings.ShowColumnHeaders;

    public bool ShowStatusBar => _settings.ShowStatusBar;

    /// <summary>Layout settings changed (settings window).</summary>
    public void NotifyLayoutSettings()
    {
        _commentCache = null;
        UpdateFreeSpace();
        UpdateStatus();
        OnPropertyChanged(nameof(ColumnLayout));
        foreach (var name in new[] { nameof(Title), nameof(ShowTabIcon), nameof(TabGlyph), nameof(InvertedSelection), nameof(FlatDriveButtons), nameof(ShowDriveLabels), nameof(ShowDriveButtons), nameof(FolderShortcutItems), nameof(HasFolderShortcuts), nameof(DriveBarItems), nameof(ShowDriveCombo), nameof(ShowPathLine), nameof(ShowPathRow), nameof(ShowBreadcrumbs),
                     nameof(ShowPathButtons), nameof(ShowColumnHeaders), nameof(ShowStatusBar) })
        {
            OnPropertyChanged(name);
        }
    }

    /// <summary>Show > Reversed order: flips the current sort direction.</summary>
    public void ReverseSort()
    {
        _panelSettings.SortDescending = !_panelSettings.SortDescending;
        RecordFolderView();
        RebuildItems(CursorItem?.FullName, MarkedNames());
        SortChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>File type filter (Show > All files / Programs / Custom): files must match this mask; folders always show.</summary>
    public string? TypeFilter
    {
        get => _panelSettings.TypeFilter;
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) || value.Trim() is "*" or "*.*" ? null : value.Trim();
            _onlySelected = null;
            _panelSettings.TypeFilter = normalized;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FilterMaskText));
            RebuildItems(CursorItem?.FullName, MarkedNames());
        }
    }

    /// <summary>Show > Only selected files: hides everything not selected right now.</summary>
    public void ShowOnlySelected()
    {
        var marked = MarkedNames();
        if (marked.Count == 0 && CursorItem is { IsParent: false } cursor)
        {
            marked.Add(MarkKey(cursor));
        }
        _onlySelected = marked;
        OnPropertyChanged(nameof(FilterMaskText));
        RebuildItems(CursorItem?.FullName, marked);
    }

    private HashSet<string>? _onlySelected;

    /// <summary>Mask shown at the end of the path line: "*.*", the type filter or "(selected)".</summary>
    public string FilterMaskText => _onlySelected is not null ? "(selected)" : TagFilter is { } tag ? $"(tag: {tag})" : TypeFilter ?? "*.*";

    /// <summary>Navigation/listing errors to show to the user.</summary>
    public event EventHandler<string>? ErrorOccurred;

    /// <summary>A folder the system's privacy settings keep the application out of (macOS Trash): offer to open them.</summary>
    public event EventHandler<NextCommander.Platform.PrivacyPermissionException>? PermissionNeeded;

    public IFileSystemProvider? Provider => CurrentPath is null ? null : _registry.Resolve(CurrentPath);

    public void RequestDriveMenu() => DriveMenuRequested?.Invoke(this, EventArgs.Empty);

    partial void OnViewModeChanged(PanelViewMode value)
    {
        _panelSettings.ViewMode = value;
        RecordFolderView();
        StartThumbnailCaptions();
        CursorMoved?.Invoke(this, EventArgs.Empty);
    }

    public void RefreshDrives()
    {
        try
        {
            Drives = _platform.GetDrives();
        }
        catch (Exception ex)
        {
            // keep the drives listed before; one unexpected mount must not leave the drive bar empty
            Log.Warning(ex, "Drive enumeration failed");
        }
        SyncDriveSelection();
    }

    /// <summary>Takes a drive list read by another tab of the same side (drives plugged in or removed).</summary>
    public void SetDrives(IReadOnlyList<DriveItem> drives)
    {
        Drives = drives;
        SyncDriveSelection();
    }

    /// <summary>Last folder used on each drive (drive root → folder), for changing back to a drive.</summary>
    private readonly Dictionary<string, string> _lastFolderOnDrive = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Asks the passphrase of a locked encrypted drive (set by the main window; true: the last one was wrong).</summary>
    public Func<DriveItem, bool, Task<string?>>? AskDrivePassword { get; set; }

    /// <summary>The panel on the other side (set by the main window): a drive not used here yet opens at its folder there.</summary>
    public Func<PanelViewModel?>? OppositePanel { get; set; }

    /// <summary>Space in the list runs another command (Quick Look by its setting): whether it took the key (set by the main window).</summary>
    public Func<bool>? SpaceKey { get; set; }

    /// <summary>
    /// The user chose a drive (drive box, drive buttons, Alt+F1): goes to its root or the folder last used there.
    /// <see cref="SelectedDrive"/> itself only shows the drive of the current folder; setting it never navigates (a drive
    /// box that picks an item by itself when its list or panel changes must not move the panel to a drive root).
    /// <paramref name="toRoot"/>: always the drive's root (the macOS sidebar's disks, as in Finder; user's report,
    /// 20 December 2026: Macintosh HD went to the folder last used there).
    /// </summary>
    public async Task ChangeDriveAsync(DriveItem drive, bool toRoot = false)
    {
        if (drive.IsLocked)
        {
            // BitLocker / LUKS (user's request, 19 December 2026): unlocked first, then opened
            string? unlocked;
            try
            {
                unlocked = await EncryptedDrives.UnlockAsync(drive, retry => AskDrivePassword?.Invoke(drive, retry) ?? Task.FromResult<string?>(null),
                    CancellationToken.None);
            }
            catch (IOException ex)
            {
                ErrorOccurred?.Invoke(this, ex.Message);
                return;
            }
            if (unlocked is null)
            {
                return;
            }
            RefreshDrives();
            await NavigateAsync(VfsPath.Local(unlocked));
            return;
        }
        if (drive.NeedsMount)
        {
            // Linux: a partition not mounted yet (a second disk): mounted like in the desktop's file manager
            string mounted;
            try
            {
                mounted = await _platform.MountAsync(drive, CancellationToken.None);
            }
            catch (IOException ex)
            {
                ErrorOccurred?.Invoke(this, ex.Message);
                return;
            }
            RefreshDrives();
            await NavigateAsync(VfsPath.Local(mounted));
            return;
        }
        await ChangeDriveCoreAsync(drive, toRoot);
    }

    private Task ChangeDriveCoreAsync(DriveItem drive, bool toRoot)
    {
        switch (drive.Kind)
        {
            case DriveKind.Computer:
                return NavigateAsync(ComputerFileSystemProvider.Root);
            case DriveKind.Documents or DriveKind.Downloads or DriveKind.Desktop or DriveKind.UserHome:
                return NavigateAsync(VfsPath.Local(drive.RootPath));
            case DriveKind.NetworkPlaces:
                return NavigateAsync(NetworkFileSystemProvider.Root);
            case DriveKind.Trash:
                return NavigateAsync(NextCommander.Platform.Trash.TrashFileSystemProvider.Root);
        }
        if (CurrentPath?.LocalAnchor is { } here && SelectedDrive is { } current && !current.IsSpecial)
        {
            _lastFolderOnDrive[current.RootPath] = here.Path;
        }
        if (drive.RootPath.Contains("://", StringComparison.Ordinal))
        {
            return NavigateAsync(VfsPath.Parse(drive.RootPath)); // a phone or camera over MTP
        }
        // Configuration > Operation: the drive's root, or the folder last used there
        var target = drive.RootPath;
        if (!_settings.DriveChangeGoesToRoot && !toRoot)
        {
            if (_lastFolderOnDrive.TryGetValue(drive.RootPath, out var last))
            {
                target = Directory.Exists(last) ? last : drive.RootPath;
            }
            else if (OtherPanelFolderOn(drive) is { } there)
            {
                target = there; // not used here yet: the other panel's folder on it (user's request, 16 December 2026)
            }
        }
        return NavigateAsync(VfsPath.Local(target));
    }

    /// <summary>
    /// The local folder the other panel shows when it is on <paramref name="drive"/>, else null. Decided by the path, not
    /// by the other panel's drive entry: on macOS and Linux the home folder is an entry of its own ("~"), so a panel in
    /// the home folder showed "~" and choosing the system disk went to its root (user's report, 19 December 2026).
    /// </summary>
    private string? OtherPanelFolderOn(DriveItem drive)
    {
        if (OppositePanel?.Invoke() is not { } other || ReferenceEquals(other, this)
            || other.CurrentPath?.LocalAnchor is not { } there
            || !IsOnDrive(there.Path, drive))
        {
            return null;
        }
        return Directory.Exists(there.Path) ? there.Path : null;
    }

    /// <summary>
    /// Whether <paramref name="folder"/> lies on <paramref name="drive"/>: under its root, with no other volume of the
    /// drive list between them (an entry that is only a folder of the same disk, like the home folder, a cloud folder
    /// or a WSL distribution, does not count as another volume).
    /// </summary>
    private bool IsOnDrive(string folder, DriveItem drive)
    {
        if (drive.RootPath.Length == 0 || drive.IsSpecial || !IsUnder(folder, drive.RootPath))
        {
            return false;
        }
        return !Drives.Any(d => !ReferenceEquals(d, drive) && !d.IsSpecial && d.RootPath.Length > 0
            && d.Kind is not (DriveKind.Home or DriveKind.CloudFolder or DriveKind.Wsl)
            && d.RootPath.TrimEnd('/', '\\').Length > drive.RootPath.TrimEnd('/', '\\').Length
            && IsUnder(d.RootPath, drive.RootPath) && IsUnder(folder, d.RootPath));
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="root"/> or lies inside it (a whole name after the root).</summary>
    private static bool IsUnder(string path, string root)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var trimmed = root.TrimEnd('/', '\\');
        if (trimmed.Length == 0)
        {
            return path.StartsWith('/'); // "/": every absolute path
        }
        path = path.TrimEnd('/', '\\');
        return path.Equals(trimmed, comparison)
            || (path.Length > trimmed.Length && path.StartsWith(trimmed, comparison) && path[trimmed.Length] is '/' or '\\');
    }

    /// <summary>Marks that the user did something here (keeps the folder in the thinned history).</summary>
    public void MarkWorkedHere() => _workedHere = true;

    // ---------------------------------------------------------------- tabs: suspend / resume

    /// <summary>Inactive tab: stop watching the directory.</summary>
    public void Suspend()
    {
        _watcher?.Dispose();
        _watcher = null;
        _suspended = true;
    }

    /// <summary>The folder a tab not opened yet will open (its title and icon meanwhile).</summary>
    private VfsPath? _deferredPath;

    /// <summary>How a tab not opened yet opens when it is first shown (null: opened).</summary>
    private Func<Task>? _deferredOpen;

    /// <summary>The folder shown, or the one a tab not opened yet will show.</summary>
    public VfsPath? ShownPath => CurrentPath ?? _deferredPath;

    /// <summary>
    /// A tab not shown at the start: listed when it is first shown, not at the start (every saved tab of both sides was
    /// listed one after another before the panels were ready; a tab on a server could ask for a password).
    /// </summary>
    public void DeferOpen(VfsPath? path, Func<Task> open)
    {
        _deferredPath = path;
        _deferredOpen = open;
        _suspended = true;
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(KnownFolderKind));
        OnPropertyChanged(nameof(IsKnownFolder));
        OnPropertyChanged(nameof(IsDriveRoot));
        OnPropertyChanged(nameof(HasOwnTabIcon));
        OnPropertyChanged(nameof(ShowTabIcon));
        OnPropertyChanged(nameof(TabIcon));
        OnPropertyChanged(nameof(TabGlyph));
    }

    /// <summary>Tab became visible again: catch up with changes and watch again.</summary>
    public async Task ResumeAsync()
    {
        if (!_suspended)
        {
            return;
        }
        _suspended = false;
        if (_deferredOpen is { } open)
        {
            _deferredOpen = null;
            await open();
            _deferredPath = null;
            return;
        }
        if (_panelSettings.LockMode == TabLockMode.LockedResetOnActivate && _panelSettings.LockedPath is { } locked
            && VfsPath.TryParse(locked, out var lockedPath) && lockedPath != CurrentPath)
        {
            await NavigateAsync(lockedPath!);
            return;
        }
        await RefreshAsync();
        if (CurrentPath is { } path && !IsVirtual)
        {
            ResetWatcher(_registry.Resolve(path), path);
        }
    }

    // ---------------------------------------------------------------- navigation

    public async Task<bool> NavigateAsync(VfsPath path, string? focusName = null, bool recordHistory = true)
    {
        _deferredOpen = null; // a tab not opened yet that is sent somewhere: there, not to its saved folder later
        _deferredPath = null;
        // a drive opened in the Computer view: its root
        if (ComputerFileSystemProvider.LocalRootOf(path) is { } driveRoot)
        {
            path = driveRoot.Contains("://", StringComparison.Ordinal) ? VfsPath.Parse(driveRoot) : VfsPath.Local(driveRoot); // a phone: mtp://name/
        }
        // a share or a service of a network machine: the connection itself
        if (NetworkFileSystemProvider.TargetOf(path) is { } target)
        {
            if (target.SharePath is { } share)
            {
                path = VfsPath.Local(share);
            }
            else if (ResolveNetworkTarget is null || await ResolveNetworkTarget(target) is not { } resolved)
            {
                return false;
            }
            else
            {
                path = resolved;
            }
        }
        // A locked tab keeps its directory: changes open in a new tab.
        if (_panelSettings.LockMode == TabLockMode.Locked && LockedNavigation is not null && CurrentPath is not null
            && path != CurrentPath && !IsVirtual)
        {
            await LockedNavigation(path, focusName);
            return true;
        }

        if (_loadCts is not null)
        {
            await _loadCts.CancelAsync();
        }
        var cts = new CancellationTokenSource();
        _loadCts = cts;

        IFileSystemProvider provider;
        IReadOnlyList<VfsEntry> list;
        string? readError = null;
        VfsPath? linkTarget = null;
        try
        {
            provider = _registry.Resolve(path);
            list = WithICloudAppFolders(path, SafeNames(path, await provider.ListAsync(path, cts.Token)));
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when ((path.Container is not null && ex is IOException or UnauthorizedAccessException or NotSupportedException)
            || (path.LocalAnchor is null && ex is IOException and not DirectoryNotFoundException))
        {
            // Archive (corrupt, password cancelled, unknown format) or server (unreachable, login cancelled): report and stay.
            // A folder of a reachable server that may not be read shows "<Read error!>" like local folders.
            Log.Information(ex, "Cannot open archive {Path}", path);
            PathText = CurrentPath?.ToDisplayString() ?? string.Empty;
            if (!ReportConnectionError(path, ex))
            {
                ErrorOccurred?.Invoke(this, $"{path.ToDisplayString()}\n\n{ex.Message}");
            }
            return false;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException
            || (ex is IOException && ex is not DirectoryNotFoundException and not FileNotFoundException
                && ex.HResult is not unchecked((int)0x8007007B) and not unchecked((int)0x8007010B))) // invalid name / not a directory
        {
            // The directory exists but cannot be read: show "<Read error!>" (Enter retries).
            Log.Information(ex, "Cannot read {Path}", path);
            // a link that may not be listed itself (Windows' compatibility junctions such as "Application Data", which
            // deny listing to everyone): its target folder, as Total Commander opens it (user's report, 23 November 2026)
            linkTarget = ex is UnauthorizedAccessException ? ReadableLinkTarget(path) : null;
            if (ex is NextCommander.Platform.PrivacyPermissionException permission && path != CurrentPath)
            {
                // the system's privacy settings keep the application out: offer them (on entering, not on every refresh)
                PermissionNeeded?.Invoke(this, permission);
            }
            provider = _registry.Resolve(path);
            list = [];
            readError = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            Log.Information(ex, "Cannot open {Path}", path);
            PathText = CurrentPath?.ToDisplayString() ?? string.Empty;
            if (!ReportConnectionError(path, ex))
            {
                ErrorOccurred?.Invoke(this, $"{path.ToDisplayString()}\n\n{ex.Message}");
            }
            return false;
        }
        if (cts.IsCancellationRequested)
        {
            return false;
        }
        if (linkTarget is not null)
        {
            return await NavigateAsync(linkTarget, focusName, recordHistory);
        }

        var previous = CurrentPath;
        var wasVirtual = IsVirtual;
        if (previous is not null && !wasVirtual)
        {
            if (CursorItem is { IsParent: false, IsError: false } cursor)
            {
                _cursorMemory[previous] = cursor.FullName;
            }
            ThinHistory(previous);
        }
        if (recordHistory && previous is not null && (previous != path || wasVirtual))
        {
            PushBack(previous);
            _forward.Clear();
            BackForwardChanged();
        }
        if (previous != path)
        {
            _directorySizes.Clear();
        }

        ExitVirtual();
        CurrentPath = path;
        PathText = path.ToDisplayString();
        _onlySelected = null;
        _commentCache = null;
        OnPropertyChanged(nameof(FilterMaskText));
        Breadcrumbs = BuildBreadcrumbs(path);
        _entries = [.. list];
        _readError = readError;
        _panelSettings.Path = path.ToString();
        if (focusName is null && _cursorMemory.TryGetValue(path, out var remembered))
        {
            focusName = remembered;
        }
        if (previous != path)
        {
            _hiddenNames = null;
        }
        if (previous != path || wasVirtual)
        {
            // the folder's own sorting, view mode, grouping and column widths, or the defaults; the tab's first folder
            // (the start, a restored tab) keeps the tab's saved view when the folder has none
            ApplyFolderView(path, keepTabsView: previous is null);
        }
        UpdateColumnSet(rebuild: false);
        RebuildItems(focusName, marked: null);
        SyncDriveSelection();
        UpdateFreeSpace();
        if (!_suspended)
        {
            ResetWatcher(provider, path);
        }
        StartFolderSizes();
        StartFolderNote();
        RecordVisit(path);
        Navigated?.Invoke(this, path);
        return true;
    }

    /// <summary>A server could not be opened: its connection, the folder and the error (the window shows them with the connection's log).</summary>
    public event EventHandler<ConnectionError>? ConnectionFailed;

    /// <summary>Reports the error of a server's folder as the connection's error (false: not a server's folder).</summary>
    /// <summary>
    /// The target of a local link (junction, symbolic link) when it is another folder that exists; null otherwise
    /// (not a link, a link onto itself, a target that is gone).
    /// </summary>
    internal static VfsPath? ReadableLinkTarget(VfsPath path)
    {
        if (!path.IsLocal)
        {
            return null;
        }
        try
        {
            var info = new DirectoryInfo(path.Path);
            if (info.LinkTarget is not { Length: > 0 } target)
            {
                return null;
            }
            var full = Path.GetFullPath(target, info.Parent?.FullName ?? path.Path);
            // a target that is a link again is not followed (no loops between links)
            return Directory.Exists(full) && new DirectoryInfo(full).LinkTarget is null && !string.Equals(Path.TrimEndingDirectorySeparator(full), path.Path, StringComparison.OrdinalIgnoreCase)
                ? VfsPath.Local(full) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private bool ReportConnectionError(VfsPath path, Exception ex)
    {
        if (ConnectionFailed is null || path.IsLocal || path.Container is not null
            || _registry.Providers.OfType<NextCommander.Vfs.Remote.IRemoteProvider>().FirstOrDefault(p => p.CanHandle(path)) is not { } remote)
        {
            return false;
        }
        ConnectionFailed(this, new ConnectionError(remote.ConnectionOf(path), path, ex));
        return true;
    }

    private void RecordVisit(VfsPath path)
    {
        _recent.Remove(path);
        _recent.Insert(0, path);
        var length = Math.Max(1, _settings.FolderHistoryLength);
        if (_recent.Count > length)
        {
            _recent.RemoveRange(length, _recent.Count - length);
        }
        _enteredAt = DateTime.UtcNow;
        _workedHere = false;
    }

    /// <summary>Folders the user only passed through (under a second, nothing done) are dropped from the history list.</summary>
    private void ThinHistory(VfsPath leaving)
    {
        if (_settings.HistoryThinning && !_workedHere && DateTime.UtcNow - _enteredAt < TimeSpan.FromSeconds(1) && _recent.Count > 1 && _recent[0] == leaving)
        {
            _recent.RemoveAt(0);
        }
    }

    /// <summary>Puts back the history saved at the last exit (behind what was visited since).</summary>
    public void RestoreHistory(IEnumerable<string> saved)
    {
        foreach (var text in saved)
        {
            if (VfsPath.TryParse(text, out var path) && !_recent.Contains(path!))
            {
                _recent.Add(path!);
            }
        }
        var length = Math.Max(1, _settings.FolderHistoryLength);
        if (_recent.Count > length)
        {
            _recent.RemoveRange(length, _recent.Count - length);
        }
    }

    /// <summary>Removes a directory from this panel's history list.</summary>
    public void ForgetHistory(VfsPath path) => _recent.Remove(path);

    /// <summary>Puts a folder back into the history at its place (Undo in the folder history).</summary>
    public void RestoreHistoryAt(VfsPath path, int index)
    {
        _recent.Remove(path);
        _recent.Insert(Math.Clamp(index, 0, _recent.Count), path);
    }

    /// <summary>The whole history at once (clearing it, and its Undo).</summary>
    public void SetHistory(IEnumerable<VfsPath> paths)
    {
        _recent.Clear();
        _recent.AddRange(paths);
    }

    /// <summary>Re-reads the directory keeping cursor and marks. Walks up if the directory vanished.</summary>
    /// <summary>The folder of this tab cannot be reached any more: closes the tab when it can (true: closed).</summary>
    public Func<bool>? CloseWhenUnreachable { get; set; }

    public async Task RefreshAsync()
    {
        RefreshPending = false;
        if (CurrentPath is null)
        {
            return;
        }
        // the cursor and the marks are taken when the new list is put in, not before it is read: the user may move or
        // mark while a (remote, big) folder is read, and that must not be undone (a test caught the cursor jumping
        // back, 3 December 2026)
        (string? Name, HashSet<string> Marked, int Index) Keep() =>
            (CursorItem?.FullName, MarkedNames(), CursorItem is null ? 0 : IndexOf(CursorItem));
        var fromWatch = _watchRefresh;
        _watchRefresh = false;
        if (!fromWatch && CurrentPath == NetworkFileSystemProvider.Root && _registry.Resolve(CurrentPath) is NetworkFileSystemProvider network)
        {
            network.Rescan(); // Ctrl+R in the network: scan again
        }

        if (IsVirtual && _virtualSource is { } source)
        {
            try
            {
                SetVirtualEntries(await source(CancellationToken.None));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Information(ex, "Virtual list refresh failed");
            }
            var (virtualCursor, virtualMarked, virtualIndex) = Keep();
            RebuildItems(virtualCursor, virtualMarked, virtualIndex);
            return;
        }

        var path = CurrentPath;
        var provider = _registry.Resolve(path);
        IReadOnlyList<VfsEntry> list;
        try
        {
            list = WithICloudAppFolders(path, SafeNames(path, await provider.ListAsync(path, CancellationToken.None)));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException)
        {
            _entries = [];
            _readError = ex.Message;
            RebuildItems(null, null);
            StartFolderNote();
            return;
        }
        catch (Exception ex) when (ex is IOException)
        {
            // Directory deleted/unmounted, server gone: the tab closes when the side has others (user's request,
            // 20 November 2026); the last tab goes to the nearest existing parent.
            Log.Information(ex, "{Path} cannot be reached", path);
            if (CloseWhenUnreachable?.Invoke() == true)
            {
                return;
            }
            for (var p = path.Parent; p is not null; p = p.Parent)
            {
                if (await NavigateAsync(p, recordHistory: false))
                {
                    return;
                }
            }
            return;
        }
        if (CurrentPath != path || IsVirtual)
        {
            return; // navigated meanwhile
        }
        var (cursorName, marked, cursorIndex) = Keep();
        List<VfsEntry> fresh = [.. list];
        var reuseRows = false;
        if (_readError is null && _entries.Count > 0)
        {
            // the unchanged entries keep their objects and rows (memory audit, 4 December 2026: a busy folder of 50,000
            // files made every row again every 2 s; Ctrl+R too since 20 December 2026: 2.1 s for 100,000 files); a
            // watched change to an unchanged folder rebuilds nothing, Ctrl+R still lays the rows out again
            var before = new Dictionary<string, VfsEntry>(_entries.Count, StringComparer.Ordinal);
            foreach (var entry in _entries)
            {
                before.TryAdd(entry.Name, entry);
            }
            var unchanged = fresh.Count == _entries.Count;
            for (var i = 0; i < fresh.Count; i++)
            {
                if (before.TryGetValue(fresh[i].Name, out var old) && old == fresh[i])
                {
                    fresh[i] = old;
                }
                else
                {
                    unchanged = false;
                }
            }
            if (unchanged && fromWatch)
            {
                _changeRefresh = false;
                UpdateFreeSpace();
                return;
            }
            reuseRows = true;
        }
        _entries = fresh;
        _readError = null;
        RebuildItems(cursorName, marked, cursorIndex, reuseRows);
        StartFolderSizes();
        StartFolderNote();
        UpdateFreeSpace();
    }

    public async Task OpenCursorAsync()
    {
        var item = CursorItem;
        if (item is null || CurrentPath is null)
        {
            return;
        }
        if (item.IsError)
        {
            await NavigateAsync(CurrentPath, recordHistory: false); // retry
            return;
        }
        if (item.IsGroupHeader)
        {
            ToggleGroup(item);
            return;
        }
        if (item.IsParent)
        {
            await GoUpAsync();
            return;
        }
        var entry = item.Entry!;
        if (IsMacApp(entry))
        {
            MarkWorkedHere();
            try
            {
                (LaunchOverride ?? _platform.OpenWithDefaultApp)(entry.Path.Path);
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                ErrorOccurred?.Invoke(this, ex.Message);
            }
            return;
        }
        if (MainWindowViewModel.IsVaultFolder(entry))
        {
            // an encrypted vault opens decrypted (Ctrl+PgDn still enters the folder as it is)
            await NavigateAsync(Core.Vault.CryptomatorFileSystemProvider.RootOf(entry.Path));
            return;
        }
        if (entry.IsDirectory)
        {
            await NavigateAsync(entry.Path);
            return;
        }
        await OpenFileAsync(entry, here: true);
    }

    /// <summary>
    /// Opens a file as Enter does: the internal associations, an archive entered (when set), else the system's app;
    /// <paramref name="here"/>: it is in this panel's folder (the folder counts as worked in). Raises <see cref="FileOpened"/>.
    /// </summary>
    public async Task OpenFileAsync(VfsEntry entry, bool here)
    {
        if (OpenHandler is not null && await OpenHandler(entry))
        {
            if (here)
            {
                MarkWorkedHere();
            }
            FileOpened?.Invoke(this, entry.Path);
            return;
        }
        if (_settings.OpenArchivesOnEnter && _registry.FindContainerRoot(entry) is { } root)
        {
            await NavigateAsync(root);
            return;
        }
        if (here)
        {
            MarkWorkedHere();
        }
        try
        {
            var local = entry.Path.IsLocal ? entry.Path.Path : await ExtractToTempAsync(entry);
            (LaunchOverride ?? _platform.OpenWithDefaultApp)(local);
            FileOpened?.Invoke(this, entry.Path);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            ErrorOccurred?.Invoke(this, ex.Message);
        }
    }

    /// <summary>A file was opened (Enter, a double click, Open with): Files > Recent files.</summary>
    public event EventHandler<VfsPath>? FileOpened;

    /// <summary>Ctrl+PgDn: opens the file under the cursor as an archive (also .docx, .jar, ...).</summary>
    public async Task OpenAsArchiveAsync()
    {
        if (CursorItem?.Entry is { IsDirectory: false } entry && _registry.FindContainerRoot(entry, force: true) is { } root)
        {
            await NavigateAsync(root);
        }
        else if (CursorItem?.Entry is { } app && IsMacApp(app))
        {
            await NavigateAsync(app.Path); // into the app, as Finder's Show Package Contents
        }
        else if (CursorItem is { IsDirectory: true })
        {
            await OpenCursorAsync();
        }
    }

    /// <summary>
    /// macOS: an app (a local "Name.app" folder) is started by Enter and a double click as in Finder, not entered
    /// (user's request, 11 December 2026); Ctrl+PgDn goes into it.
    /// </summary>
    internal static bool IsMacApp(VfsEntry entry) =>
        OperatingSystem.IsMacOS() && entry.IsDirectory && entry.Path.IsLocal
        && entry.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts an app instead of <see cref="IPlatformService.OpenWithDefaultApp"/> (tests).</summary>
    internal static Action<string>? LaunchOverride { get; set; }

    /// <summary>A server's, archive's or plugin's names are data: one that would leave its folder is not shown.</summary>
    private static IReadOnlyList<VfsEntry> SafeNames(VfsPath folder, IReadOnlyList<VfsEntry> entries) =>
        folder.IsLocal
            ? entries
            : EntryNames.OnlyListable(entries, e => Log.Warning("Left out the entry {Name} of {Folder}: its name would leave the folder", e.Name, folder));

    /// <summary>Copies a file from an archive (or another provider) to a temp folder so other programs can open it.</summary>
    public async Task<string> ExtractToTempAsync(VfsEntry entry)
    {
        var dir = NextCommander.Core.Config.PrivateTemp.Folder("NextCommander-open");
        Directory.CreateDirectory(dir);
        var target = Path.Combine(dir, EntryNames.Leaf(entry.Name));
        await using var source = await _registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None);
        await using var output = File.Create(target);
        await source.CopyToAsync(output);
        return target;
    }

    public async Task GoUpAsync()
    {
        if (IsVirtual && CurrentPath is { } listBase)
        {
            await NavigateAsync(listBase, recordHistory: false); // leave the list
            return;
        }
        var current = CurrentPath;
        if (AtICloudTop)
        {
            return; // iCloud Drive is the top, as in Finder
        }
        if (current is not null && ICloudUp(current, out var appName) is { } icloudUp)
        {
            await NavigateAsync(icloudUp, focusName: appName);
            return;
        }
        if (current?.Up(out var focusName) is { } up)
        {
            await NavigateAsync(up, focusName: focusName); // the archive root goes back to the folder holding the archive
        }
    }

    /// <summary>
    /// The root of the drive the panel is on: for a local folder the drive (mount point) holding it, e.g. a disk under
    /// /media; already there (or on no drive), the root of the file system, an archive or a server.
    /// </summary>
    public async Task GoToRootAsync()
    {
        if (CurrentPath is { IsLocal: true } local && DriveRootOf(local.Path) is { } driveRoot)
        {
            await NavigateAsync(VfsPath.Local(driveRoot));
            return;
        }
        var p = CurrentPath;
        while (p?.Parent is not null)
        {
            p = p.Parent;
        }
        if (p is not null && (p != CurrentPath || IsVirtual))
        {
            await NavigateAsync(p);
        }
    }

    /// <summary>The folder of the drive a local path is on (the longest drive root above it), when the path is not that folder itself.</summary>
    private string? DriveRootOf(string path)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        string Trim(string p) => p.Length > 1 ? p.TrimEnd('/', '\\') : p;
        var current = Trim(path);
        var root = Drives
            .Where(d => d.Kind != DriveKind.Home && d.RootPath.Length > 1)
            .Select(d => Trim(d.RootPath))
            .Where(r => current.StartsWith(r, comparison) && (current.Length == r.Length || current[r.Length] is '/' or '\\'))
            .OrderByDescending(r => r.Length)
            .FirstOrDefault();
        if (root is null || string.Equals(root, current, comparison))
        {
            return null;
        }
        return root.EndsWith(':') ? root + Path.DirectorySeparatorChar : root; // "C:" -> "C:\"
    }

    public Task GoBackAsync() => GoBackAsync(0);

    public Task GoForwardAsync() => GoForwardAsync(0);

    /// <summary>Back to the <paramref name="index"/>th folder of <see cref="BackHistory"/> (0 = one step); the folders passed go to Forward.</summary>
    public Task GoBackAsync(int index) => JumpAsync(_back, _forward, index);

    /// <summary>Forward to the <paramref name="index"/>th folder of <see cref="ForwardHistory"/>; the folders passed go to Back.</summary>
    public Task GoForwardAsync(int index) => JumpAsync(_forward, _back, index);

    /// <summary>
    /// Several steps at once, as a browser's history list: the target leaves <paramref name="from"/>, the current folder
    /// and the folders passed go to <paramref name="to"/> (the nearest one last, so the next step goes back to it).
    /// </summary>
    private async Task JumpAsync(List<VfsPath> from, List<VfsPath> to, int index)
    {
        if (CurrentPath is not { } current || index < 0 || index >= from.Count)
        {
            return;
        }
        var steps = index + 1;
        var target = from[^steps];
        if (!await NavigateAsync(target, recordHistory: false))
        {
            return;
        }
        var passed = from.GetRange(from.Count - steps + 1, steps - 1); // between the target and the current folder, the farthest first
        from.RemoveRange(from.Count - steps, steps);
        to.Add(current);
        for (var i = passed.Count - 1; i >= 0; i--)
        {
            to.Add(passed[i]);
        }
        BackForwardChanged();
    }

    /// <summary>
    /// Path typed into the path box / "cd": absolute, relative, "~", environment variables, and
    /// "path\:" (go to the parent of path with the cursor on it).
    /// </summary>
    public async Task NavigateToTextAsync(string text)
    {
        text = Core.Commands.EnvironmentExpander.Expand(text.Trim().Trim('"'));
        if (text.Length == 0)
        {
            PathText = CurrentPath?.ToDisplayString() ?? string.Empty;
            return;
        }
        if (text == "~" || text.StartsWith("~/", StringComparison.Ordinal))
        {
            text = _platform.HomeDirectory + text[1..];
        }
        var focusOnItself = false;
        if (text.Length > 2 && (text.EndsWith("\\:", StringComparison.Ordinal) || text.EndsWith("/:", StringComparison.Ordinal)))
        {
            text = text[..^2];
            focusOnItself = true;
        }

        VfsPath? target = null;
        try
        {
            if (text.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(text))
            {
                if (!VfsPath.TryParse(text, out target))
                {
                    target = null;
                }
            }
            else if (CurrentPath is not null)
            {
                target = CurrentPath.IsLocal
                    ? VfsPath.Local(Path.GetFullPath(Path.Combine(CurrentPath.Path, text)))
                    : CurrentPath.Combine(text);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            target = null;
        }
        if (target is null)
        {
            PathText = CurrentPath?.ToDisplayString() ?? string.Empty;
            ErrorOccurred?.Invoke(this, $"Invalid path: {text}");
            return;
        }

        target = _registry.MapIntoContainers(target);

        // "cd file" or "cd dir\:" → go to the parent and put the cursor on the item.
        var provider = _registry.Resolve(target);
        var entry = await provider.GetEntryAsync(target, CancellationToken.None);
        if ((focusOnItself || entry is { IsDirectory: false }) && target.Parent is { } parent && entry is not null)
        {
            await NavigateAsync(parent, focusName: target.Name);
            return;
        }
        if (!await NavigateAsync(target))
        {
            PathText = CurrentPath?.ToDisplayString() ?? string.Empty;
        }
    }

    public Task<VfsEntry?> GetEntryAsync(VfsPath path) => _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None);

    /// <summary>Subdirectories of <paramref name="path"/> (breadcrumb drop-downs, copy dialog suggestions, tree).</summary>
    public async Task<IReadOnlyList<VfsEntry>> ListSubdirectoriesAsync(VfsPath path, int max = 200)
    {
        try
        {
            var all = await _registry.Resolve(path).ListListableAsync(path, CancellationToken.None);
            return all.Where(e => e.IsDirectory && (_settings.ShowHidden || !e.IsHidden))
                .OrderBy(e => e.Name, NaturalStringComparer.Instance)
                .Take(max)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }
    }

    private static List<BreadcrumbSegment> BuildBreadcrumbs(VfsPath path)
    {
        if (ICloudBreadcrumbs(path) is { } icloud)
        {
            return icloud;
        }
        // Archive paths continue the chain of the folder holding the archive: C:\ › x › a.zip › dir.
        var chain = new List<VfsPath>();
        for (var p = path; p is not null; p = p.Up(out _))
        {
            chain.Add(p);
        }
        chain.Reverse();
        var result = new List<BreadcrumbSegment>(chain.Count);
        for (var i = 0; i < chain.Count; i++)
        {
            var p = chain[i];
            var name = p.Container is { } container && p.Path == "/"
                ? container.Name
                : i == 0 ? (p.IsLocal ? p.Path : $"{p.Scheme}://{p.Authority}") : p.Name;
            result.Add(new BreadcrumbSegment(name, p, i == chain.Count - 1));
        }
        return result;
    }

    // ---------------------------------------------------------------- virtual lists (branch view, LOADLIST)

    /// <summary>Ctrl+B: all files below the current directory. Ctrl+Shift+B: only below the marked folders.</summary>
    public async Task ToggleBranchViewAsync(bool selectedOnly)
    {
        if (IsVirtual && CurrentPath is { } back)
        {
            await NavigateAsync(back, recordHistory: false);
            return;
        }
        if (CurrentPath is not { } dir)
        {
            return;
        }
        IReadOnlyList<VfsEntry> roots;
        if (selectedOnly)
        {
            roots = GetSelectedEntries();
            if (roots.Count == 0)
            {
                return;
            }
        }
        else
        {
            var self = await GetEntryAsync(dir) ?? new VfsEntry { Name = dir.Name, Path = dir, IsDirectory = true };
            roots = [self];
        }
        var registry = _registry;
        await ShowVirtualListAsync(selectedOnly ? "Branch View (selected)" : "Branch View", dir,
            ct => BranchLister.ListAsync(registry, roots, cancellationToken: ct), plainNames: true);
    }

    /// <summary>LOADLIST: shows the files/folders listed in a text file (one path per line).</summary>
    public Task LoadListFileAsync(string listFile)
    {
        var baseDir = CurrentPath ?? VfsPath.Local(Path.GetDirectoryName(Path.GetFullPath(listFile))!);
        var registry = _registry;
        return ShowVirtualListAsync("List: " + Path.GetFileName(listFile), baseDir, async ct =>
        {
            var result = new List<VfsEntry>();
            foreach (var line in await File.ReadAllLinesAsync(listFile, ct))
            {
                var text = line.Trim().Trim('"');
                if (text.Length == 0 || !VfsPath.TryParse(text, out var p))
                {
                    continue;
                }
                if (await registry.Resolve(p!).GetEntryAsync(p!, ct) is { } e)
                {
                    result.Add(e);
                }
            }
            return result;
        });
    }

    /// <summary>Shows arbitrary entries (search results, list files) as a panel; ".." / Backspace returns.</summary>
    /// <param name="plainNames">The rows show the files' own names, not their paths below <paramref name="baseDirectory"/>.</param>
    public async Task ShowVirtualListAsync(string title, VfsPath baseDirectory, Func<CancellationToken, Task<IReadOnlyList<VfsEntry>>> source,
        bool plainNames = false)
    {
        if (_loadCts is not null)
        {
            await _loadCts.CancelAsync();
        }
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IReadOnlyList<VfsEntry> list;
        try
        {
            list = await source(cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorOccurred?.Invoke(this, ex.Message);
            return;
        }
        if (CurrentPath != baseDirectory && CurrentPath is not null)
        {
            PushBack(CurrentPath);
            BackForwardChanged();
        }
        _watcher?.Dispose();
        _watcher = null;
        _virtualSource = source;
        _virtualBase = baseDirectory;
        _virtualPlainNames = plainNames;
        CurrentPath = baseDirectory;
        VirtualTitle = title;
        PathText = baseDirectory.ToDisplayString() + "  [" + title + "]";
        Breadcrumbs = BuildBreadcrumbs(baseDirectory);
        _readError = null;
        SetVirtualEntries(list);
        RebuildItems(null, null);
        StartFolderNote();
    }

    private void SetVirtualEntries(IReadOnlyList<VfsEntry> list)
    {
        _entries = [.. list];
        _virtualNames = new Dictionary<VfsEntry, string>(ReferenceEqualityComparer.Instance);
        foreach (var e in _entries)
        {
            var relative = _virtualBase is { } b ? e.Path.GetRelativeTo(b) : null;
            _virtualNames[e] = string.IsNullOrEmpty(relative) ? e.Path.ToDisplayString() : relative.Replace('/', Path.DirectorySeparatorChar);
        }
    }

    private void ExitVirtual()
    {
        VirtualTitle = null;
        _virtualNames = null;
        _virtualPlainNames = false;
        _virtualSource = null;
        _virtualBase = null;
    }

    // ---------------------------------------------------------------- sorting / building rows

    public void SetSort(SortColumn column)
    {
        _panelSettings.SortField = null;
        if (_panelSettings.SortColumn == column)
        {
            _panelSettings.SortDescending = !_panelSettings.SortDescending;
        }
        else
        {
            _panelSettings.SortColumn = column;
            _panelSettings.SortDescending = column is SortColumn.Date or SortColumn.Size; // newest/biggest first
        }
        RecordFolderView();
        RebuildItems(CursorItem?.FullName, MarkedNames());
        SortChanged?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- groups (Show > Group by)

    /// <summary>The column key this tab's list is grouped by (<see cref="GroupKeys"/>); null = no groups.</summary>
    public string? Grouping => _panelSettings.GroupBy;

    /// <summary>The columns the list can be grouped by now: the ones the full view shows, with their headers.</summary>
    public IReadOnlyList<(string Key, string Header)> GroupableColumns
    {
        get
        {
            var list = new List<(string, string)> { (GroupKeys.Name, "Name") };
            if (ColumnLayout.ExtensionColumn)
            {
                list.Add((GroupKeys.Extension, "Extension"));
            }
            foreach (var shown in ShownFields)
            {
                var spec = ActiveColumnSet?.Columns.FirstOrDefault(c => string.Equals(c.Field, shown, StringComparison.OrdinalIgnoreCase));
                var header = string.IsNullOrWhiteSpace(spec?.Header) ? ColumnValues?.Columns.Find(shown)?.DisplayName ?? shown : spec.Header;
                list.Add((GroupKeys.Custom(shown), header));
            }
            if (ActiveColumnSet?.KeepStandardColumns != false)
            {
                list.Add((GroupKeys.Size, "Size"));
                list.Add((GroupKeys.Date, "Date"));
                list.Add((GroupKeys.Attributes, "Attributes"));
            }
            return list;
        }
    }

    /// <summary>Folded groups (their keys); the files of a folded group are not in the list.</summary>
    private readonly HashSet<string> _collapsedGroups = new(StringComparer.Ordinal);

    /// <summary>Show > Group by: the list in groups by a column key (null: none); every group is open again.</summary>
    public void SetGrouping(string? key)
    {
        _panelSettings.GroupBy = NormalizedGroupKey(key);
        _collapsedGroups.Clear();
        RecordFolderView();
        RebuildItems(CursorItem?.FullName, MarkedNames());
        OnPropertyChanged(nameof(Grouping));
    }

    private static readonly string[] s_builtInGroupKeys = [GroupKeys.Name, GroupKeys.Extension, GroupKeys.Size, GroupKeys.Date, GroupKeys.Attributes];

    /// <summary>A grouping key as typed (a button, the command line): any case; null for an empty or unknown one.</summary>
    private static string? NormalizedGroupKey(string? key)
    {
        key = key?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }
        if (key.StartsWith(GroupKeys.CustomPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var field = key[GroupKeys.CustomPrefix.Length..].Trim();
            return field.Contains('.', StringComparison.Ordinal) ? GroupKeys.Custom(field.ToLowerInvariant()) : null;
        }
        return s_builtInGroupKeys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Folds a group's files away, or shows them again (Enter or a double click on its header).</summary>
    public void ToggleGroup(FileItemViewModel header)
    {
        if (header.GroupKey is not { } key)
        {
            return;
        }
        if (!_collapsedGroups.Remove(key))
        {
            _collapsedGroups.Add(key);
        }
        RebuildItems(null, MarkedNames(), CursorItem is null ? 0 : IndexOf(CursorItem));
        if (Items.FirstOrDefault(i => i.GroupKey == key) is { } again)
        {
            CursorItem = again;
        }
    }

    /// <summary>The files of a group: the ones after its header up to the next header.</summary>
    public IReadOnlyList<FileItemViewModel> GroupItems(FileItemViewModel header)
    {
        var start = IndexOf(header);
        if (start < 0)
        {
            return [];
        }
        var members = new List<FileItemViewModel>();
        for (var i = start + 1; i < Items.Count && !Items[i].IsGroupHeader; i++)
        {
            if (Items[i].Entry is not null)
            {
                members.Add(Items[i]);
            }
        }
        return members;
    }

    /// <summary>
    /// A plain click on a group's header (Explorer): the group's files are the marked ones, nothing else is. A folded
    /// group's files are not in the list: their marks are kept until the group opens.
    /// </summary>
    public void SelectGroup(FileItemViewModel header)
    {
        if (!header.IsGroupHeader)
        {
            return;
        }
        foreach (var item in Items)
        {
            if (item.IsMarked)
            {
                item.IsMarked = false;
            }
        }
        _marksInFoldedGroups.Clear();
        if (header.IsCollapsed)
        {
            if (header.GroupKey is { } key && _foldedGroupMembers.TryGetValue(key, out var names))
            {
                _marksInFoldedGroups.UnionWith(names);
            }
        }
        else
        {
            foreach (var member in GroupItems(header))
            {
                member.IsMarked = true;
            }
        }
        _workedHere = true;
        UpdateStatus();
    }

    /// <summary>The mark keys of the files of each folded group (their rows are not in the list).</summary>
    private readonly Dictionary<string, List<string>> _foldedGroupMembers = new(StringComparer.Ordinal);

    /// <summary>The list with a header before each group; "[..]" and a read error stay on top.</summary>
    private List<FileItemViewModel> Group(List<FileItemViewModel> items)
    {
        _foldedGroupMembers.Clear();
        if (_panelSettings.GroupBy is not { } key)
        {
            _marksInFoldedGroups.Clear();
            return items;
        }
        _marksInFoldedGroups.Clear();
        var result = items.Where(i => i.Entry is null).ToList();
        var now = DateTime.Now;
        var field = GroupKeys.FieldOf(key);
        Func<VfsEntry, (bool Loaded, object? Value)>? value = field is null ? null : e => GroupValue(e, field);
        var groups = items.Where(i => i.Entry is not null)
            .Select(i => (Item: i, Group: GroupOf(i.Entry!, key, now, value)))
            .GroupBy(g => g.Group.Key, StringComparer.Ordinal)
            .Select(g => (g.First().Group, Items: g.Select(x => x.Item).ToList()))
            .ToList();
        // the groups' own order (folders first); reversed with the matching sort reversed (oldest first, Z to A, small to big)
        var s = _panelSettings;
        var reverse = key switch
        {
            GroupKeys.Date => s.SortField is null && s.SortColumn == SortColumn.Date && !s.SortDescending,
            GroupKeys.Name => s.SortField is null && s.SortColumn == SortColumn.Name && s.SortDescending,
            GroupKeys.Size => s.SortField is null && s.SortColumn == SortColumn.Size && !s.SortDescending,
            _ => field is not null && s.SortField == field && (IsDateField(field) ? !s.SortDescending : s.SortDescending),
        };
        var folders = groups.Where(g => g.Group.Rank < 0).ToList();
        var others = groups.Where(g => g.Group.Rank >= 0)
            .OrderBy(g => g.Group.Rank).ThenBy(g => g.Group.Order, StringComparer.CurrentCulture).ToList();
        if (reverse)
        {
            others.Reverse();
        }
        foreach (var (group, members) in folders.Concat(others))
        {
            var collapsed = _collapsedGroups.Contains(group.Key);
            result.Add(FileItemViewModel.CreateGroupHeader(group.Key, group.Literal ? group.Title : Localizer.T(group.Title), members.Count, collapsed));
            if (!collapsed)
            {
                result.AddRange(members);
            }
            else
            {
                _marksInFoldedGroups.UnionWith(members.Where(m => m.IsMarked).Select(m => m.FullName));
                _foldedGroupMembers[group.Key] = members.Select(m => m.FullName).ToList();
            }
        }
        return result;
    }

    /// <summary>The kind of an entry as the "Kind" column and its groups name it (English: translated when shown).</summary>
    public static string KindTitle(VfsEntry entry) => FileKinds.Classify(entry) switch
    {
        FileKind.Folder => "Folder",
        FileKind.Archive => "Archives",
        FileKind.Image => "Images",
        FileKind.Audio => "Audio",
        FileKind.Video => "Videos",
        FileKind.Code => "Code",
        FileKind.Document or FileKind.Pdf => "Documents",
        FileKind.Executable => "Programs",
        _ => "Other files",
    };

    private static readonly NextCommander.Core.Columns.FileInfoColumns s_fileInfo = new();

    private bool IsDateField(string field) => ColumnValues?.Columns.Find(field)?.Kind == NextCommander.Core.Columns.ColumnKind.Date;

    /// <summary>
    /// The value a list is grouped by: the cheap ones at once (the file's own times, kind, tags), the others from the
    /// background values (not loaded yet: the list is grouped again when they arrive).
    /// </summary>
    private (bool Loaded, object? Value) GroupValue(VfsEntry entry, string field)
    {
        if (string.Equals(field, "tags.names", StringComparison.OrdinalIgnoreCase))
        {
            var tags = Core.Tags.TagStore.Current is { } store ? TagsOfEntry(store, entry) : [];
            // sorted: the same tags given in another order are the same group
            return (true, tags.Count == 0 ? null : string.Join(", ", tags.Order(StringComparer.CurrentCultureIgnoreCase)));
        }
        if (IsReadAtOnce(field))
        {
            var values = s_fileInfo.GetValuesAsync(entry, [field], null!, CancellationToken.None).Result;
            return (true, values.GetValueOrDefault(field));
        }
        return ColumnValues is { } service && service.TryGet(entry, field, out var v) ? (true, v) : (false, null);
    }

    /// <summary>
    /// The group of an entry by a column key: its key, title (English and translated when shown, unless
    /// <c>Literal</c>: a value of the file), rank and order within the rank. Folders are a group of their own first.
    /// </summary>
    public static (string Key, string Title, int Rank, string Order, bool Literal) GroupOf(VfsEntry entry, string key, DateTime now,
        Func<VfsEntry, (bool Loaded, object? Value)>? value = null)
    {
        if (entry.IsDirectory)
        {
            return ("folders", "Folders", -1, string.Empty, false);
        }
        switch (key)
        {
            case GroupKeys.Date:
                return DateGroup(entry.LastWriteTime, now);
            case GroupKeys.Size:
                (string, int) size = entry.Size switch
                {
                    0 => ("Empty (0 bytes)", 0),
                    < 16 * 1024 => ("Tiny", 1),
                    < 1024 * 1024 => ("Small", 2),
                    < 128 * 1024 * 1024 => ("Medium", 3),
                    < 1024L * 1024 * 1024 => ("Large", 4),
                    _ => ("Huge", 5),
                };
                return ("size:" + size.Item1, size.Item1, size.Item2, string.Empty, false);
            case GroupKeys.Extension:
                var extension = entry.Extension.TrimStart('.').ToUpperInvariant();
                return extension.Length == 0
                    ? ("ext:", "No extension", 1, string.Empty, false)
                    : ("ext:" + extension, extension, 0, extension, true);
            case GroupKeys.Attributes:
                var attributes = FileItemViewModel.FormatAttributes(entry);
                return ("attr:" + attributes, attributes.Length == 0 ? "-" : attributes, 0, attributes, true);
            case GroupKeys.Name:
                var name = entry.Name.TrimStart();
                var first = name.Length == 0 ? ' ' : name[0];
                if (char.IsLetter(first))
                {
                    var letter = char.ToUpper(first, CultureInfo.CurrentCulture).ToString();
                    return ("letter:" + letter, letter, 1, letter, true);
                }
                return char.IsDigit(first) ? ("letter:0-9", "0–9", 0, string.Empty, true) : ("letter:#", "#", 2, string.Empty, true);
        }
        var field = GroupKeys.FieldOf(key) ?? key;
        var (loaded, v) = value?.Invoke(entry) ?? (false, null);
        if (!loaded)
        {
            return ("pending", "…", 99998, string.Empty, true);
        }
        if (v is DateTime time)
        {
            return DateGroup(time, now);
        }
        if (string.Equals(field, "file.kind", StringComparison.OrdinalIgnoreCase) && v is string kind)
        {
            return ("type:" + kind, kind, kind == Localizer.T("Other files") ? 1 : 0, kind, true);
        }
        var text = v is null ? string.Empty : NextCommander.Core.Columns.ColumnRegistry.Format(v, NextCommander.Core.Columns.ColumnKind.Text);
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Equals(field, "tags.names", StringComparison.OrdinalIgnoreCase)
                ? ("value:", "No tags", 1, string.Empty, false)
                : ("value:", "(empty)", 1, string.Empty, false);
        }
        var order = v switch
        {
            long or int or short or byte or ulong or uint or double or float or decimal =>
                (Convert.ToDouble(v, CultureInfo.InvariantCulture) + 1e15).ToString("0000000000000000000.000000", CultureInfo.InvariantCulture),
            TimeSpan span => span.Ticks.ToString("D20", CultureInfo.InvariantCulture),
            _ => text,
        };
        return ("value:" + text, text, 0, order, true);
    }

    /// <summary>"Today", "Yesterday", "Earlier this week" ... "Last month", "Earlier this year", then each older year (newest first).</summary>
    private static (string Key, string Title, int Rank, string Order, bool Literal) DateGroup(DateTime time, DateTime now)
    {
        if (time == DateTime.MinValue || time.Year < 1980)
        {
            return ("date:unknown", "Unknown date", 99999, string.Empty, false);
        }
        var local = time.Kind == DateTimeKind.Utc ? time.ToLocalTime() : time;
        var today = now.Date;
        var firstDay = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
        var weekStart = today.AddDays(-(((int)today.DayOfWeek - (int)firstDay + 7) % 7));
        var monthStart = new DateTime(today.Year, today.Month, 1);
        var yearStart = new DateTime(today.Year, 1, 1);
        (string, string, int) group =
            local >= today.AddDays(1) ? ("future", "In the future", 0)
            : local >= today ? ("today", "Today", 1)
            : local >= today.AddDays(-1) ? ("yesterday", "Yesterday", 2)
            : local >= weekStart ? ("thisweek", "Earlier this week", 3)
            : local >= weekStart.AddDays(-7) ? ("lastweek", "Last week", 4)
            : local >= monthStart ? ("thismonth", "Earlier this month", 5)
            : local >= monthStart.AddMonths(-1) ? ("lastmonth", "Last month", 6)
            : local >= yearStart ? ("thisyear", "Earlier this year", 7)
            : ("year" + local.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), local.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), 10000 - local.Year + 10);
        return ("date:" + group.Item1, group.Item2, group.Item3, string.Empty, group.Item1.StartsWith("year", StringComparison.Ordinal));
    }

    /// <summary>Re-applies visibility, colors and formatting settings.</summary>
    public void Reapply()
    {
        if (_suspended && CurrentPath is not null && !IsVirtual)
        {
            // a hidden tab: built when it is shown again (ResumeAsync refreshes it); a tag or a theme change built every
            // open tab of both sides
            return;
        }
        RebuildItems(CursorItem?.FullName, MarkedNames(), CursorItem is null ? 0 : IndexOf(CursorItem));
    }

    /// <summary>The panel shows a selection pool (its items come from many folders: two may share a name).</summary>
    public bool InPool => Core.Pools.PoolFileSystemProvider.PoolOf(CurrentPath) is not null;

    /// <summary>What tells an entry apart in this list: its shown name, or in a pool its full path (two folders' a.txt).</summary>
    private string KeyOf(VfsEntry e) => InPool ? e.Path.ToString() : DisplayNameOf(e);

    private string MarkKey(FileItemViewModel item) => item.Entry is { } e ? KeyOf(e) : item.FullName;

    private HashSet<string> MarkedNames()
    {
        var names = Items.Where(i => i.IsMarked).Select(MarkKey).ToHashSet(StringComparer.Ordinal);
        names.UnionWith(_marksInFoldedGroups); // kept while their group is folded
        return names;
    }

    /// <summary>Marked files of folded groups (not in the list, not worked on; marked again when their group opens).</summary>
    private readonly HashSet<string> _marksInFoldedGroups = new(StringComparer.Ordinal);

    /// <summary>Configuration > Ignore list: names / masks, or full paths, that are never shown (null = nothing ignored).</summary>
    private Func<VfsEntry, bool>? IgnoreMatcher()
    {
        if (!_settings.IgnoreListEnabled || _settings.IgnoreList.Count == 0)
        {
            return null;
        }
        var names = new List<WildcardMatcher>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in _settings.IgnoreList)
        {
            var line = raw.Trim().Trim('"');
            if (line.Length == 0)
            {
                continue;
            }
            // a full path: "C:\\..." on Windows, "/..." elsewhere (a separator at 0 was taken for a mask: paths were never
            // hidden on macOS / Linux; 6 December 2026)
            if (line.IndexOfAny(['/', '\\']) >= 0 && Path.IsPathRooted(line))
            {
                paths.Add(line.TrimEnd('/', '\\'));
            }
            else
            {
                names.Add(WildcardMatcher.Parse(line.TrimEnd('/', '\\')));
            }
        }
        return e => names.Any(m => m.MatchesFile(e.Name)) || (paths.Count > 0 && paths.Contains(e.Path.ToDisplayString().TrimEnd('/', '\\')));
    }

    private string DisplayNameOf(VfsEntry e) => _virtualNames is not null && _virtualNames.TryGetValue(e, out var n) ? n : e.Name;

    /// <summary>The name a row shows: <see cref="DisplayNameOf"/>, or the file's own name in the branch view.</summary>
    private string ShownNameOf(VfsEntry e) => _virtualPlainNames ? e.Name : DisplayNameOf(e);

    /// <param name="reuseRows">The rows of entries still in <see cref="_entries"/> (the same objects) are kept as they are:
    /// a watched change with the same settings (their texts, colors, columns and icons stay right).</param>
    private void RebuildItems(string? focusName, HashSet<string>? marked, int fallbackIndex = 0, bool reuseRows = false)
    {
        Dictionary<VfsEntry, FileItemViewModel>? previous = null;
        if (reuseRows)
        {
            previous = new Dictionary<VfsEntry, FileItemViewModel>(Items.Count, ReferenceEqualityComparer.Instance);
            foreach (var item in Items)
            {
                if (item.Entry is { } kept)
                {
                    previous.TryAdd(kept, item);
                }
            }
        }
        var showHidden = _settings.ShowHidden;
        var showSystem = _settings.ShowSystem;
        var filter = string.IsNullOrEmpty(Filter) ? null : new QuickMatcher(Filter, QuickMatchMode.Anywhere);
        var hiddenNames = _hiddenNames;
        var typeFilter = TypeFilter is { } mask ? WildcardMatcher.Parse(mask) : null;
        var onlySelected = _onlySelected;
        var tagFilter = TagFilter;
        var tags = Tags;
        var ignored = IgnoreMatcher();
        // sorted first (kept while the entries and the order stay), then filtered: a filter, a tag or a mark does not
        // sort the folder again
        var visible = SortedEntries().Where(e => (showHidden || !e.IsHidden) && (showSystem || !e.IsSystem) && (ignored is null || !ignored(e))
            && (filter is null || filter.IsMatch(ShownNameOf(e))) && (hiddenNames is null || !hiddenNames.Contains(e.Name))
            && (typeFilter is null || e.IsDirectory || typeFilter.MatchesFile(e.Name))
            && (onlySelected is null || onlySelected.Contains(KeyOf(e)))
            && (tagFilter is null || (tags is not null && TagsOfEntry(tags, e).Contains(tagFilter, StringComparer.OrdinalIgnoreCase))));
        var sorted = visible;

        var options = DisplayOptions.From(_settings);
        _tagColorsPending = false;
        var colorize = BuildColorizer();
        var isVirtual = _virtualNames is not null;

        var items = new List<FileItemViewModel>(_entries.Count + 2);
        var macLook = Services.MacLook.On; // Finder's names: no brackets, no separator after folders
        var brackets = _settings.DirectoryBrackets && !macLook;
        var directorySuffix = !_settings.AppendDirectorySeparator || macLook ? string.Empty
            : CurrentPath is { IsLocal: true } && OperatingSystem.IsWindows() ? "\\" : "/";
        // Display > Show parent dir [..] also in root of drive (does nothing there)
        if ((CurrentPath?.Up(out _) is not null && !AtICloudTop) || isVirtual || (_settings.ShowParentInRoot && CurrentPath is not null))
        {
            var parent = FileItemViewModel.CreateParent();
            parent.Brackets = brackets;
            parent.ShowIcon = _settings.IconMode != IconMode.None;
            items.Add(parent);
        }
        if (_readError is not null)
        {
            items.Add(FileItemViewModel.CreateError(_readError));
        }
        var shownFields = ShownFields;
        foreach (var entry in sorted)
        {
            if (previous is not null && previous.Remove(entry, out var row))
            {
                row.IsMarked = marked is not null && marked.Contains(MarkKey(row));
                if (entry.IsDirectory && _directorySizes.TryGetValue(entry.Name, out var rowSize))
                {
                    row.DirectorySize = rowSize;
                }
                items.Add(row);
                continue;
            }
            var vm = new FileItemViewModel(entry, options, colorize(entry), isVirtual ? DisplayNameOf(entry) : null, _virtualPlainNames)
            {
                Brackets = brackets,
                DirectorySuffix = directorySuffix,
                ShowIcon = _settings.IconMode != IconMode.None,
                ExtensionInName = _settings.ExtensionInName || macLook,
                IsDimmed = _settings.DimHiddenFiles && (entry.IsHidden || entry.IsSystem),
                ShowHiddenMark = _settings.HiddenMark && (entry.IsHidden || entry.IsSystem),
            };
            if (marked is not null && marked.Contains(MarkKey(vm)))
            {
                vm.IsMarked = true;
            }
            if (entry.IsDirectory && _directorySizes.TryGetValue(entry.Name, out var size))
            {
                vm.DirectorySize = size;
            }
            vm.Custom = CustomTexts(entry, shownFields);
            items.Add(vm);
        }
        items = Group(KeepOrderWithAddedAtEnd(items));
        Items = items;
        if (CurrentPath?.Scheme == ComputerFileSystemProvider.ComputerScheme)
        {
            // the drive overview: the drives' own icons (Windows), not folder icons
            foreach (var item in items)
            {
                if (item.Entry is { } entry && ComputerFileSystemProvider.LocalRootOf(entry.Path) is { } root
                    && Drives.Concat(_platform.GetShortcutFolders()).Append(DriveItem.TrashEntry)
                        .FirstOrDefault(d => string.Equals(d.RootPath, root, StringComparison.OrdinalIgnoreCase)) is { } drive
                    && Services.Icons.DriveIconConverter.IconFor(drive) is { } icon)
                {
                    item.SystemIcon = icon;
                }
            }
        }
        StartTagColors(items);
        StartColumnLoad();
        StartThumbnailCaptions();
        StartPluginState();
        StartCloudDownloads();

        FileItemViewModel? cursor = null;
        if (focusName is not null)
        {
            cursor = items.FirstOrDefault(i => string.Equals(i.FullName, focusName, StringComparison.Ordinal))
                ?? items.FirstOrDefault(i => string.Equals(i.FullName, focusName, StringComparison.OrdinalIgnoreCase));
        }
        cursor ??= items.Count == 0 ? null : items[Math.Clamp(fallbackIndex, 0, items.Count - 1)];
        CursorItem = cursor;
        if (Services.Icons.IconSettings.UseSystemIcons)
        {
            // the rows around the cursor first: those in view (a folder returned to with the cursor far down waited
            // for the icons above it, one by one where each file has its own: programs, shortcuts, overlay icons)
            _icons.Request(FromCursor(CurrentPath?.Scheme == ComputerFileSystemProvider.ComputerScheme ? items.Where(i => i.SystemIcon is null).ToList() : items, cursor));
        }
        UpdateStatus();
        CursorMoved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The items from a little above the cursor to the end, then the ones before (the order icons are loaded in).</summary>
    internal static IReadOnlyList<T> FromCursor<T>(IReadOnlyList<T> items, T? cursor, int before = 50) where T : class
    {
        var index = -1;
        if (cursor is not null)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i], cursor))
                {
                    index = i;
                    break;
                }
            }
        }
        if (index <= before)
        {
            return items;
        }
        var start = index - before;
        var ordered = new List<T>(items.Count);
        for (var i = start; i < items.Count; i++)
        {
            ordered.Add(items[i]);
        }
        for (var i = 0; i < start; i++)
        {
            ordered.Add(items[i]);
        }
        return ordered;
    }

    private Func<VfsEntry, IBrush?> BuildColorizer()
    {
        var byType = BuildTypeColorizer();
        if (Tags is not { IsEmpty: false } tags)
        {
            return byType;
        }
        // a tag's color label wins over the color of the type (the first tag that has a color)
        var labels = new Dictionary<string, IBrush>(StringComparer.OrdinalIgnoreCase);
        foreach (var tag in _settings.Tags)
        {
            if (Color.TryParse(tag.Color, out var color))
            {
                labels.TryAdd(tag.Name, new ImmutableSolidColorBrush(color));
            }
        }
        _tagLabels = labels;
        _tagTypeColorizer = byType;
        if (tags.Source is not null)
        {
            // the files keep their tags (Finder's, KDE's): one system call each, so they are read in the background
            // after the rows are shown (StartTagColors); a tag read before colors the row at once
            _tagColorsPending = true;
            return entry => (CachedTagsOf(tags, entry) ?? LastTagsOf(entry)) is { } known && TagBrush(known, labels) is { } brush ? brush : byType(entry);
        }
        return entry => TagBrush(TagsOfEntry(tags, entry), labels) ?? byType(entry);
    }

    /// <summary>The brush of the first tag that has a color: the label's, else Finder's color of a Finder tag.</summary>
    private static IBrush? TagBrush(IReadOnlyList<string> tags, Dictionary<string, IBrush> labels)
    {
        foreach (var tag in tags)
        {
            if (labels.TryGetValue(tag, out var brush))
            {
                return brush;
            }
            // a Finder tag the program has no tag of: Finder's color
            if (NextCommander.Vfs.Local.FinderTags.SeenColors.TryGetValue(tag, out var finder) && finder is > 0 and < 8
                && Color.TryParse(Core.Tags.FinderTagList.Colors[finder], out var finderColor))
            {
                return new ImmutableSolidColorBrush(finderColor);
            }
        }
        return null;
    }

    private Func<VfsEntry, IBrush?> BuildTypeColorizer()
    {
        if (!_settings.ColorsEnabled || _settings.ColorRules.Count == 0)
        {
            return _ => null;
        }
        var dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        var rules = new ColorRuleSet(_settings.ColorRules);
        var brushes = new IBrush?[_settings.ColorRules.Count];
        for (var i = 0; i < brushes.Length; i++)
        {
            var rule = _settings.ColorRules[i];
            brushes[i] = Color.TryParse(dark ? rule.DarkColor : rule.LightColor, out var color) ? new ImmutableSolidColorBrush(color) : null;
        }
        var now = DateTime.Now;
        return entry => rules.Match(entry, now) is var index and >= 0 ? brushes[index] : null;
    }

    /// <summary>Name comparer of a sort method (Configuration > Display > Sort method).</summary>
    public static IComparer<string> NameComparer(SortMethod method) => method switch
    {
        SortMethod.Alphabetical => SpanStringComparer.Culture(CultureInfo.CurrentCulture),
        SortMethod.Ordinal => SpanStringComparer.OrdinalIgnoreCase,
        _ => NaturalStringComparer.Instance,
    };

    /// <summary>
    /// Two file names: the part before the extension first, then the extension, then the whole name. A leading dot
    /// (".gitignore") is no extension.
    /// </summary>
    public static int CompareFileNames(IComparer<string> comparer, string a, string b)
    {
        var dotA = a.LastIndexOf('.');
        var dotB = b.LastIndexOf('.');
        if (comparer is ISpanComparer spans)
        {
            // the parts compared in place: sorting a big folder made millions of strings (a split per comparison)
            var c = spans.Compare(dotA > 0 ? a.AsSpan(0, dotA) : a, dotB > 0 ? b.AsSpan(0, dotB) : b);
            if (c == 0)
            {
                c = spans.Compare(dotA > 0 ? a.AsSpan(dotA + 1) : default, dotB > 0 ? b.AsSpan(dotB + 1) : default);
            }
            return c != 0 ? c : spans.Compare(a, b);
        }
        var stem = comparer.Compare(dotA > 0 ? a[..dotA] : a, dotB > 0 ? b[..dotB] : b);
        if (stem == 0)
        {
            stem = comparer.Compare(dotA > 0 ? a[(dotA + 1)..] : string.Empty, dotB > 0 ? b[(dotB + 1)..] : string.Empty);
        }
        return stem != 0 ? stem : comparer.Compare(a, b);
    }

    /// <summary>A file's extension as <see cref="VfsEntry.Extension"/> gives it, without making a string.</summary>
    private static ReadOnlySpan<char> ExtensionOf(VfsEntry entry)
    {
        if (entry.IsDirectory)
        {
            return default;
        }
        var name = entry.Name;
        var dot = name.LastIndexOf('.');
        return dot <= 0 || dot == name.Length - 1 ? default : name.AsSpan(dot + 1);
    }

    /// <summary>What the kept order was sorted for (null: nothing kept).</summary>
    private (List<VfsEntry> Entries, SortColumn Column, bool Descending, SortMethod Method, bool DirectoriesByName,
        Dictionary<VfsEntry, string>? Names, VfsPath? Path)? _sortedFor;

    private List<VfsEntry> _sorted = [];

    /// <summary>
    /// <see cref="_entries"/> in the panel's order, sorted again only when the entries or the order changed. Not kept
    /// for a custom column: its values arrive later and are not part of the key.
    /// </summary>
    private List<VfsEntry> SortedEntries()
    {
        if (_panelSettings.SortField is not null)
        {
            _sortedFor = null;
            return [.. Sort(_entries)];
        }
        var key = (_entries, _panelSettings.SortColumn, _panelSettings.SortDescending, _settings.SortMethod,
            _settings.SortDirectoriesByNameOnly, _virtualNames: _virtualPlainNames ? null : _virtualNames, CurrentPath);
        if (_sortedFor is { } kept && ReferenceEquals(kept.Entries, key._entries) && kept.Column == key.SortColumn
            && kept.Descending == key.SortDescending && kept.Method == key.SortMethod && kept.DirectoriesByName == key.SortDirectoriesByNameOnly
            && ReferenceEquals(kept.Names, key._virtualNames) && kept.Path == key.CurrentPath)
        {
            return _sorted;
        }
        _sorted = [.. Sort(_entries)];
        _sortedFor = key;
        return _sorted;
    }

    private IEnumerable<VfsEntry> Sort(IEnumerable<VfsEntry> entries)
    {
        var desc = _panelSettings.SortDescending;
        var col = _panelSettings.SortColumn;
        IComparer<string> natural = NameComparer(_settings.SortMethod);
        var names = _virtualPlainNames ? null : _virtualNames;

        int ByName(VfsEntry a, VfsEntry b) => names is null
            ? natural.Compare(a.Name, b.Name)
            : natural.Compare(names.GetValueOrDefault(a, a.Name), names.GetValueOrDefault(b, b.Name));

        // files: the name without its extension first, then the extension ("deneme1.txt" before "deneme1 - Copy.txt",
        // as Explorer and Total Commander sort; user's report, 23 November 2026)
        int FileByName(VfsEntry a, VfsEntry b) => names is null
            ? CompareFileNames(natural, a.Name, b.Name)
            : CompareFileNames(natural, names.GetValueOrDefault(a, a.Name), names.GetValueOrDefault(b, b.Name));

        // Primary key only; ties are always broken by ascending name.
        Comparison<VfsEntry> filePrimary = col switch
        {
            SortColumn.Extension => natural is ISpanComparer spans
                ? (a, b) => spans.Compare(ExtensionOf(a), ExtensionOf(b))
                : (a, b) => natural.Compare(a.Extension, b.Extension),
            SortColumn.Size => (a, b) => a.Size.CompareTo(b.Size),
            SortColumn.Date => (a, b) => a.LastWriteTime.CompareTo(b.LastWriteTime),
            SortColumn.Attributes => (a, b) => a.Attributes.CompareTo(b.Attributes),
            _ => FileByName,
        };
        // Directories have no size/extension: they sort by date when sorting by date, otherwise by name.
        // With "sort directories always by name" they keep name order when sorting by date.
        var byNameOnly = _settings.SortDirectoriesByNameOnly;
        Comparison<VfsEntry> dirPrimary = col == SortColumn.Date && !byNameOnly
            ? (a, b) => a.LastWriteTime.CompareTo(b.LastWriteTime)
            : ByName;
        var dirDesc = desc && (col == SortColumn.Name || (col == SortColumn.Date && !byNameOnly));
        if (col == SortColumn.Size && !byNameOnly && _directorySizes.Count > 0)
        {
            // the folder sizes known (Space, shown folder sizes): by them; a folder without one counts as smaller than
            // any, and folders without one keep their name order
            var sizes = _directorySizes;
            dirPrimary = (a, b) => sizes.GetValueOrDefault(a.Name, -1).CompareTo(sizes.GetValueOrDefault(b.Name, -1));
            dirDesc = desc;
        }

        static Comparison<VfsEntry> Build(Comparison<VfsEntry> primary, bool descending, Comparison<VfsEntry> tie) => (a, b) =>
        {
            var c = primary(a, b);
            if (descending)
            {
                c = -c;
            }
            return c != 0 ? c : tie(a, b);
        };

        if (_panelSettings.SortField is { } field && ColumnValues is { } values)
        {
            // Custom column: values not computed yet go last (the list is re-sorted when they arrive).
            filePrimary = (a, b) =>
            {
                var hasA = values.TryGet(a, field, out var va) && va is not null;
                var hasB = values.TryGet(b, field, out var vb) && vb is not null;
                if (!hasA || !hasB)
                {
                    return hasA == hasB ? 0 : hasA ? -1 : 1;
                }
                return va is IComparable ca && va.GetType() == vb!.GetType()
                    ? ca.CompareTo(vb)
                    : natural.Compare(Convert.ToString(va, CultureInfo.CurrentCulture), Convert.ToString(vb, CultureInfo.CurrentCulture));
            };
            dirPrimary = ByName;
            dirDesc = false;
        }

        var dirs = new List<VfsEntry>();
        var files = new List<VfsEntry>();
        foreach (var e in entries)
        {
            (e.IsDirectory ? dirs : files).Add(e);
        }
        // the drive overview keeps its own order (drive letters, external disks, phones, the trash) unless sorted by another column
        var driveOverview = CurrentPath?.Scheme == ComputerFileSystemProvider.ComputerScheme && col == SortColumn.Name;
        if ((col == SortColumn.Unsorted || driveOverview) && _panelSettings.SortField is null)
        {
            // Listing order, folders first; "reversed" reverses it.
            if (desc)
            {
                dirs.Reverse();
                files.Reverse();
            }
            return dirs.Concat(files);
        }
        dirs.Sort(Build(dirPrimary, dirDesc, ByName));
        files.Sort(Build(filePrimary, desc, FileByName));
        return dirs.Concat(files);
    }

    // ---------------------------------------------------------------- quick search

    /// <summary>Moves the cursor to the next row matching <paramref name="text"/>. Returns false when nothing matches.</summary>
    /// <param name="direction">1 = forward, -1 = backward.</param>
    /// <param name="includeCurrent">Typing: the current row may match; Up/Down: start at the neighbour.</param>
    public bool QuickSearch(string text, int direction = 1, bool includeCurrent = true)
    {
        if (Items.Count == 0 || text.Length == 0)
        {
            return false;
        }
        var matcher = new QuickMatcher(text, _settings.QuickSearchMode);
        var names = Items.Select(i => i.IsParent ? string.Empty : i.FullName).ToList();
        var current = CursorItem is null ? 0 : IndexOf(CursorItem);
        var index = matcher.FindNext(names, includeCurrent ? current : current + direction, direction);
        if (index < 0)
        {
            return false;
        }
        MoveCursorTo(index);
        return true;
    }

    // ---------------------------------------------------------------- cursor & marks

    public int IndexOf(FileItemViewModel item)
    {
        var items = Items;
        for (var i = 0; i < items.Count; i++)
        {
            if (ReferenceEquals(items[i], item))
            {
                return i;
            }
        }
        return -1;
    }

    public void MoveCursorBy(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }
        var index = CursorItem is null ? 0 : IndexOf(CursorItem);
        CursorItem = Items[Math.Clamp(index + delta, 0, Items.Count - 1)];
        CursorMoved?.Invoke(this, EventArgs.Empty);
    }

    public void MoveCursorTo(int index)
    {
        if (Items.Count == 0)
        {
            return;
        }
        CursorItem = Items[Math.Clamp(index, 0, Items.Count - 1)];
        CursorMoved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What the plugin of this folder can do with the entry under the cursor (start a container ...); empty when nothing.</summary>
    public IReadOnlyList<NextCommander.Core.Plugins.PluginAction> PluginActionsForCursor() =>
        [.. PluginActionGroupsForCursor().SelectMany(g => g.Actions)];

    /// <summary>
    /// The same by where they come from: the entry's own actions (named after the entry), then each plugin's actions for
    /// the folder (named after the plugin); the menus put a group of many into a submenu.
    /// </summary>
    public IReadOnlyList<Services.PluginActionGroup> PluginActionGroupsForCursor()
    {
        var result = new List<Services.PluginActionGroup>();
        try
        {
            if (CursorItem is { IsParent: false, IsError: false, Entry: { } entry }
                && _registry.Providers.FirstOrDefault(p => p.CanHandle(entry.Path)) is NextCommander.Core.Plugins.IPluginEntryActions actions
                && actions.ActionsFor(entry) is { Count: > 0 } own)
            {
                result.Add(new Services.PluginActionGroup(entry.Name, own));
            }
            // the plugins' actions for this folder and the selection (Git: stage, commit ...)
            if (CurrentPath is { } folder && FolderActions is { } folderActions)
            {
                result.AddRange(folderActions(folder, GetSelectedEntries()));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            // a plugin that cannot tell adds nothing
        }
        return result;
    }

    /// <summary>The plugins' actions for a folder and the selected entries (set by the main window's view model).</summary>
    public Func<VfsPath, IReadOnlyList<VfsEntry>, IReadOnlyList<Services.PluginActionGroup>>? FolderActions { get; init; }

    /// <summary>Runs a plugin's action; its message (or error) is shown, and the folder is read again.</summary>
    public async Task RunPluginActionAsync(NextCommander.Core.Plugins.PluginAction action)
    {
        string? message;
        try
        {
            message = await action.RunAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            message = ex.Message;
        }
        if (!string.IsNullOrWhiteSpace(message))
        {
            ErrorOccurred?.Invoke(this, message);
        }
        await RefreshAsync();
    }

    public static bool CanMark(FileItemViewModel? item) => item is { IsParent: false, IsError: false, IsGroupHeader: false };

    public void ToggleMark(FileItemViewModel? item)
    {
        if (item is { IsGroupHeader: true } header)
        {
            // a group's header marks (or unmarks) its files
            if (header.IsCollapsed)
            {
                if (header.GroupKey is { } key && _foldedGroupMembers.TryGetValue(key, out var names))
                {
                    if (names.Any(n => !_marksInFoldedGroups.Contains(n)))
                    {
                        _marksInFoldedGroups.UnionWith(names);
                    }
                    else
                    {
                        _marksInFoldedGroups.ExceptWith(names);
                    }
                }
            }
            else
            {
                var members = GroupItems(header);
                var mark = members.Any(m => !m.IsMarked);
                foreach (var member in members)
                {
                    member.IsMarked = mark;
                }
            }
            _workedHere = true;
        }
        else if (CanMark(item))
        {
            item!.IsMarked = !item.IsMarked;
            _workedHere = true;
        }
        UpdateStatus();
    }

    public void SetMark(FileItemViewModel item, bool mark)
    {
        if (CanMark(item))
        {
            item.IsMarked = mark;
            _workedHere = true;
        }
    }

    /// <summary>Call after changing <see cref="FileItemViewModel.IsMarked"/> directly.</summary>
    public void NotifyMarksChanged() => UpdateStatus();

    /// <summary>
    /// Shift+End / Shift+Home (also with Ctrl): inverts the marks of the files from the cursor to the end or the start of
    /// the list, the cursor's own included (unmarked ones become marked, marked ones unmarked), and moves the cursor there. Headers, "..", errors and the files of folded groups are left.
    /// </summary>
    public void MarkToEdge(bool toEnd)
    {
        if (Items.Count == 0)
        {
            return;
        }
        var from = CursorItem is null ? 0 : Math.Max(0, IndexOf(CursorItem));
        var items = Items;
        var (start, stop) = toEnd ? (from, items.Count - 1) : (0, from);
        for (var i = start; i <= stop; i++)
        {
            SetMark(items[i], !items[i].IsMarked);
        }
        UpdateStatus();
        MoveCursorTo(toEnd ? int.MaxValue : 0);
    }

    /// <summary>
    /// Shift+PageUp / Shift+PageDown: like Shift+Up / Shift+Down over a page: inverts the marks of the files the cursor
    /// leaves (the cursor's own included, the one it lands on not) and moves the cursor by <paramref name="delta"/>.
    /// </summary>
    public void MarkByPage(int delta)
    {
        if (Items.Count == 0)
        {
            return;
        }
        var from = CursorItem is null ? 0 : Math.Max(0, IndexOf(CursorItem));
        var target = Math.Clamp(from + delta, 0, Items.Count - 1);
        var (start, stop) = target == from ? (from, from) : target > from ? (from, target - 1) : (target + 1, from);
        for (var i = start; i <= stop; i++)
        {
            SetMark(Items[i], !Items[i].IsMarked);
        }
        UpdateStatus();
        MoveCursorTo(target);
    }

    /// <summary>Insert / Space: toggle mark on the cursor and move down. Space also sizes directories.</summary>
    public void ToggleMarkAndAdvance(bool calculateDirectorySize)
    {
        var item = CursorItem;
        if (item is null)
        {
            return;
        }
        ToggleMark(item);
        if (calculateDirectorySize && item.IsMarked && item.Entry is { IsDirectory: true, IsLink: false })
        {
            _ = CalculateDirectorySizeAsync(item, CancellationToken.None);
        }
        MoveCursorBy(1);
    }

    /// <summary>
    /// Select all / unselect all. Selecting takes the folders too only with "Also select directories" (Configuration >
    /// Operation); unselecting clears everything.
    /// </summary>
    public void MarkAll(bool mark)
    {
        foreach (var item in Items)
        {
            if (!mark || !item.IsDirectory || _settings.PatternSelectsFolders)
            {
                SetMark(item, mark);
            }
        }
        UpdateStatus();
    }

    /// <summary>Num*: inverts the selection of the files, and of the folders with "Also select directories".</summary>
    public void InvertMarks()
    {
        foreach (var item in Items)
        {
            if (CanMark(item) && (!item.IsDirectory || _settings.PatternSelectsFolders))
            {
                item.IsMarked = !item.IsMarked;
            }
        }
        UpdateStatus();
    }

    /// <summary>
    /// Num+ / Num-. Besides normal masks supports "corresponding files": <c>*.jpg&gt;*.raw</c> selects the
    /// .jpg files that have a .raw file with the same base name.
    /// </summary>
    public void MarkByPattern(string mask, bool mark)
    {
        var gt = mask.IndexOf('>', StringComparison.Ordinal);
        if (gt > 0)
        {
            var left = WildcardMatcher.Parse(mask[..gt]);
            var counterpartMask = mask[(gt + 1)..].Trim();
            var names = _entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Items)
            {
                if (CanMark(item) && !item.IsDirectory && item.Entry is { } e && left.MatchesFile(e.Name)
                    && names.Contains(RenameMask.Apply(e.Name, counterpartMask)))
                {
                    item.IsMarked = mark;
                }
            }
            UpdateStatus();
            return;
        }

        var matcher = WildcardMatcher.Parse(mask);
        foreach (var item in Items)
        {
            if (!CanMark(item) || item.Entry is not { } entry)
            {
                continue;
            }
            var matches = item.IsDirectory
                ? matcher.SelectsDirectory(entry.Name) || (_settings.PatternSelectsFolders && matcher.MatchesFile(entry.Name))
                : matcher.MatchesFile(entry.Name);
            if (matches)
            {
                item.IsMarked = mark;
            }
        }
        UpdateStatus();
    }

    /// <summary>Marked entries, or the entry under the cursor when nothing is marked.</summary>
    /// <summary>The operating system services (the system context menu of the file list).</summary>
    public IPlatformService Platform => _platform;

    public IReadOnlyList<VfsEntry> GetSelectedEntries()
    {
        var marked = Items.Where(i => i.IsMarked && i.Entry is not null).Select(i => i.Entry!).ToList();
        if (marked.Count > 0)
        {
            return marked;
        }
        return CursorItem?.Entry is { } e ? [e] : [];
    }

    public void UnmarkEntries(IEnumerable<VfsEntry> entries)
    {
        var paths = entries.Select(e => e.Path).ToHashSet();
        foreach (var item in Items)
        {
            if (item.IsMarked && item.Entry is { } e && paths.Contains(e.Path))
            {
                item.IsMarked = false;
            }
        }
        UpdateStatus();
    }

    public IReadOnlyList<string> MarkedFullNames() => Items.Where(i => i.IsMarked).Select(i => i.FullName).ToList();

    /// <summary>Remembers the current selection (nc_SaveSelection).</summary>
    public void SaveSelection() => _savedSelection = MarkedNames();

    /// <summary>Restores the remembered selection (nc_RestoreSelection).</summary>
    public void RestoreSelection()
    {
        if (_savedSelection is not null)
        {
            ApplySelection(_savedSelection);
        }
    }

    /// <summary>Marks exactly the given names (file names or full paths).</summary>
    public void ApplySelection(IEnumerable<string> names)
    {
        var set = names.Select(n => Path.GetFileName(n.TrimEnd('/', '\\'))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in Items)
        {
            SetMark(item, item.Entry is { } e && set.Contains(e.Name));
        }
        UpdateStatus();
    }

    // ---------------------------------------------------------------- directory sizes

    public async Task CalculateAllDirectorySizesAsync()
    {
        foreach (var item in Items.Where(i => i.Entry is { IsDirectory: true, IsLink: false }).ToList())
        {
            await CalculateDirectorySizeAsync(item, CancellationToken.None);
        }
    }

    private static readonly Lazy<NextCommander.Core.Search.EverythingIndex> s_everything = new(() => new NextCommander.Core.Search.EverythingIndex());

    /// <param name="updateStatus">False when the caller counts the footer again itself (many folders in a row).</param>
    public async Task CalculateDirectorySizeAsync(FileItemViewModel item, CancellationToken cancellationToken, bool updateStatus = true)
    {
        if (item.Entry is not { IsDirectory: true } entry)
        {
            return;
        }
        var provider = _registry.Resolve(entry.Path);
        long total = 0;
        try
        {
            // the own index walks the folder's whole subtree: on a worker thread (a drive root held the window)
            if (entry.Path.IsLocal && _settings.FolderSizeFromEverything && NextCommander.Core.Search.FileIndexes.Local is { } index
                && await Task.Run(() => index.FolderSize(entry.Path.Path), cancellationToken) is { } own)
            {
                total = own; // the application's own index: instant
            }
            else if (entry.Path.IsLocal && _settings.FolderSizeFromEverything && OperatingSystem.IsWindows()
                && await s_everything.Value.FolderSizeAsync(entry.Path.Path, cancellationToken) is { } indexed)
            {
                total = indexed;
            }
            else if (entry.Path.IsLocal)
            {
                total = await Task.Run(() =>
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = true,
                        IgnoreInaccessible = true,
                        AttributesToSkip = FileAttributes.ReparsePoint,
                    };
                    long sum = 0;
                    foreach (var file in new DirectoryInfo(entry.Path.Path).EnumerateFiles("*", options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        sum += file.Length;
                    }
                    return sum;
                }, cancellationToken);
            }
            else
            {
                total = await SumAsync(provider, entry.Path, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Information(ex, "Size calculation failed for {Path}", entry.Path);
        }
        item.DirectorySize = total;
        _directorySizes[entry.Name] = total;
        if (updateStatus)
        {
            UpdateStatus();
        }
    }

    private static async Task<long> SumAsync(IFileSystemProvider provider, VfsPath dir, CancellationToken ct)
    {
        long sum = 0;
        foreach (var e in await provider.ListListableAsync(dir, ct))
        {
            sum += e.IsDirectory ? (e.IsLink ? 0 : await SumAsync(provider, e.Path, ct)) : e.Size;
        }
        return sum;
    }

    // ---------------------------------------------------------------- status

    /// <summary>Marks exactly the items with these names (the assistant's preview); the cursor goes to the first one.</summary>
    public void MarkNames(IReadOnlyCollection<string> names)
    {
        var set = names.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var first = -1;
        for (var i = 0; i < Items.Count; i++)
        {
            var item = Items[i];
            item.IsMarked = item.Entry is not null && set.Contains(item.FullName);
            if (item.IsMarked && first < 0)
            {
                first = i;
            }
        }
        if (first >= 0)
        {
            MoveCursorTo(first);
        }
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_readError is not null)
        {
            StatusText = "Read error: " + _readError;
            return;
        }
        long totalBytes = 0, markedBytes = 0;
        int totalFiles = 0, markedFiles = 0, totalDirs = 0, markedDirs = 0;
        foreach (var item in Items)
        {
            if (!CanMark(item))
            {
                continue;
            }
            var size = Math.Max(0, item.SizeValue);
            totalBytes += size;
            if (item.IsDirectory)
            {
                totalDirs++;
                if (item.IsMarked)
                {
                    markedDirs++;
                    markedBytes += size;
                }
            }
            else
            {
                totalFiles++;
                if (item.IsMarked)
                {
                    markedFiles++;
                    markedBytes += size;
                }
            }
        }
        string text;
        if (Services.MacLook.On)
        {
            // Finder: "14 items", "3 of 14 selected, 2.4 MB"
            var all = totalFiles + totalDirs;
            var marks = markedFiles + markedDirs;
            text = marks == 0
                ? string.Format(CultureInfo.CurrentCulture, all == 1 ? "{0} item" : "{0} items", all)
                : string.Format(CultureInfo.CurrentCulture, "{0} of {1} selected, {2}", marks, all, FooterSize(markedBytes));
        }
        else
        {
            text = string.Format(CultureInfo.CurrentCulture, "{0} / {1} — {2} / {3} files",
                FooterSize(markedBytes), FooterSize(totalBytes), markedFiles, totalFiles);
        }
        if (_settings.ShowFolderCount && !Services.MacLook.On)
        {
            text += string.Format(CultureInfo.CurrentCulture, ", {0} / {1} folders", markedDirs, totalDirs);
        }
        if (!string.IsNullOrEmpty(Filter))
        {
            text = $"[Filter: {Filter}]  " + text;
        }
        if (VirtualTitle is { } title)
        {
            text = $"[{title}]  " + text;
        }
        StatusText = text;
    }

    /// <summary>Size in the status and free space lines (Data formats > header/footer: bytes, kbytes or dynamic).</summary>
    public string FooterSize(long bytes)
    {
        var culture = DisplayOptions.FormattingCulture(_settings);
        return _settings.FooterSizeUnit switch
        {
            FooterSizeUnit.Bytes => bytes.ToString("N0", culture) + " B",
            FooterSizeUnit.Dynamic => SizeFormatter.Human(bytes, _settings.DecimalSizeUnits),
            _ => (bytes / 1024).ToString("N0", culture) + " k",
        };
    }

    /// <summary>
    /// Label and space of the drive of a path instead of the real drive's (the documentation screenshots, which must not
    /// show the machine's disks); null = the real drive.
    /// </summary>
    internal static Func<string, (string Label, long Free, long Total)?>? DriveSpaceOverride { get; set; }

    private void UpdateFreeSpace()
    {
        if (CurrentPath is { IsLocal: false } remote && remote.LocalAnchor is null && SpaceProviderOf(remote) is { } spaces)
        {
            _ = ShowVolumeSpaceAsync(spaces, remote); // a phone's storage ...: asked on a worker thread
            return;
        }
        if (CurrentPath?.LocalAnchor is not { } path)
        {
            FreeSpaceText = string.Empty;
            SetSpace(0, 0);
            return;
        }
        if (DriveSpaceOverride?.Invoke(path.Path) is { } fixedSpace)
        {
            FreeSpaceText = string.Format(CultureInfo.CurrentCulture, "[{0}] {1} of {2} free", fixedSpace.Label, FooterSize(fixedSpace.Free), FooterSize(fixedSpace.Total));
            SetSpace(fixedSpace.Free, fixedSpace.Total);
            return;
        }
        _ = ShowDriveSpaceAsync(CurrentPath!, path.Path);
    }

    /// <summary>
    /// The footer's label and free space of a local drive, read on a worker thread, each value once: it was five volume
    /// calls on the UI thread after every listing (a network drive or a sleeping disk held the window).
    /// </summary>
    private async Task ShowDriveSpaceAsync(VfsPath shown, string localPath)
    {
        var space = await Task.Run<(string Label, long Free, long Total)?>(() =>
        {
            try
            {
                var root = OperatingSystem.IsWindows() ? Path.GetPathRoot(localPath)! : localPath;
                var drive = new DriveInfo(root);
                string label;
                try
                {
                    label = string.IsNullOrEmpty(drive.VolumeLabel) ? "_none_" : drive.VolumeLabel;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
                {
                    label = "_none_";
                }
                return (label, drive.AvailableFreeSpace, drive.TotalSize);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                return null;
            }
        });
        if (CurrentPath != shown)
        {
            return; // navigated meanwhile
        }
        // "[label] 413.214.872 k / 998.987.772 k free" (k = 1024 bytes)
        FreeSpaceText = space is { } s
            ? string.Format(CultureInfo.CurrentCulture, "[{0}] {1} of {2} free", s.Label, FooterSize(s.Free), FooterSize(s.Total))
            : string.Empty;
        SetSpace(space?.Free ?? 0, space?.Total ?? 0);
    }

    private IVolumeSpaceProvider? SpaceProviderOf(VfsPath path)
    {
        try
        {
            return _registry.Resolve(path) as IVolumeSpaceProvider;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>The footer's free space of a volume that is not a local drive ("[Internal storage] 12 G of 128 G free").</summary>
    private async Task ShowVolumeSpaceAsync(IVolumeSpaceProvider spaces, VfsPath path)
    {
        VolumeSpace? space;
        try
        {
            space = await spaces.GetSpaceAsync(path, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            space = null;
        }
        if (CurrentPath != path)
        {
            return; // navigated meanwhile
        }
        FreeSpaceText = space is null ? string.Empty
            : string.Format(CultureInfo.CurrentCulture, "[{0}] {1} of {2} free", string.IsNullOrEmpty(space.Label) ? "_none_" : space.Label,
                FooterSize(space.Free), FooterSize(space.Total));
        SetSpace(space?.Free ?? 0, space?.Total ?? 0);
    }

    private void SyncDriveSelection()
    {
        if (CurrentPath?.Scheme == ComputerFileSystemProvider.ComputerScheme)
        {
            SelectedDrive = DriveItem.ComputerEntry;
            return;
        }
        if (CurrentPath?.Scheme == NetworkFileSystemProvider.NetworkScheme)
        {
            SelectedDrive = DriveItem.NetworkEntry;
            return;
        }
        if (CurrentPath?.Scheme == NextCommander.Platform.Trash.TrashFileSystemProvider.TrashScheme)
        {
            SelectedDrive = DriveItem.TrashEntry;
            return;
        }
        if (CurrentPath?.Scheme == MtpFileSystemProvider.MtpScheme)
        {
            var device = MtpFileSystemProvider.DeviceRoot(CurrentPath.Authority).ToString();
            SelectedDrive = Drives.FirstOrDefault(d => string.Equals(d.RootPath, device, StringComparison.OrdinalIgnoreCase));
            return;
        }
        if (CurrentPath?.LocalAnchor is not { } path || Drives.Count == 0)
        {
            return;
        }
        // a whole name after the root, with or without its closing separator (a drive's own root folder too)
        var best = Drives
            .Where(d => d.RootPath.Length > 0 && !d.RootPath.Contains("://", StringComparison.Ordinal) && IsUnder(path.Path, d.RootPath)) // an unmounted partition has no folder yet
            .OrderByDescending(d => d.RootPath.Length)
            .FirstOrDefault();
        SelectedDrive = best;
    }

    private void ResetWatcher(IFileSystemProvider provider, VfsPath path)
    {
        _watcher?.Dispose();
        _watchedNames = new HashSet<string>(StringComparer.Ordinal);
        _watcher = !WantsWatching(path) ? null
            : provider is INamedChangesWatch named && path.IsLocal
                ? named.WatchNames(path, names => Dispatcher.UIThread.Post(() => OnWatchedChange(names)))
                : provider.Watch(path, () => Dispatcher.UIThread.Post(() => OnWatchedChange(null)));
    }

    /// <summary>Whether the program is in the background (another application has the focus).</summary>
    public static bool InBackground { get; set; }

    /// <summary>A change came while refreshing in the background was off: refresh when the program gets the focus.</summary>
    public bool RefreshPending { get; private set; }

    /// <summary>The names a watcher told since the last refresh from it; null: the whole folder is read again.</summary>
    private HashSet<string>? _watchedNames = new(StringComparer.Ordinal);

    private void OnWatchedChange(IReadOnlyCollection<string>? names)
    {
        if (names is null || _watchedNames is null)
        {
            _watchedNames = null;
        }
        else
        {
            _watchedNames.UnionWith(names);
        }
        ForgetChangedFolderSize();
        if (InBackground && _settings.NoRefreshInBackground)
        {
            RefreshPending = true;
            return;
        }
        if (_watchRefreshing)
        {
            _watchAgain = true; // one more after the running one: a busy folder must not stack listings
            return;
        }
        _ = RefreshFromWatchAsync();
    }

    private bool _watchRefreshing;
    private bool _watchAgain;

    private async Task RefreshFromWatchAsync()
    {
        _watchRefreshing = true;
        try
        {
            do
            {
                _watchAgain = false;
                _changeRefresh = _settings.AddedFilesAtEnd;
                var names = _watchedNames;
                _watchedNames = new HashSet<string>(StringComparer.Ordinal);
                if (names is { Count: > 0 } && await PatchFromWatchAsync(names))
                {
                    continue;
                }
                _watchRefresh = true; // (in the network: the scan's new machines, not a new scan)
                await RefreshAsync();
            }
            while (_watchAgain && !(InBackground && _settings.NoRefreshInBackground));
            if (_watchAgain)
            {
                RefreshPending = true;
            }
        }
        finally
        {
            _watchRefreshing = false;
        }
    }

    /// <summary>
    /// A watched change of known names: only those entries are looked at and put into the list (100,000 files: the whole
    /// folder was listed again for one new file, 0.77 s; 20 December 2026). False: the folder must be read again.
    /// </summary>
    internal async Task<bool> PatchFromWatchAsync(IReadOnlyCollection<string> names)
    {
        var path = CurrentPath;
        if (path is not { IsLocal: true } || IsVirtual || _readError is not null || _entries.Count == 0 || AtICloudTop)
        {
            return false;
        }
        // the names of the listing by a loose key: a watcher may spell a name in another case or Unicode form than the
        // listing (APFS, NTFS), and the entry's own spelling is the one to keep
        var loose = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        var listed = new Dictionary<string, VfsEntry>(_entries.Count, loose);
        foreach (var entry in _entries)
        {
            listed.TryAdd(entry.Name.Normalize(), entry);
        }
        var provider = _registry.Resolve(path);
        var found = new Dictionary<string, VfsEntry?>(loose);
        try
        {
            foreach (var name in names)
            {
                var key = name.Normalize();
                var real = listed.TryGetValue(key, out var known) ? known.Name : name;
                found[key] = await provider.GetEntryAsync(path.Combine(real), CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
        if (CurrentPath != path || IsVirtual || _readError is not null)
        {
            return true; // navigated meanwhile
        }
        var cursorName = CursorItem?.FullName;
        var marked = MarkedNames();
        var cursorIndex = CursorItem is null ? 0 : IndexOf(CursorItem);
        var fresh = new List<VfsEntry>(_entries.Count + found.Count);
        var changed = false;
        foreach (var entry in _entries)
        {
            var key = entry.Name.Normalize();
            if (!found.TryGetValue(key, out var now))
            {
                fresh.Add(entry);
                continue;
            }
            found.Remove(key);
            if (now is null)
            {
                changed = true; // deleted or renamed away
            }
            else if (now == entry)
            {
                fresh.Add(entry);
            }
            else
            {
                fresh.Add(now);
                changed = true;
            }
        }
        foreach (var added in found.Values)
        {
            if (added is not null)
            {
                fresh.Add(added);
                changed = true;
            }
        }
        if (changed)
        {
            _entries = fresh;
            RebuildItems(cursorName, marked, cursorIndex, reuseRows: true);
            StartFolderSizes();
            StartFolderNote();
        }
        else
        {
            _changeRefresh = false;
        }
        UpdateFreeSpace();
        return true;
    }

    /// <summary>The next rebuild comes from a change in the folder: new files go to the end (Configuration > Refresh).</summary>
    private bool _changeRefresh;

    /// <summary>The next refresh comes from a watched change, not from the user (Ctrl+R in the network scans again).</summary>
    private bool _watchRefresh;

    /// <summary>Files added at the end since the list was last sorted, in the order they came.</summary>
    private readonly List<string> _addedAtEnd = [];

    /// <summary>Keeps the order shown and puts the files that appeared at the end (until the next sort or refresh).</summary>
    private List<FileItemViewModel> KeepOrderWithAddedAtEnd(List<FileItemViewModel> sorted)
    {
        var fromChange = _changeRefresh;
        _changeRefresh = false;
        if (!fromChange || Items.Count == 0)
        {
            _addedAtEnd.Clear();
            return sorted;
        }
        // a set beside the list (which keeps the order): List.Contains in these loops was O(n * m)
        var added = _addedAtEnd.ToHashSet(StringComparer.Ordinal);
        var before = Items.Where(i => !i.IsParent && !added.Contains(i.FullName)).Select(i => i.FullName).ToHashSet(StringComparer.Ordinal);
        foreach (var item in sorted.Where(i => !i.IsParent && !before.Contains(i.FullName) && !added.Contains(i.FullName)))
        {
            added.Add(item.FullName);
            _addedAtEnd.Add(item.FullName);
        }
        var byName = sorted.Where(i => !i.IsParent).ToDictionary(i => i.FullName, StringComparer.Ordinal);
        var tail = _addedAtEnd.Where(byName.ContainsKey).Select(n => byName[n]).ToList();
        var tailSet = tail.ToHashSet();
        return [.. sorted.Where(i => !tailSet.Contains(i)), .. tail];
    }

    /// <summary>Configuration > Refresh: automatic refresh on, not excluded by drive type or folder mask.</summary>
    private bool WantsWatching(VfsPath path)
    {
        if (path.Scheme == NextCommander.Platform.NetworkFileSystemProvider.NetworkScheme)
        {
            return true; // the machines of a running network scan come in as they are found (not a file watch)
        }
        if (!_settings.AutoRefresh)
        {
            return false;
        }
        if (!string.IsNullOrWhiteSpace(_settings.AutoRefreshExcluded)
            && _settings.AutoRefreshExcluded.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(m => WildcardMatcher.ToRegex(m).IsMatch(path.ToDisplayString())))
        {
            return false;
        }
        if (path.Scheme == MtpFileSystemProvider.MtpScheme && !_settings.AutoRefreshRemovableDrives)
        {
            return false; // a phone is a removable drive: its folders are read again every few seconds
        }
        if (path.IsLocal && (!_settings.AutoRefreshNetworkDrives || !_settings.AutoRefreshRemovableDrives))
        {
            try
            {
                var root = Path.GetPathRoot(path.Path);
                var type = string.IsNullOrEmpty(root) ? DriveType.Unknown
                    : root.StartsWith(@"\\", StringComparison.Ordinal) ? DriveType.Network : new DriveInfo(root).DriveType;
                if ((type == DriveType.Network && !_settings.AutoRefreshNetworkDrives)
                    || (type is DriveType.Removable or DriveType.CDRom && !_settings.AutoRefreshRemovableDrives))
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException)
            {
                // unknown drive: watch it
            }
        }
        return true;
    }

    /// <summary>Settings changed: watch again (or stop watching) the shown folder.</summary>
    public void RefreshWatcher()
    {
        if (!_suspended && CurrentPath is { } path && !IsVirtual)
        {
            ResetWatcher(_registry.Resolve(path), path);
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _loadCts?.Dispose();
        StopFolderSizes();
        StopFolderNote();
    }
}
