using NextCommander.Core.Commands;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Compare archives (nc_CompareArchives): two archives opened as folders side by side in Synchronize directories, by
/// their contents. Equal files are found by the CRCs the archives store (zip / 7z / rar) without unpacking them; an
/// archive against a folder reads the bytes. Files > Archive and the file list menu while the selection holds archives.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterCompareArchiveCommands(CommandRegistry c) =>
        c.Register("nc_CompareArchives", "Compare two archives (or an archive and the other panel's folder) file by file", _ => CompareArchivesAsync());

    /// <summary>The selection holds an archive (the file list menu shows Compare archives... then).</summary>
    public bool CompareArchivesAvailable(PanelViewModel panel) =>
        panel.GetSelectedEntries().Any(e => ArchiveRootOf(e) is not null);

    /// <summary>The root an archive file opens as (any container: zip, 7z, rar, tar, iso, disk images ...), or null.</summary>
    private VfsPath? ArchiveRootOf(VfsEntry? entry) => entry is null ? null : _registry.FindContainerRoot(entry);

    /// <summary>
    /// The two roots to compare, left first: two marked archives of the active panel; else the archive under the cursor
    /// in each panel; else the archive under the cursor against the other panel's folder. Null when none fits.
    /// </summary>
    internal (VfsPath Left, VfsPath Right)? ArchivesToCompare()
    {
        var marked = ActivePanel.Items.Where(i => i.IsMarked && i.Entry is not null).Select(i => i.Entry!).ToList();
        if (marked.Count == 2 && ArchiveRootOf(marked[0]) is { } first && ArchiveRootOf(marked[1]) is { } second)
        {
            return (first, second);
        }
        if (marked.Count > 0 && marked.Count != 1)
        {
            return null;
        }
        var here = ArchiveRootOf(marked.Count == 1 ? marked[0] : ActivePanel.CursorItem?.Entry);
        if (here is null)
        {
            return null;
        }
        var there = ArchiveRootOf(OtherPanel.CursorItem?.Entry) ?? OtherPanel.CurrentPath;
        if (there is null)
        {
            return null;
        }
        return ReferenceEquals(ActivePanel, Left) ? (here, there) : (there, here);
    }

    private async Task CompareArchivesAsync()
    {
        if (ArchivesToCompare() is not { } pair)
        {
            await _dialogs.ShowMessageAsync("Compare archives",
                "Mark two archives, place the cursor on an archive in each panel, or on an archive with a folder in the other panel.");
            return;
        }
        _dialogs.ShowSyncDirs(pair.Left, pair.Right, Tools, byContent: true);
    }
}
