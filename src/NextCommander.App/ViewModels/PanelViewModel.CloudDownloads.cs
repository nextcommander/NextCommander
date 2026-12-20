using Avalonia.Threading;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The downloads from the cloud as Finder shows them (user's request, 20 December 2026): while the panel shows local items
/// only in the cloud (iCloud Drive, the File Provider clients), the system is asked in the background which of them it
/// is downloading; those get a ring on the icon filled by the bytes already on the disk, and the folder is read again
/// when a download ends, so the cloud badge goes.
/// </summary>
public partial class PanelViewModel
{
    /// <summary>Tests: whether an item is being downloaded, instead of the system.</summary>
    internal static Func<string, bool>? IsDownloadingOverride { get; set; }

    /// <summary>Tests: the bytes on the disk and the size of an item, instead of lstat.</summary>
    internal static Func<string, (long Allocated, long Size)?>? AllocationOverride { get; set; }

    /// <summary>How often the downloads are looked at (shorter while one runs).</summary>
    internal static TimeSpan CloudPollIdle { get; set; } = TimeSpan.FromSeconds(3);

    internal static TimeSpan CloudPollBusy { get; set; } = TimeSpan.FromMilliseconds(700);

    /// <summary>The most items asked about in one look.</summary>
    private const int MaxCloudItems = 500;

    private CancellationTokenSource? _cloudCts;

    /// <summary>The running watch (tests).</summary>
    internal Task CloudDownloadsTask { get; private set; } = Task.CompletedTask;

    private static bool CloudWatchAvailable => IsDownloadingOverride is not null || OperatingSystem.IsMacOS();

    /// <summary>After a listing: watches the items only in the cloud while there are some.</summary>
    private void StartCloudDownloads()
    {
        _cloudCts?.Cancel();
        _cloudCts = null;
        if (!CloudWatchAvailable || IsVirtual || CurrentPath is not { IsLocal: true } folder)
        {
            return;
        }
        var watched = Items.Where(i => i.IsCloudOnly && i.Entry is { Path.IsLocal: true }).Take(MaxCloudItems).ToList();
        if (watched.Count == 0)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _cloudCts = cts;
        CloudDownloadsTask = Task.Run(() => WatchDownloadsAsync(folder, watched, cts.Token));
    }

    internal async Task WatchDownloadsAsync(VfsPath folder, List<FileItemViewModel> watched, CancellationToken token)
    {
        // rows already drawn as downloading (a rebuild of the list starts a new watch) are followed to their end
        var downloading = new HashSet<FileItemViewModel>(watched.Where(i => i.DownloadProgress is not null));
        var tick = 0;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var changes = new List<(FileItemViewModel Item, double? Progress)>();
                var finished = false;
                foreach (var item in watched)
                {
                    var path = item.Entry!.Path.Path;
                    var now = IsDownloadingOverride?.Invoke(path) ?? NextCommander.Platform.CloudFiles.IsDownloading(path);
                    if (now)
                    {
                        downloading.Add(item);
                        changes.Add((item, ProgressOf(path, tick)));
                    }
                    else if (downloading.Remove(item))
                    {
                        changes.Add((item, null));
                        finished = true;
                    }
                }
                if (changes.Count > 0)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (token.IsCancellationRequested || CurrentPath != folder)
                        {
                            return;
                        }
                        foreach (var (item, progress) in changes)
                        {
                            item.DownloadProgress = progress;
                        }
                    });
                }
                if (finished)
                {
                    // a download ended: the folder read again (the item is no longer only in the cloud); a new watch starts
                    await Dispatcher.UIThread.InvokeAsync(async () =>
                    {
                        if (!token.IsCancellationRequested && CurrentPath == folder)
                        {
                            await RefreshAsync();
                        }
                    });
                    return;
                }
                tick++;
                await Task.Delay(downloading.Count > 0 ? CloudPollBusy : CloudPollIdle, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // left the folder
        }
    }

    /// <summary>The share on the disk, below 1 (the end comes with the refresh); negative when not known.</summary>
    private static double ProgressOf(string path, int tick)
    {
        var allocation = AllocationOverride is not null ? AllocationOverride(path) : NextCommander.Vfs.Local.CloudFlags.Allocation(path);
        if (allocation is { Size: > 0 } a && a.Allocated > 0)
        {
            return Math.Clamp((double)a.Allocated / a.Size, 0.02, 0.98);
        }
        return -1 - (tick % 8); // not known: the turning arc's step
    }
}
