using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.Core.Config;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Shown folder sizes (<see cref="AppSettings.ShowFolderSizes"/>): a local folder's subfolders get their totals in the
/// Size column without Space. First from the program's file index in one look-up of the folder
/// (<see cref="LocalFileIndex.SubfolderSizes"/>, totals kept per index generation), then, with
/// <see cref="AppSettings.ShowFolderSizesCalculate"/>, the rest added up on the disk in the background
/// (<see cref="FolderSizeCalculations"/> at a time, <see cref="FolderSizeCache"/>). Nothing is computed on the UI thread;
/// the values go into the rows in batches, the status line counts them, and a list sorted by size is sorted again.
/// Leaving the folder cancels the work.
/// </summary>
public partial class PanelViewModel
{
    /// <summary>Folders added up on the disk at the same time.</summary>
    public const int FolderSizeCalculations = 2;

    private CancellationTokenSource? _folderSizesCts;

    /// <summary>The names whose size came from here (taken out again when the setting is turned off).</summary>
    private readonly HashSet<string> _shownFolderSizes = new(StringComparer.Ordinal);

    private VfsPath? _folderSizesPath;

    /// <summary>The index the sizes come from instead of <see cref="FileIndexes.Local"/> (tests).</summary>
    public LocalFileIndex? FolderSizeIndexOverride { get; set; }

    /// <summary>The running work of the shown folder sizes (tests wait for it).</summary>
    public Task FolderSizesTask { get; private set; } = Task.CompletedTask;

    /// <summary>After the settings: starts the shown folder sizes, or takes them out when they were turned off.</summary>
    public void ApplyFolderSizes()
    {
        if (_settings.ShowFolderSizes)
        {
            StartFolderSizes();
            return;
        }
        StopFolderSizes();
        if (_shownFolderSizes.Count == 0)
        {
            return;
        }
        foreach (var item in Items)
        {
            if (item.Entry is { IsDirectory: true } entry && _shownFolderSizes.Contains(entry.Name))
            {
                item.DirectorySize = null;
            }
        }
        foreach (var name in _shownFolderSizes)
        {
            _directorySizes.Remove(name);
        }
        _shownFolderSizes.Clear();
        UpdateStatus();
        ResortBySize();
    }

    private void StopFolderSizes()
    {
        _folderSizesCts?.Cancel();
        _folderSizesCts?.Dispose();
        _folderSizesCts = null;
    }

    /// <summary>A watched change in the shown folder: its total and those above it are added up again when asked.</summary>
    private void ForgetChangedFolderSize()
    {
        if (CurrentPath is { IsLocal: true } path && !IsVirtual)
        {
            FolderSizeCache.Forget(path.Path);
        }
    }

    /// <summary>After the folder was listed or read again: the sizes of its subfolders in the background.</summary>
    private void StartFolderSizes()
    {
        StopFolderSizes();
        if (CurrentPath != _folderSizesPath)
        {
            _shownFolderSizes.Clear();
            _folderSizesPath = CurrentPath;
        }
        if (!_settings.ShowFolderSizes || CurrentPath is not { IsLocal: true } path || IsVirtual)
        {
            return;
        }
        var targets = new List<(string Name, string Path, DateTime Time)>();
        foreach (var item in Items)
        {
            if (!item.IsParent && item.Entry is { IsDirectory: true, IsLink: false } entry)
            {
                targets.Add((entry.Name, entry.Path.Path, entry.LastWriteTime));
            }
        }
        if (targets.Count == 0)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _folderSizesCts = cts;
        var index = FolderSizeIndexOverride ?? FileIndexes.Local;
        var calculate = _settings.ShowFolderSizesCalculate;
        FolderSizesTask = Task.Run(() => FolderSizesAsync(path, targets, index, calculate, cts));
    }

    private async Task FolderSizesAsync(VfsPath folder, List<(string Name, string Path, DateTime Time)> targets, LocalFileIndex? index,
        bool calculate, CancellationTokenSource cts)
    {
        var token = cts.Token;
        try
        {
            var found = new List<(string Name, long Size)>();
            var rest = targets;
            if (index is { IsReady: true } && index.Covers(folder.Path) && index.SubfolderSizes(folder.Path, token) is { } sizes)
            {
                rest = [];
                foreach (var target in targets)
                {
                    if (sizes.TryGetValue(target.Name, out var size))
                    {
                        found.Add((target.Name, size));
                    }
                    else
                    {
                        rest.Add(target);
                    }
                }
            }
            if (!calculate)
            {
                await ShowFolderSizesAsync(folder, cts, found, last: true);
                return;
            }
            foreach (var target in rest.ToList())
            {
                if (FolderSizeCache.TryGet(target.Path, target.Time, out var kept))
                {
                    found.Add((target.Name, kept));
                    rest.Remove(target);
                }
            }
            await ShowFolderSizesAsync(folder, cts, found, last: rest.Count == 0);
            if (rest.Count == 0)
            {
                return;
            }

            var done = new System.Collections.Concurrent.ConcurrentQueue<(string Name, long Size)>();
            var lastShown = Environment.TickCount64;
            await Parallel.ForEachAsync(rest, new ParallelOptions { MaxDegreeOfParallelism = FolderSizeCalculations, CancellationToken = token },
                async (target, ct) =>
                {
                    long size;
                    try
                    {
                        size = FolderSizeCache.Measure(target.Path, ct);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                    {
                        return; // gone or unreadable: the row keeps <DIR>
                    }
                    FolderSizeCache.Set(target.Path, target.Time, size);
                    done.Enqueue((target.Name, size));
                    if (Environment.TickCount64 - Interlocked.Read(ref lastShown) >= 250)
                    {
                        Interlocked.Exchange(ref lastShown, Environment.TickCount64);
                        await ShowFolderSizesAsync(folder, cts, Drain(done), last: false);
                    }
                });
            await ShowFolderSizesAsync(folder, cts, Drain(done), last: true);
        }
        catch (OperationCanceledException)
        {
            // left the folder
        }
        catch (ObjectDisposedException)
        {
            // the panel was closed
        }
    }

    private static List<(string Name, long Size)> Drain(System.Collections.Concurrent.ConcurrentQueue<(string Name, long Size)> queue)
    {
        var list = new List<(string Name, long Size)>();
        while (queue.TryDequeue(out var item))
        {
            list.Add(item);
        }
        return list;
    }

    /// <summary>Puts a batch of sizes into the rows (UI thread); <paramref name="last"/>: a list sorted by size is sorted again.</summary>
    private Task ShowFolderSizesAsync(VfsPath folder, CancellationTokenSource cts, List<(string Name, long Size)> sizes, bool last)
    {
        if (sizes.Count == 0 && !last)
        {
            return Task.CompletedTask;
        }
        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!ReferenceEquals(_folderSizesCts, cts) || CurrentPath != folder || IsVirtual)
            {
                return;
            }
            if (sizes.Count > 0)
            {
                var byName = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var (name, size) in sizes)
                {
                    byName[name] = size;
                    _directorySizes[name] = size;
                    _shownFolderSizes.Add(name);
                }
                foreach (var item in Items)
                {
                    if (item.Entry is { IsDirectory: true } entry && byName.TryGetValue(entry.Name, out var size))
                    {
                        item.DirectorySize = size;
                    }
                }
                UpdateStatus();
            }
            if (last)
            {
                ResortBySize();
            }
        }, DispatcherPriority.Background).GetTask();
    }

    /// <summary>A list sorted by size takes the folder sizes known now (the sorted order is kept until the entries change).</summary>
    private void ResortBySize()
    {
        if (_panelSettings.SortColumn == SortColumn.Size && _panelSettings.SortField is null && !_settings.SortDirectoriesByNameOnly)
        {
            _sortedFor = null;
            Reapply();
        }
    }
}
