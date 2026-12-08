using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The view of each folder (user's request, 8 December 2026): sorting, view mode, grouping and the column widths are
/// kept per folder in <see cref="FolderViewStore"/> while <see cref="AppSettings.RememberFolderViews"/> is on; a folder
/// without one shows the defaults.
/// </summary>
public partial class PanelViewModel
{
    private static readonly IReadOnlyDictionary<string, double> s_noWidths = new Dictionary<string, double>(StringComparer.Ordinal);

    /// <summary>Applying a folder's view: the changes are not recorded again.</summary>
    private bool _applyingFolderView;

    private IReadOnlyDictionary<string, double> _folderWidths = s_noWidths;

    /// <summary>The kept views of folders; null: none (tests without them).</summary>
    public FolderViewStore? FolderViews { get; init; }

    private bool RemembersFolderViews => FolderViews is not null && _settings.RememberFolderViews;

    /// <summary>The column widths the current folder keeps, by column key ("Size", "custom:&lt;field&gt;" ...): over the options' widths.</summary>
    public IReadOnlyDictionary<string, double> FolderColumnWidths => _folderWidths;

    /// <summary>The view a folder without a kept one shows.</summary>
    public static FolderView DefaultFolderView() => new() { ViewMode = new PanelSettings().ViewMode };

    /// <summary>
    /// Puts the folder's kept view (or the defaults; with <paramref name="keepTabsView"/> the tab's own) in place; the
    /// rows are built afterwards by the caller.
    /// </summary>
    private void ApplyFolderView(VfsPath path, bool keepTabsView = false)
    {
        if (!RemembersFolderViews)
        {
            return;
        }
        var kept = FolderViews!.Get(path);
        if (kept is null && keepTabsView)
        {
            return;
        }
        var view = kept ?? DefaultFolderView();
        _applyingFolderView = true;
        try
        {
            _panelSettings.SortColumn = view.SortColumn;
            _panelSettings.SortField = view.SortField;
            _panelSettings.SortDescending = view.SortDescending;
            if (_panelSettings.Grouping != view.Grouping)
            {
                _panelSettings.Grouping = view.Grouping;
                _collapsedGroups.Clear();
            }
            ViewMode = view.ViewMode;
            _folderWidths = view.Widths;
        }
        finally
        {
            _applyingFolderView = false;
        }
        OnPropertyChanged(nameof(Grouping));
        OnPropertyChanged(nameof(FolderColumnWidths));
        SortChanged?.Invoke(this, EventArgs.Empty);
    }

    private FolderView CurrentFolderView() => new()
    {
        SortColumn = _panelSettings.SortColumn,
        SortField = _panelSettings.SortField,
        SortDescending = _panelSettings.SortDescending,
        ViewMode = ViewMode,
        Grouping = _panelSettings.Grouping,
        Widths = new Dictionary<string, double>(_folderWidths, StringComparer.Ordinal),
    };

    /// <summary>The folder (not a virtual list) whose view a change is kept for; null when none is kept.</summary>
    private VfsPath? FolderToRemember =>
        !_applyingFolderView && RemembersFolderViews && !IsVirtual && CurrentPath is { } path ? path : null;

    /// <summary>Keeps the sorting, view mode and grouping now in place as the current folder's.</summary>
    private void RecordFolderView()
    {
        if (FolderToRemember is not { } path)
        {
            return;
        }
        FolderViews!.Set(path, CurrentFolderView, view =>
        {
            view.SortColumn = _panelSettings.SortColumn;
            view.SortField = _panelSettings.SortField;
            view.SortDescending = _panelSettings.SortDescending;
            view.ViewMode = ViewMode;
            view.Grouping = _panelSettings.Grouping;
        });
    }

    /// <summary>A column width the user dragged in the full view, kept for the current folder.</summary>
    public void RecordColumnWidth(string column, double width)
    {
        if (FolderToRemember is not { } path || width <= 0)
        {
            return;
        }
        _folderWidths = new Dictionary<string, double>(_folderWidths, StringComparer.Ordinal) { [column] = width };
        FolderViews!.Set(path, CurrentFolderView, view => view.Widths[column] = width);
    }

    /// <summary>Show > Forget this folder's view: the folder shows the defaults again.</summary>
    public void ForgetFolderView()
    {
        if (FolderViews is null || IsVirtual || CurrentPath is not { } path)
        {
            return;
        }
        FolderViews.Forget(path);
        ApplyFolderView(path);
        RebuildItems(CursorItem?.FullName, MarkedNames());
    }
}
