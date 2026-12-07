using NextCommander.Core.Cleanup;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Tools > Disk cleanup (user's request, 7 December 2026): caches, temp files, logs and the trash this system and its
/// programs leave, found by rules and removed by the user's choice; shown in place of the other panel.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterDiskCleanupCommands(CommandRegistry c) =>
        c.Register("nc_DiskCleanup", "Disk cleanup: free space taken by caches, temp files, logs and the trash", _ => DiskCleanupAsync());

    private Task DiskCleanupAsync()
    {
        var store = _platform.TrashStore;
        var environment = CleanupEnvironmentNow();
        ShowPanelTool(new Views.Tools.DiskCleanupRequest(_registry, environment, _settings.DiskCleanup.Clone(), GoToFileAsync)
        {
            Trash = _platform.IsAvailable ? _platform : null,
            EmptyTrash = () => Task.Run(store.Empty),
            Save = options =>
            {
                // the folders, days and sizes are the settings page's
                _settings.DiskCleanup.Choices = options.Choices;
                _settings.DiskCleanup.LeftItems = options.LeftItems;
            },
            FindCopies = (folders, minSize) => _dialogs.ShowDuplicates(new Services.DuplicatesRequest(Tools, folders, FeedSearchResultsAsync, GoToFileAsync)
            {
                AddToPool = entries => AddToPoolAsync(null, entries),
                MinSize = minSize % (1024 * 1024) == 0 ? (minSize / (1024 * 1024)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "M" : minSize.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StartAtOnce = true,
            }),
            JobDone = CleanupJobDone,
            Elevate = ids => CleanSystemAsync(environment, ids),
        });
        return Task.CompletedTask;
    }

    /// <summary>The disk cleanup's folders of this computer with the settings' folders, days and sizes.</summary>
    private CleanupEnvironment CleanupEnvironmentNow()
    {
        var store = _platform.TrashStore;
        var legacy = Path.Combine(Path.GetDirectoryName(_store.Directory.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty, SettingsStore.LegacyAppFolderName);
        var environment = CleanupEnvironmentOverride?.Invoke() ?? CleanupEnvironment.Current(_store.Directory, Directory.Exists(legacy) ? legacy : null,
            _platform.IsAvailable ? () => TrashContents(store) : null);
        var options = _settings.DiskCleanup;
        environment = environment with
        {
            ProjectFolders = options.ProjectFolders.Count > 0 ? [.. options.ProjectFolders] : environment.ProjectFolders,
            ProjectAge = TimeSpan.FromDays(Math.Max(1, options.ProjectDays)),
            DownloadAge = TimeSpan.FromDays(Math.Max(1, options.OldDownloadDays)),
            LargeFileSize = Math.Max(1, options.LargeFileMegabytes) * 1024L * 1024,
            LargeFileAge = TimeSpan.FromDays(Math.Max(1, options.LargeFileDays)),
        };
        return environment;
    }

    /// <summary>
    /// The system's rules: in this process when it already has administrator / root rights, else in the elevated helper
    /// after the system's own question (null: not allowed); the errors.
    /// </summary>
    private async Task<IReadOnlyList<string>?> CleanSystemAsync(CleanupEnvironment environment, IReadOnlyList<string> ruleIds)
    {
        if (CleanupElevationOverride is { } fake)
        {
            return await fake(ruleIds);
        }
        if (Environment.IsPrivilegedProcess)
        {
            return await Task.Run(() => CleanupRunner.RunSystemAsync(environment, [.. ruleIds], CancellationToken.None));
        }
        return await Services.Elevation.RunAsync(_platform, new Services.ElevatedRequest(Services.ElevatedOperation.Cleanup, ruleIds, environment.Home));
    }

    /// <summary>Tests: what the elevated helper would answer (never the system's question in tests).</summary>
    internal Func<IReadOnlyList<string>, Task<IReadOnlyList<string>?>>? CleanupElevationOverride { get; set; }

    /// <summary>Tests: the folders the disk cleanup looks at instead of this computer's.</summary>
    internal Func<CleanupEnvironment>? CleanupEnvironmentOverride { get; set; }

    private static (long Size, long Items) TrashContents(Platform.Trash.ITrashStore store)
    {
        var items = store.List();
        return (items.Sum(i => i.Size), items.Count);
    }

    /// <summary>
    /// A delete of the disk cleanup is over: logged and kept for Ctrl+Z like any other, the panels read again; files in
    /// use it skipped are not reported one by one (the view says how much was freed).
    /// </summary>
    private void CleanupJobDone(FileJob job)
    {
        Services.OperationLog.Job(_settings, job, job is DeleteJob delete ? [.. delete.Sources.Select(s => s.Path)] : [], null);
        RecordUndo(job);
        _ = Left.RefreshAsync();
        _ = Right.RefreshAsync();
    }
}
