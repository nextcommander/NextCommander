using NextCommander.Core.Config;

namespace NextCommander.Core.Backup;

/// <summary>
/// The state of the backup jobs' system task in the settings (<c>AppSettings.BackupTask</c>): the task in place and what
/// ran while the program was closed, told by the strip at the next start. Belongs to this computer (not synced).
/// </summary>
public sealed class BackupTaskState
{
    /// <summary>The task in place: its form and command (<see cref="ProgramTask.CommandText"/>); null: none.</summary>
    public string? TaskCommand { get; set; }

    /// <summary>When the Task Scheduler's task ends unless made longer (null: it does not end).</summary>
    public DateTime? TaskEnds { get; set; }

    /// <summary>Runs made while the program was closed, not told yet.</summary>
    public int RanWhileClosed { get; set; }

    /// <summary>Of those, the runs that went wrong.</summary>
    public int FailedWhileClosed { get; set; }
}

/// <summary>
/// The backup jobs while the program is closed (user's request, 20 December 2026): the system task
/// (<see cref="ProgramTask.Backup"/>) starts the program every hour with <c>--backup</c>; it runs the due jobs that have
/// <see cref="BackupJobDefinition.RunWhileClosed"/> and writes their runs into a fresh read of the settings
/// (<see cref="Merge"/>), so a change made meanwhile is kept.
/// </summary>
public static class BackupClosedRuns
{
    /// <summary>Whether the system task is wanted: a scheduled job that also runs while the program is closed.</summary>
    public static bool Wanted(IEnumerable<BackupJobDefinition> jobs) =>
        jobs.Any(j => j.RunWhileClosed && j.Schedule != BackupSchedule.Manual);

    /// <summary>The jobs the task runs at <paramref name="now"/>.</summary>
    public static IReadOnlyList<BackupJobDefinition> Due(IEnumerable<BackupJobDefinition> jobs, DateTime now) =>
        [.. jobs.Where(j => j.RunWhileClosed && j.IsDue(now, j.Created ?? now))];

    /// <summary>
    /// Runs the due jobs one after the other through <paramref name="run"/>; a run that throws is a failed one. Each
    /// record is marked <see cref="BackupRunRecord.WhileClosed"/> and scheduled. The runs by job name.
    /// </summary>
    public static async Task<IReadOnlyList<(string Name, BackupRunRecord Record)>> RunDueAsync(
        IEnumerable<BackupJobDefinition> jobs, Func<DateTime> clock, Func<BackupJobDefinition, DateTime, Task<BackupRunRecord?>> run)
    {
        var done = new List<(string, BackupRunRecord)>();
        foreach (var job in Due(jobs, clock()))
        {
            var started = clock();
            BackupRunRecord record;
            try
            {
                record = await run(job, started).ConfigureAwait(false)
                    ?? new BackupRunRecord { Started = started, Outcome = BackupOutcome.Failed, Message = "The job did not run." };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                record = new BackupRunRecord { Started = started, Outcome = BackupOutcome.Failed, Message = ex.Message };
            }
            record.Scheduled = true;
            record.WhileClosed = true;
            done.Add((job.Name, record));
        }
        return done;
    }

    /// <summary>
    /// Writes the runs into <paramref name="fresh"/> (the settings read again after the runs): each job found by its name
    /// gets the run in its history and its last run time; a job deleted meanwhile is left out. Counts them for the strip.
    /// </summary>
    public static void Merge(AppSettings fresh, IReadOnlyList<(string Name, BackupRunRecord Record)> runs)
    {
        foreach (var (name, record) in runs)
        {
            var job = fresh.BackupJobs.FirstOrDefault(j => string.Equals(j.Name, name, StringComparison.OrdinalIgnoreCase));
            if (job is null)
            {
                continue;
            }
            if (job.LastRun is null || job.LastRun < record.Started)
            {
                job.LastRun = record.Started;
            }
            job.AddRun(record);
            fresh.BackupTask.RanWhileClosed++;
            if (record.IsProblem)
            {
                fresh.BackupTask.FailedWhileClosed++;
            }
        }
    }
}
