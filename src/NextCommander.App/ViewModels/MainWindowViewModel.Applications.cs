using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>The title of the active panel's list of applications (the sidebar marks its Applications row by it).</summary>
    public const string ApplicationsTitle = "Applications";

    /// <summary>The folders merged into the list, the first being the list's own folder (tests set them).</summary>
    public IReadOnlyList<string>? ApplicationFoldersOverride { get; set; }

    /// <summary>
    /// Where macOS keeps applications: the ones installed (/Applications), Apple's own on the read-only system volume
    /// (/System/Applications, its Utilities folder among them) and the user's own (~/Applications).
    /// </summary>
    private IReadOnlyList<string> ApplicationFolders => ApplicationFoldersOverride ??
        ["/Applications", "/System/Applications", Path.Combine(_platform.HomeDirectory, "Applications")];

    /// <summary>
    /// The sidebar's Applications (user's request, 16 December 2026): every application in one list in the active panel,
    /// as Finder merges /Applications with Apple's own in /System/Applications; only /Applications held the 43 installed
    /// of about 110. The list stands for /Applications, so a copy or a move into it goes there; ".." returns. A name in
    /// two folders is shown once: a folder (Utilities) from Apple's, where the system's utilities are, an app from
    /// /Applications.
    /// </summary>
    public Task ShowApplicationsAsync()
    {
        var folders = ApplicationFolders;
        return ActivePanel.ShowVirtualListAsync(ApplicationsTitle, VfsPath.Local(folders[0]), ct => ListApplicationsAsync(folders, ct),
            plainNames: true);
    }

    private async Task<IReadOnlyList<VfsEntry>> ListApplicationsAsync(IReadOnlyList<string> folders, CancellationToken cancellationToken)
    {
        var byName = new Dictionary<string, (VfsEntry Entry, int Folder)>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < folders.Count; i++)
        {
            if (!Directory.Exists(folders[i]))
            {
                continue;
            }
            var folder = VfsPath.Local(folders[i]);
            IReadOnlyList<VfsEntry> entries;
            try
            {
                entries = await _registry.Resolve(folder).ListAsync(folder, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue; // a folder that cannot be read: the others still listed
            }
            foreach (var entry in entries)
            {
                if (entry.IsHidden || entry.Name.StartsWith('.'))
                {
                    continue;
                }
                if (byName.TryGetValue(entry.Name, out var kept)
                    && !(entry.IsDirectory && kept.Entry.IsDirectory && !IsApp(entry) && kept.Folder == 0))
                {
                    continue; // an app or file: the first folder's; a plain folder: Apple's replaces /Applications'
                }
                byName[entry.Name] = (entry, i);
            }
        }
        return [.. byName.Values.Select(v => v.Entry)];
    }

    private static bool IsApp(VfsEntry entry) => entry.Name.EndsWith(".app", StringComparison.OrdinalIgnoreCase);
}
