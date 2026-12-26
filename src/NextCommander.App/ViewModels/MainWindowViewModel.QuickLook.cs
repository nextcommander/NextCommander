using System.Globalization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>The system's Quick Look panel as the program uses it (<see cref="Services.MacQuickLookService"/>; a fake in tests).</summary>
public interface IQuickLook
{
    /// <summary>Whether the panel is on the screen.</summary>
    bool IsOpen { get; }

    /// <summary>Shows the panel with the files, at the item <paramref name="index"/>; whether it was shown.</summary>
    bool Show(IReadOnlyList<string> paths, int index);

    /// <summary>The open panel shows the files at <paramref name="index"/>.</summary>
    void Update(IReadOnlyList<string> paths, int index);

    void Close();
}

/// <summary>
/// Quick Look (macOS, user's request, 20 December 2026): nc_QuickLook shows the selected items (the marked ones, else the
/// one under the cursor) in the system's Quick Look panel, as Space does in Finder; again, it closes the panel. While it
/// is open the panel follows the cursor: shown for the cursor, the panel shows the new cursor's item; shown for the
/// marks, it moves to a marked item the cursor reaches. Items of other places are copied to a temp folder first (files
/// over <see cref="QuickLookMaxCopy"/> are left out with a note; folders are shown as empty folders of their name).
/// <see cref="Core.Config.AppSettings.SpaceOpensQuickLook"/> makes Space in the file list run it.
/// Separate from the Quick View panel (nc_QuickView), the program's own preview beside the panels.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Files of other places larger than this are not copied for Quick Look (200 MB).</summary>
    public const long QuickLookMaxCopy = 200L * 1024 * 1024;

    /// <summary>The panel (set by the main window on macOS; tests set a fake); null: no Quick Look here.</summary>
    public IQuickLook? QuickLook { get; set; }

    // shown for the marks: these entries, else for the cursor
    private List<VfsEntry>? _quickLookMarks;
    private PanelViewModel? _quickLookPanel;
    private string? _quickLookTemp;
    private int _quickLookVersion;

    /// <summary>Space in the file list: Quick Look instead of marking while the setting is on; whether it took the key.</summary>
    internal bool SpaceOpensQuickLook()
    {
        if (!_settings.SpaceOpensQuickLook || QuickLook is null)
        {
            return false;
        }
        _ = ExecuteAsync("nc_QuickLook");
        return true;
    }

    private async Task ToggleQuickLookAsync()
    {
        if (QuickLook is not { } look)
        {
            return; // the menu items are hidden off macOS
        }
        if (look.IsOpen)
        {
            look.Close();
            _quickLookPanel = null;
            return;
        }
        var panel = ActivePanel;
        var marked = panel.Items.Where(i => i.IsMarked && i.Entry is not null).Select(i => i.Entry!).ToList();
        List<VfsEntry> entries;
        if (marked.Count > 0)
        {
            entries = marked;
            _quickLookMarks = marked;
        }
        else if (panel.CursorItem is { IsParent: false, Entry: { } entry })
        {
            entries = [entry];
            _quickLookMarks = null;
        }
        else
        {
            return;
        }
        var version = ++_quickLookVersion;
        var (paths, left) = await QuickLookPathsAsync(entries);
        if (version != _quickLookVersion)
        {
            return;
        }
        if (left.Count > 0)
        {
            await _dialogs.ShowMessageAsync("Quick Look", string.Format(CultureInfo.CurrentCulture,
                "Not shown (files of other places over 200 MB, or not copied): {0}", string.Join(", ", left)));
        }
        if (paths.Count == 0)
        {
            return;
        }
        var index = Math.Max(0, paths.FindIndex(p => ReferenceEquals(p.Entry, panel.CursorItem?.Entry)));
        if (!look.Show([.. paths.Select(p => p.Path)], index))
        {
            await _dialogs.ShowMessageAsync("Quick Look", "The system's Quick Look panel could not be shown.");
            return;
        }
        _quickLookPanel = panel;
        _quickLookShown = paths;
    }

    // the entries and paths the panel shows now
    private List<(VfsEntry Entry, string Path)> _quickLookShown = [];

    /// <summary>
    /// The cursor of the active panel moved, or the other panel became the active one: the open panel follows it (the
    /// marked items it was opened with only while the cursor stays in their panel).
    /// </summary>
    private void FollowQuickLook(PanelViewModel panel)
    {
        if (QuickLook is not { IsOpen: true } look || !ReferenceEquals(panel, ActivePanel)
            || panel.CursorItem is not { IsParent: false, Entry: { } entry })
        {
            return;
        }
        if (!ReferenceEquals(panel, _quickLookPanel))
        {
            _quickLookPanel = panel;
            _quickLookMarks = null;
        }
        if (_quickLookMarks is not null)
        {
            var at = _quickLookShown.FindIndex(s => ReferenceEquals(s.Entry, entry));
            if (at >= 0)
            {
                look.Update([.. _quickLookShown.Select(s => s.Path)], at);
            }
            return;
        }
        _ = FollowQuickLookAsync(look, entry);
    }

    private async Task FollowQuickLookAsync(IQuickLook look, VfsEntry entry)
    {
        var version = ++_quickLookVersion;
        var (paths, _) = await QuickLookPathsAsync([entry]);
        if (version != _quickLookVersion || paths.Count == 0 || !look.IsOpen)
        {
            return;
        }
        _quickLookShown = paths;
        look.Update([.. paths.Select(p => p.Path)], 0);
    }

    /// <summary>The entries as local paths: their own, or copies in a temp folder; the names of files too large to copy.</summary>
    private async Task<(List<(VfsEntry Entry, string Path)> Paths, List<string> Left)> QuickLookPathsAsync(IReadOnlyList<VfsEntry> entries)
    {
        var paths = new List<(VfsEntry, string)>();
        var left = new List<string>();
        string? folder = null;
        foreach (var entry in entries)
        {
            if (entry.Path.IsLocal)
            {
                paths.Add((entry, entry.Path.Path));
                continue;
            }
            if (!entry.IsDirectory && entry.Size > QuickLookMaxCopy)
            {
                left.Add(entry.Name);
                continue;
            }
            folder ??= NewQuickLookFolder();
            // each item in a folder of its own: two items of the same name from different folders
            var target = Path.Combine(folder, paths.Count.ToString(CultureInfo.InvariantCulture), EntryNames.Leaf(entry.Name));
            try
            {
                if (entry.IsDirectory)
                {
                    Directory.CreateDirectory(target);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using var source = await _registry.Resolve(entry.Path).OpenReadAsync(entry.Path, CancellationToken.None);
                    await using var output = File.Create(target);
                    await source.CopyToAsync(output);
                }
                paths.Add((entry, target));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                left.Add(entry.Name);
            }
        }
        return (paths, left);
    }

    /// <summary>A new temp folder for copies; the one before it is removed.</summary>
    private string NewQuickLookFolder()
    {
        if (_quickLookTemp is { } old)
        {
            try
            {
                Directory.Delete(old, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // in use: the system cleans the temp folder
            }
        }
        _quickLookTemp = Core.Config.PrivateTemp.Folder("NextCommander-quicklook");
        return _quickLookTemp;
    }
}
