using NextCommander.Core.Vfs;
using NextCommander.Platform.Versions;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_PreviousVersions (user's request, 19 December 2026): the earlier copies of the local file or folder under the
/// cursor that Time Machine (macOS) or the shadow copies (Windows) keep (<see cref="PreviousVersions"/>), as a list in
/// the active panel titled "Versions: name", the newest first; they are plain files there: F3 views one, compare and
/// F5 to the other panel work as anywhere, and Backspace / ".." returns to the folder.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The start of the title of a list of versions.</summary>
    public const string VersionsTitle = "Versions";

    /// <summary>The panel can look for previous versions of what is under its cursor.</summary>
    public static bool PreviousVersionsAvailable(PanelViewModel panel) =>
        PreviousVersions.Supported && panel.CursorItem is { Entry: { } entry } && entry.Path.IsLocal && panel.VirtualTitle?.StartsWith(VersionsTitle + ":", StringComparison.Ordinal) != true;

    public async Task ShowPreviousVersionsAsync()
    {
        var panel = ActivePanel;
        if (!PreviousVersions.Supported || panel.CursorItem?.Entry is not { } entry || !entry.Path.IsLocal)
        {
            await _dialogs.ShowMessageAsync("Previous versions", "Previous versions are kept only for the files of this computer.");
            return;
        }
        var (versions, problem) = await PreviousVersions.FindAsync(entry.Path.Path, CancellationToken.None);
        if (versions.Count == 0)
        {
            var none = string.Format(System.Globalization.CultureInfo.CurrentCulture, "No earlier versions of {0} were found.", entry.Name);
            await _dialogs.ShowMessageAsync("Previous versions", problem is null ? none : none + "\n\n" + problem);
            return;
        }
        var folder = entry.Path.Parent ?? entry.Path;
        await panel.ShowVirtualListAsync(VersionsTitle + ": " + entry.Name, folder, async ct =>
        {
            var entries = new List<VfsEntry>();
            foreach (var version in versions)
            {
                var path = VfsPath.Local(version.Path);
                try
                {
                    if (await _registry.Resolve(path).GetEntryAsync(path, ct) is { } found)
                    {
                        entries.Add(found);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            return entries;
        }, plainNames: true);
    }
}
