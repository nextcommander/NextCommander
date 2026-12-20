using NextCommander.Core.Compare;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// Sides that cannot be changed (an archive other than zip, a read-only place): no action copies to them or deletes on
/// them, and the status says why.
/// </summary>
public sealed partial class SyncDirsView
{
    /// <summary>Why the left side of the last comparison cannot be changed; null when it can.</summary>
    public string? LeftReadOnly { get; private set; }

    /// <summary>Why the right side of the last comparison cannot be changed; null when it can.</summary>
    public string? RightReadOnly { get; private set; }

    /// <summary>A local archive file (an archive's root is shown as the file's path) as the folder it opens as.</summary>
    private VfsPath ArchiveRootOrSelf(VfsPath path) =>
        path.IsLocal && File.Exists(path.Path)
            && _context.Registry.FindContainerRoot(new VfsEntry { Name = path.Name, Path = path }) is { } root
            ? root
            : path;

    /// <summary>The compared items as rows; actions toward a side that cannot be changed are taken away.</summary>
    private List<SyncRow> RowsOf(IReadOnlyList<SyncItem> items, VfsPath left, VfsPath right)
    {
        LeftReadOnly = ReadOnlyPlaces.ReasonFor(_context.Registry, left);
        RightReadOnly = ReadOnlyPlaces.ReasonFor(_context.Registry, right);
        var rows = items.Select(i => new SyncRow(i) { LeftReadOnly = LeftReadOnly is not null, RightReadOnly = RightReadOnly is not null }).ToList();
        foreach (var row in rows.Where(r => !r.Writes(r.Item.Action)))
        {
            row.Item.Action = SyncAction.None;
        }
        return rows;
    }

    /// <summary>Why <paramref name="action"/> cannot be done here; null when the side it changes can be changed.</summary>
    private string? ReadOnlyReasonOf(SyncAction action) => action switch
    {
        SyncAction.CopyToLeft or SyncAction.DeleteLeft => LeftReadOnly,
        SyncAction.CopyToRight or SyncAction.DeleteRight => RightReadOnly,
        _ => null,
    };

    /// <summary>The settings' method while this view compares by content without being asked to by the user (Compare archives).</summary>
    private (SyncCompareMethod Method, bool ByContent)? _keptMethod;

    private bool _settingMethod;

    /// <summary>
    /// Compares by the bytes (archives: their stored CRCs, nothing read) in this view only: the settings keep their
    /// method until the user chooses one here (Compare archives: two archives packed at different times differ in dates).
    /// </summary>
    public void CompareByContentOnce()
    {
        var stored = _context.Settings.SyncOptions;
        _keptMethod = (stored.Method, stored.ByContent);
        _settingMethod = true;
        try
        {
            _method.SelectedIndex = 2;
        }
        finally
        {
            _settingMethod = false;
        }
        _method.SelectionChanged += (_, _) =>
        {
            if (!_settingMethod)
            {
                _keptMethod = null; // the user chose: it is kept as usual
            }
        };
    }

    /// <summary>The options as the settings keep them (the method this view only borrowed left out).</summary>
    private SyncOptions Stored(SyncOptions options)
    {
        if (_keptMethod is not { } kept)
        {
            return options;
        }
        var stored = ReadOptions();
        stored.Method = kept.Method;
        stored.ByContent = kept.ByContent;
        return stored;
    }

    /// <summary>The status line's note on read-only sides (empty when both can be changed).</summary>
    private string ReadOnlyNote() =>
        string.Concat(new[] { LeftReadOnly, RightReadOnly }.Where(r => r is not null).Distinct().Select(r => " " + r));
}
