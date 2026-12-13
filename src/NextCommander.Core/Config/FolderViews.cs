using System.Text.Json;
using System.Text.Json.Serialization;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Config;

/// <summary>
/// The panel view one folder keeps (user's request, 8 December 2026): its sorting, view mode, grouping and the column
/// widths dragged in the full view. A folder without one shows the defaults.
/// </summary>
public sealed class FolderView
{
    public SortColumn SortColumn { get; set; } = SortColumn.Name;

    /// <summary>Sorting by a custom column field; null = <see cref="SortColumn"/>.</summary>
    public string? SortField { get; set; }

    public bool SortDescending { get; set; }

    public PanelViewMode ViewMode { get; set; } = PanelViewMode.Full;

    /// <summary>The column key the list is grouped by (<see cref="GroupKeys"/>); null = none.</summary>
    public string? GroupBy { get; set; }

    /// <summary>The grouping of older versions: read into <see cref="GroupBy"/>, never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PanelGrouping Grouping
    {
        get => PanelGrouping.None;
        set => GroupBy ??= GroupKeys.FromLegacy(value);
    }

    /// <summary>The extra columns the folder shows (field ids), after the column set's.</summary>
    public List<string> Columns { get; set; } = [];

    /// <summary>Column widths by their key ("Name", "Extension", "Size", "Date", "Attributes", "custom:&lt;field&gt;").</summary>
    public Dictionary<string, double> Widths { get; set; } = new(StringComparer.Ordinal);

    /// <summary>When the folder was last shown or changed (the least recently used go first).</summary>
    public DateTime Used { get; set; }

    public FolderView Clone() => new()
    {
        SortColumn = SortColumn, SortField = SortField, SortDescending = SortDescending, ViewMode = ViewMode, GroupBy = GroupBy, Columns = [.. Columns],
        Widths = new Dictionary<string, double>(Widths, StringComparer.Ordinal), Used = Used,
    };
}

/// <summary>
/// The views of folders (<see cref="FolderView"/>), kept in <c>folderviews.json</c> of the settings folder by the full
/// path; at most <see cref="MaxFolders"/>, the least recently used dropped first.
/// </summary>
public sealed class FolderViewStore
{
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private readonly Dictionary<string, FolderView> _views = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public FolderViewStore(string? file)
    {
        File = file;
        if (file is not null && System.IO.File.Exists(file))
        {
            try
            {
                using var stream = System.IO.File.OpenRead(file);
                foreach (var (path, view) in JsonSerializer.Deserialize<Dictionary<string, FolderView>>(stream, s_json) ?? [])
                {
                    if (view is not null)
                    {
                        view.Widths = new Dictionary<string, double>(view.Widths ?? [], StringComparer.Ordinal);
                        view.Columns ??= [];
                        _views[path] = view;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                // a damaged file: no remembered views rather than no program
            }
        }
    }

    /// <summary>The most folders kept.</summary>
    public int MaxFolders { get; set; } = 5_000;

    /// <summary>The store of the program (null until the settings are loaded; tests make their own).</summary>
    public static FolderViewStore? Current { get; set; }

    /// <summary>The file the views are kept in (null: in memory only).</summary>
    public string? File { get; }

    /// <summary>How many folders have a view.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _views.Count;
            }
        }
    }

    /// <summary>A view was set, forgotten or all cleared.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// The key of a folder: its full path without a trailing separator; local paths case-insensitively on Windows and
    /// macOS, whose file systems are.
    /// </summary>
    public static string Key(VfsPath path)
    {
        var key = path.ToString().TrimEnd('/', '\\') is { Length: > 0 } trimmed ? trimmed : path.ToString();
        return path.IsLocal && (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) ? key.ToUpperInvariant() : key;
    }

    /// <summary>A copy of the folder's view, or null when it has none.</summary>
    public FolderView? Get(VfsPath path)
    {
        lock (_gate)
        {
            return _views.TryGetValue(Key(path), out var view) ? view.Clone() : null;
        }
    }

    /// <summary>Changes the folder's view (made from <paramref name="start"/> when it has none) and keeps it.</summary>
    public void Set(VfsPath path, Func<FolderView> start, Action<FolderView> change)
    {
        lock (_gate)
        {
            var key = Key(path);
            if (!_views.TryGetValue(key, out var view))
            {
                view = start();
                _views[key] = view;
            }
            change(view);
            view.Used = DateTime.UtcNow;
            Trim();
        }
        Save();
    }

    /// <summary>Forgets the folder's view; false when it had none.</summary>
    public bool Forget(VfsPath path)
    {
        bool removed;
        lock (_gate)
        {
            removed = _views.Remove(Key(path));
        }
        if (removed)
        {
            Save();
        }
        return removed;
    }

    /// <summary>Forgets every folder's view.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _views.Clear();
        }
        Save();
    }

    private void Trim()
    {
        if (_views.Count <= MaxFolders)
        {
            return;
        }
        foreach (var key in _views.OrderBy(v => v.Value.Used).Take(_views.Count - MaxFolders).Select(v => v.Key).ToList())
        {
            _views.Remove(key);
        }
    }

    private void Save()
    {
        if (File is { } file)
        {
            lock (_gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    var temp = file + ".tmp";
                    System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(_views, s_json));
                    System.IO.File.Move(temp, file, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // kept in memory; written with the next change
                }
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
