using NextCommander.Core.Vfs;
using NextCommander.Platform.MacOS;

namespace NextCommander.App.ViewModels;

/// <summary>
/// iCloud Drive as Finder shows it (user's request, 20 December 2026): its folder is named "iCloud Drive" in the
/// crumbs, the tab and the toolbar, it is the top (no ".." into ~/Library), and the applications' iCloud folders are
/// listed in it under the applications' names, going back up to it (<see cref="ICloudDrive"/>).
/// </summary>
public partial class PanelViewModel
{
    /// <summary>The applications' iCloud folders added to iCloud Drive's own entries when <paramref name="path"/> is its top.</summary>
    private static IReadOnlyList<VfsEntry> WithICloudAppFolders(VfsPath path, IReadOnlyList<VfsEntry> list)
    {
        if (!path.IsLocal || !ICloudDrive.IsRoot(path.Path))
        {
            return list;
        }
        var apps = ICloudDrive.AppFolders();
        if (apps.Count == 0)
        {
            return list;
        }
        var result = new List<VfsEntry>(list.Count + apps.Count);
        result.AddRange(list);
        foreach (var app in apps)
        {
            DateTime changed;
            try
            {
                changed = Directory.GetLastWriteTime(app.Documents);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                changed = default;
            }
            result.Add(new VfsEntry { Name = app.Name, Path = VfsPath.Local(app.Documents), IsDirectory = true, LastWriteTime = changed });
        }
        return result;
    }

    /// <summary>Whether the panel is at iCloud Drive's top, which has no ".." (Finder's top).</summary>
    private bool AtICloudTop => CurrentPath is { IsLocal: true } p && !IsVirtual && ICloudDrive.IsRoot(p.Path);

    /// <summary>Up from an application's iCloud folder: iCloud Drive's top with the cursor on it; null for the usual parent.</summary>
    private static VfsPath? ICloudUp(VfsPath path, out string? focusName)
    {
        focusName = null;
        return path.IsLocal && ICloudDrive.UpOf(path.Path, out focusName) is { } up ? VfsPath.Local(up) : null;
    }

    /// <summary>The crumbs of a folder in iCloud Drive: "iCloud Drive › Pages › Drafts"; null elsewhere.</summary>
    private static List<BreadcrumbSegment>? ICloudBreadcrumbs(VfsPath path)
    {
        if (!path.IsLocal || ICloudDrive.Chain(path.Path) is not { } chain)
        {
            return null;
        }
        return [.. chain.Select((c, i) => new BreadcrumbSegment(c.Name, VfsPath.Local(c.Path), i == chain.Count - 1))];
    }

    /// <summary>The name Finder gives a folder of iCloud Drive ("iCloud Drive", an application's), else null.</summary>
    internal static string? ICloudNameOf(VfsPath path) => path.IsLocal ? ICloudDrive.NameOf(path.Path) : null;
}
