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
        panel.CursorItem is { Entry: { } entry } && panel.VirtualTitle?.StartsWith(VersionsTitle + ":", StringComparison.Ordinal) != true
        && (entry.Path.IsLocal ? PreviousVersions.Supported : panel.Registry.Resolve(entry.Path) is IPreviousVersionsSupport);

    public async Task ShowPreviousVersionsAsync()
    {
        var panel = ActivePanel;
        if (panel.CursorItem?.Entry is { } remote && !remote.Path.IsLocal && _registry.Resolve(remote.Path) is IPreviousVersionsSupport server)
        {
            await ShowServerVersionsAsync(panel, remote, server);
            return;
        }
        if (!PreviousVersions.Supported || panel.CursorItem?.Entry is not { } entry || !entry.Path.IsLocal)
        {
            await _dialogs.ShowMessageAsync("Previous versions", "Previous versions are kept only for the files of this computer.");
            return;
        }
        var (versions, problem) = await PreviousVersions.FindAsync(entry.Path.Path, CancellationToken.None);
        if (!entry.IsDirectory)
        {
            versions = await WithLocalSnapshotsAsync(entry, versions);
        }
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

    /// <summary>Tests: runs the root script of the local snapshots in place of the administrator's dialog (false: refused).</summary>
    internal Func<string, Task<bool>>? LocalSnapshotsElevationOverride { get; set; }

    /// <summary>
    /// macOS' local snapshots (user's request, 20 December 2026): when the startup disk has some, asks whether to look in
    /// them (that needs the administrator's password), copies the file out of each (<see cref="MacLocalSnapshots"/>) and
    /// adds the copies that differ from the versions already found.
    /// </summary>
    private async Task<IReadOnlyList<FileVersion>> WithLocalSnapshotsAsync(VfsEntry entry, IReadOnlyList<FileVersion> found)
    {
        if (!MacLocalSnapshots.Supported || MacLocalSnapshots.RelativeOf(entry.Path.Path) is null)
        {
            return found;
        }
        var snapshots = await MacLocalSnapshots.ListAsync(CancellationToken.None);
        if (snapshots.Count == 0)
        {
            return found;
        }
        var question = string.Format(System.Globalization.CultureInfo.CurrentCulture,
            "macOS keeps {0} local snapshots of this disk. Look for {1} in them too? macOS asks for an administrator's password to open them.",
            snapshots.Count, entry.Name);
        if (!await _dialogs.ConfirmAsync("Previous versions", question, "Look in them"))
        {
            return found;
        }
        var output = NextCommander.Core.Config.PrivateTemp.Folder("NextCommander-snapshots");
        if (MacLocalSnapshots.Script(entry.Path.Path, snapshots, output, Environment.UserName) is not { } script)
        {
            return found;
        }
        var ran = LocalSnapshotsElevationOverride is { } fake
            ? await fake(script)
            : await _platform.RunElevatedAsync("/bin/sh", ["-c", script]);
        if (!ran)
        {
            return found;
        }
        var seen = found.Where(v => File.Exists(v.Path)).Select(v => (File.GetLastWriteTimeUtc(v.Path), new FileInfo(v.Path).Length)).ToHashSet();
        var current = File.Exists(entry.Path.Path) ? (File.GetLastWriteTimeUtc(entry.Path.Path), new FileInfo(entry.Path.Path).Length) : default;
        var added = MacLocalSnapshots.Copies(entry.Path.Path, snapshots, output)
            .Where(v => (File.GetLastWriteTimeUtc(v.Path), new FileInfo(v.Path).Length) is var key && key != current && seen.Add(key));
        return [.. found.Concat(added).OrderByDescending(v => v.Kept)];
    }

    /// <summary>The snapshots a server keeps of a file of it (SMB), as the same list.</summary>
    private async Task ShowServerVersionsAsync(PanelViewModel panel, VfsEntry entry, IPreviousVersionsSupport server)
    {
        IReadOnlyList<RemoteVersion> versions;
        try
        {
            versions = await server.PreviousVersionsAsync(entry.Path, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowMessageAsync("Previous versions", ex.Message);
            return;
        }
        if (versions.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Previous versions", string.Format(System.Globalization.CultureInfo.CurrentCulture,
                "The server keeps no earlier versions of {0}.", entry.Name));
            return;
        }
        var folder = entry.Path.Parent ?? entry.Path;
        await panel.ShowVirtualListAsync(VersionsTitle + ": " + entry.Name, folder, async ct =>
        {
            var provider = _registry.Resolve(entry.Path);
            var entries = new List<VfsEntry>();
            foreach (var version in versions)
            {
                try
                {
                    if (await provider.GetEntryAsync(version.Path, ct) is { } found)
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
