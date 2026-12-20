using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Backup;

/// <summary>
/// Runs backup jobs through the program's job queue (<c>runJob</c>) one at a time and writes each run's outcome into its
/// definition (<see cref="BackupJobDefinition.LastRun"/>, <see cref="BackupJobDefinition.History"/>).
/// </summary>
public sealed class BackupRunner(ProviderRegistry registry, Func<FileJob, Task> runJob)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly HashSet<BackupJobDefinition> _running = [];

    /// <summary>Whether <paramref name="job"/> is running (or waiting for another to end).</summary>
    public bool IsRunning(BackupJobDefinition job)
    {
        lock (_running)
        {
            return _running.Contains(job);
        }
    }

    /// <summary>A job started (its queue job made: tests, the window shows it running).</summary>
    public event EventHandler<BackupJob>? Started;

    /// <summary>
    /// Runs <paramref name="job"/> now (after the one running, if any) and returns its record (already added to its
    /// history); null when it runs already.
    /// </summary>
    public async Task<BackupRunRecord?> RunAsync(BackupJobDefinition job, DateTime now, bool scheduled)
    {
        lock (_running)
        {
            if (!_running.Add(job))
            {
                return null;
            }
        }
        try
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                var record = new BackupRunRecord { Started = now, Scheduled = scheduled };
                job.LastRun = now;
                if (job.Problem() is { } problem)
                {
                    record.Outcome = BackupOutcome.Failed;
                    record.Message = problem;
                    job.AddRun(record);
                    return record;
                }
                var queued = new BackupJob(registry, job, now);
                Started?.Invoke(this, queued);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                await runJob(queued).ConfigureAwait(false);
                record.Duration = clock.Elapsed;
                Fill(record, queued);
                job.AddRun(record);
                return record;
            }
            finally
            {
                _gate.Release();
            }
        }
        finally
        {
            lock (_running)
            {
                _running.Remove(job);
            }
        }
    }

    /// <summary>The record of a finished queue job.</summary>
    public static void Fill(BackupRunRecord record, BackupJob job)
    {
        record.Copied = job.Copied;
        record.Deleted = job.Deleted;
        record.Versioned = job.Versioned;
        record.Pruned = job.Pruned;
        record.Bytes = job.BytesCopied;
        record.Errors = job.Errors.Count;
        record.Outcome = job.State switch
        {
            JobState.Cancelled => BackupOutcome.Cancelled,
            JobState.Failed => BackupOutcome.Failed,
            _ when job.Errors.Count > 0 => BackupOutcome.CompletedWithErrors,
            _ when job.Plan is { IsEmpty: true } => BackupOutcome.NothingToDo,
            _ => BackupOutcome.Succeeded,
        };
        record.Message = job.Failure?.Message ?? (job.Errors.Count > 0 ? $"{job.Errors[0].Item}: {job.Errors[0].Message}" : null);
    }

    /// <summary>The jobs due at <paramref name="now"/>, in their order.</summary>
    public static IReadOnlyList<BackupJobDefinition> Due(IEnumerable<BackupJobDefinition> jobs, DateTime now, DateTime since) =>
        [.. jobs.Where(j => j.IsDue(now, since))];
}
