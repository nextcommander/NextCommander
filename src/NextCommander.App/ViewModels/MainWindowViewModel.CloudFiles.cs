using NextCommander.Core.Vfs;
using NextCommander.Platform.MacOS;

namespace NextCommander.App.ViewModels;

/// <summary>
/// iCloud Drive's status (macOS, user's request, 19 December 2026): a file only in the cloud carries
/// <see cref="EntryAttributes.Offline"/> (drawn as a cloud on its icon); nc_CloudDownload (Download now) and
/// nc_CloudRemoveDownload (Remove download) of the file list menu and Files ask the system, as Finder does, for iCloud
/// Drive and the File Provider clients alike (<see cref="MacCloudFiles"/>); on Windows (19 December 2026) the same
/// commands are OneDrive's Always keep on this device / Free up space (<see cref="Platform.Windows.WindowsCloudFiles"/>). The files change in the background, so the
/// panel is read again a little later too.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Tests: whether a path is kept in the cloud, in place of the system's answer.</summary>
    internal static Func<string, bool>? IsInCloudOverride { get; set; }

    /// <summary>Tests: (path, download) → the error or null, in place of the system.</summary>
    internal static Func<string, bool, string?>? CloudCallOverride { get; set; }

    /// <summary>The panel is read again this long after a change (the system downloads / removes in the background).</summary>
    internal static TimeSpan[] CloudRefreshDelays { get; set; } = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)];

    /// <summary>The cloud items exist on this system (macOS).</summary>
    public static bool CloudFilesAvailable => Platform.CloudFiles.Available || IsInCloudOverride is not null;

    private static bool IsInCloud(string path) => IsInCloudOverride?.Invoke(path) ?? Platform.CloudFiles.IsInCloud(path);

    // the system is asked about this many selected items at most when a menu opens
    private const int CloudCheckLimit = 50;

    /// <summary>What the selection offers: Download now (an item only in the cloud, or a folder kept there), Remove download (a downloaded item kept there).</summary>
    public static (bool Download, bool Remove) CloudChoices(PanelViewModel panel)
    {
        if (!CloudFilesAvailable)
        {
            return (false, false);
        }
        bool download = false, remove = false;
        foreach (var entry in panel.GetSelectedEntries().Where(e => e.Path.IsLocal).Take(CloudCheckLimit))
        {
            if (entry.Attributes.HasFlag(EntryAttributes.Offline))
            {
                download = true;
            }
            else if (IsInCloud(entry.Path.Path))
            {
                remove = true;
                download |= entry.IsDirectory; // a folder may hold files only in the cloud
            }
            if (download && remove)
            {
                break;
            }
        }
        return (download, remove);
    }

    private async Task CloudFilesAsync(bool download)
    {
        if (!CloudFilesAvailable)
        {
            return;
        }
        var panel = ActivePanel;
        var entries = panel.GetSelectedEntries().Where(e => e.Path.IsLocal).ToList();
        var paths = await Task.Run(() => entries
            .Where(e => download ? e.Attributes.HasFlag(EntryAttributes.Offline) || IsInCloud(e.Path.Path) : !e.Attributes.HasFlag(EntryAttributes.Offline) && IsInCloud(e.Path.Path))
            .Select(e => e.Path.Path)
            .ToList());
        var title = OperatingSystem.IsWindows()
            ? download ? "Always keep on this device" : "Free up space"
            : download ? "Download now" : "Remove download";
        if (paths.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, download
                ? "None of the selected files is kept in iCloud Drive or another cloud."
                : "None of the selected files is downloaded from iCloud Drive or another cloud.");
            return;
        }
        var errors = await Task.Run(() => paths
            .Select(p => (Path: p, Error: CloudCallOverride is { } call ? call(p, download) : download ? Platform.CloudFiles.Download(p) : Platform.CloudFiles.RemoveDownload(p)))
            .Where(r => r.Error is not null)
            .ToList());
        await panel.RefreshAsync();
        if (errors.Count > 0)
        {
            var (path, error) = errors[0];
            var message = errors.Count == 1
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0}: {1}", System.IO.Path.GetFileName(path), error)
                : string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0} of {1} files could not be changed. {2}: {3}", errors.Count, paths.Count, System.IO.Path.GetFileName(path), error);
            await _dialogs.ShowMessageAsync(title, message);
        }
        _ = RefreshLaterAsync(panel);
    }

    /// <summary>Reads the panel again as the system's downloads / removals go on.</summary>
    private static async Task RefreshLaterAsync(PanelViewModel panel)
    {
        foreach (var delay in CloudRefreshDelays)
        {
            await Task.Delay(delay);
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(panel.RefreshAsync);
        }
    }
}
