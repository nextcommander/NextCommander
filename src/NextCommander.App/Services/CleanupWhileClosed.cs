using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;

namespace NextCommander.App.Services;

/// <summary>
/// The disk cleanup while the program is closed (user's request, 7 December 2026): <see cref="Run"/> is the process the
/// system task starts (<see cref="CleanupTask.Switch"/>, no window); <see cref="Register"/> puts the task in place or
/// takes it away as the settings say.
/// </summary>
public static class CleanupWhileClosed
{
    /// <summary>Tests: runs a system program (launchctl, systemctl, schtasks) instead of starting it; its exit code.</summary>
    internal static Func<string, IReadOnlyList<string>, int>? RunOverride
    {
        get => SystemTasks.RunOverride;
        set => SystemTasks.RunOverride = value;
    }

    /// <summary>Whether the task ends unless made longer (the Task Scheduler's; tests: on elsewhere too).</summary>
    internal static bool TaskExpires
    {
        get => SystemTasks.TaskExpires;
        set => SystemTasks.TaskExpires = value;
    }

    /// <summary>When a task put in place now ends (null: it does not).</summary>
    internal static DateTime? EndOfNewTask(DateTime now) => SystemTasks.EndOfNewTask(now);

    /// <summary>Tests: the home folder the task's files go to.</summary>
    internal static string? HomeOverride
    {
        get => SystemTasks.HomeOverride;
        set => SystemTasks.HomeOverride = value;
    }

    /// <summary>
    /// The task's run: nothing while the program is open (it cleans itself) or when the schedule is not due; else the
    /// safe rules are cleaned, the time and the bytes freed written into the settings. The process's exit code.
    /// </summary>
    public static int Run(SettingsStore? store = null, Func<CleanupEnvironment>? environment = null, bool? programOpen = null)
    {
        store ??= new SettingsStore();
        using var mark = programOpen is null ? SystemTasks.MarkTaskProcess(store) : null;
        if (programOpen ?? IsProgramOpen(store))
        {
            return 0;
        }
        var settings = store.TryRead();
        var options = settings?.DiskCleanup;
        if (settings is null || options is null || !options.WhileClosed)
        {
            return 0;
        }
        // the task's end moved on while the program is there (a deleted program's task ends by itself)
        DateTime? renewed = null;
        if (options.TaskCommand is not null && CleanupTask.NeedsRenewal(options.TaskEnds, DateTime.Now))
        {
            var ends = EndOfNewTask(DateTime.Now);
            if (Register(true))
            {
                renewed = ends;
            }
        }
        if (!CleanupAuto.IsDue(options.Schedule, options.LastAutoClean, DateTime.Now))
        {
            if (renewed is not null)
            {
                options.TaskEnds = renewed;
                return Save(store, settings);
            }
            return 0;
        }
        var legacy = Path.Combine(Path.GetDirectoryName(store.Directory.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty, SettingsStore.LegacyAppFolderName);
        var env = options.ApplyTo(environment?.Invoke() ?? CleanupEnvironment.Current(store.Directory, Directory.Exists(legacy) ? legacy : null, null));
        var rules = CleanupAuto.Rules(CleanupCatalog.For(env), options);
        long freed;
        try
        {
            freed = CleanupAuto.RunAsync(rules, env, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            freed = 0;
        }
        // read again: the file may have changed while cleaning (the program started and closed); the read and the save
        // together, so the backups' task saving at the same moment loses nothing
        return store.WithFileLock(() =>
        {
            var fresh = store.TryRead() ?? settings;
            fresh.DiskCleanup.LastAutoClean = DateTime.Now;
            fresh.DiskCleanup.FreedWhileClosed += freed;
            fresh.DiskCleanup.AddRun(new CleanupRun(DateTime.Now, freed, CleanupRunKind.WhileClosed));
            if (renewed is not null)
            {
                fresh.DiskCleanup.TaskEnds = renewed;
            }
            return Save(store, fresh);
        });
    }

    private static int Save(SettingsStore store, AppSettings settings)
    {
        try
        {
            store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
        return 0;
    }

    /// <summary>Whether a window of the program is open (its single-window pipe answers, or another process of it runs).</summary>
    private static bool IsProgramOpen(SettingsStore store) => SystemTasks.IsProgramOpen(store);

    /// <summary>The command the task runs: this program with the switch.</summary>
    internal static IReadOnlyList<string>? Command() => SystemTasks.Command(ProgramTask.Cleanup);

    /// <summary>Puts the system task in place (<paramref name="on"/>) or takes it away; false when that failed.</summary>
    public static bool Register(bool on) => SystemTasks.Register(ProgramTask.Cleanup, on);
}
