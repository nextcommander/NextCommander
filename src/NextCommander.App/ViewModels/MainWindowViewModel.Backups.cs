using NextCommander.Core.Backup;
using NextCommander.Core.Commands;
using NextCommander.Core.Formatting;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Backup jobs (Tools > Backups...; user's request, 20 December 2026): folders mirrored or backed up to any place on a
/// schedule or by hand. While the program runs, the due jobs are looked for every minute and run one at a time through
/// the job queue (a time missed while it was closed is made up for once after the start); a scheduled run that fails
/// shows the strip. <c>nc_Backups</c> opens the window the main window makes (<see cref="BackupsRequested"/>).
/// </summary>
public partial class MainWindowViewModel
{
    private BackupRunner? _backupRunner;
    private CancellationTokenSource? _backupCts;
    private readonly DateTime _backupsSince = DateTime.Now;

    /// <summary>nc_Backups: the main window opens the backups window.</summary>
    public event EventHandler? BackupsRequested;

    /// <summary>A job was added, changed, deleted, started or ended (the window shows it again).</summary>
    public event EventHandler? BackupsChanged;

    /// <summary>How long after the start the first look begins (tests: zero).</summary>
    public TimeSpan BackupStartDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The pause between two looks for due jobs.</summary>
    public TimeSpan BackupInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The running loop (tests wait for it).</summary>
    public Task? BackupScheduling { get; private set; }

    /// <summary>Tests: the time instead of the clock.</summary>
    internal Func<DateTime>? BackupClockOverride { get; set; }

    private DateTime BackupNow => BackupClockOverride?.Invoke() ?? DateTime.Now;

    /// <summary>The backup jobs of the settings.</summary>
    public IReadOnlyList<BackupJobDefinition> BackupJobs => _settings.BackupJobs;

    /// <summary>Runs the jobs through the job queue, one at a time.</summary>
    internal BackupRunner BackupRunner
    {
        get
        {
            if (_backupRunner is null)
            {
                _backupRunner = new BackupRunner(_registry, job => _jobs.RunAsync(job));
                _backupRunner.Started += (_, _) => RaiseBackupsChanged();
            }
            return _backupRunner;
        }
    }

    private void RegisterBackupCommands(CommandRegistry c)
    {
        c.Register("nc_Backups", "Backup jobs: folders mirrored or backed up to another place on a schedule or by hand", _ =>
        {
            BackupsRequested?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        });
        c.Register("nc_RunBackup", "Run a backup job now (parameter: its name)", RunBackupByNameAsync);
    }

    /// <summary>The next time a job runs by itself (now when it is due), or null for a manual one.</summary>
    public DateTime? NextBackupRun(BackupJobDefinition job) => job.NextRun(BackupNow, _backupsSince);

    /// <summary>Whether a job is running (or waiting for the one running).</summary>
    public bool IsBackupRunning(BackupJobDefinition job) => _backupRunner?.IsRunning(job) == true;

    private async Task RunBackupByNameAsync(string? name)
    {
        var job = _settings.BackupJobs.FirstOrDefault(j => string.Equals(j.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (job is null)
        {
            await _dialogs.ShowMessageAsync("Backups", string.IsNullOrWhiteSpace(name)
                ? L.T("Which backup job? Give its name, e.g. nc_RunBackup Documents.")
                : Format("There is no backup job named \"{0}\".", name.Trim()));
            return;
        }
        await RunBackupAsync(job, scheduled: false);
    }

    /// <summary>Runs a job now (after the one running); the outcome is kept in its history. Null: it runs already.</summary>
    public async Task<BackupRunRecord?> RunBackupAsync(BackupJobDefinition job, bool scheduled)
    {
        var record = await BackupRunner.RunAsync(job, BackupNow, scheduled);
        if (record is null)
        {
            return null;
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            SaveSettings();
            RaiseBackupsChanged();
            if (record.IsProblem && scheduled)
            {
                Notice = new NoticeMessage(Format("The backup \"{0}\" failed: {1}", job.Name, record.Message ?? record.Outcome.ToString()),
                    L.T("Backups..."), "nc_Backups");
            }
        });
        Serilog.Log.Information("Backup {Name}: {Outcome}, {Copied} copied, {Deleted} deleted, {Versioned} versioned, {Bytes} bytes",
            job.Name, record.Outcome, record.Copied, record.Deleted, record.Versioned, record.Bytes);
        return record;
    }

    /// <summary>Adds a job, or puts <paramref name="edited"/> in the place of <paramref name="original"/>.</summary>
    public void SaveBackupJob(BackupJobDefinition? original, BackupJobDefinition edited)
    {
        var index = original is null ? -1 : _settings.BackupJobs.IndexOf(original);
        if (index >= 0)
        {
            // the schedule counts from the change: a time before it is not made up for
            if (original!.Schedule != edited.Schedule || original.At != edited.At || original.Day != edited.Day)
            {
                edited.Created = BackupNow;
            }
            _settings.BackupJobs[index] = edited;
        }
        else
        {
            edited.Created ??= BackupNow;
            _settings.BackupJobs.Add(edited);
        }
        SaveSettings();
        ApplyBackupSchedule();
        RaiseBackupsChanged();
    }

    /// <summary>Deletes a job (its target and versions stay).</summary>
    public void DeleteBackupJob(BackupJobDefinition job)
    {
        if (_settings.BackupJobs.Remove(job))
        {
            SaveSettings();
            ApplyBackupSchedule();
            RaiseBackupsChanged();
        }
    }

    /// <summary>The folder tree from <paramref name="current"/> (else the active panel's folder); null: cancelled.</summary>
    internal async Task<string?> PickBackupFolderAsync(Avalonia.Controls.Window owner, string? current, string title)
    {
        var panel = ActivePanel;
        var start = VfsPath.TryParse(current?.Trim(), out var path) && path is not null ? path : panel.CurrentPath;
        if (start is null)
        {
            return null;
        }
        var dialog = new Views.Dialogs.TreeDialog(title) { Commands = TreeCommandAsync, Drives = FixedDriveRoots };
        var shown = dialog.ShowDialog(owner);
        await dialog.InitializeAsync(start, p => panel.ListSubdirectoriesAsync(p, max: 5000));
        await shown;
        return dialog.Result?.ToString();
    }

    private void RaiseBackupsChanged() =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => BackupsChanged?.Invoke(this, EventArgs.Empty));

    /// <summary>Starts the loop while a job has a schedule, stops it otherwise (at the start and after a change).</summary>
    public void ApplyBackupSchedule()
    {
        ApplyBackupWhileClosed(); // the system task and the strip of the runs made while the program was closed
        var scheduled = _settings.BackupJobs.Any(j => j.Schedule != BackupSchedule.Manual);
        if (scheduled == (_backupCts is not null))
        {
            return;
        }
        _backupCts?.Cancel();
        _backupCts = null;
        if (!scheduled)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _backupCts = cts;
        BackupScheduling = BackupLoopAsync(cts.Token);
    }

    /// <summary>Stops the loop (on exit).</summary>
    public void StopBackupSchedule()
    {
        _backupCts?.Cancel();
        _backupCts = null;
    }

    private async Task BackupLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(BackupStartDelay, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                await RunDueBackupsAsync();
                await Task.Delay(BackupInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>One look: the jobs due now, one after the other.</summary>
    internal async Task RunDueBackupsAsync()
    {
        foreach (var job in BackupRunner.Due(_settings.BackupJobs, BackupNow, _backupsSince))
        {
            if (!IsBackupRunning(job))
            {
                await RunBackupAsync(job, scheduled: true);
            }
        }
    }

    /// <summary>A run's outcome in a few words ("12 files copied, 3.4 MB" / "Failed: ...").</summary>
    public static string BackupSummary(BackupRunRecord run) => run.Outcome switch
    {
        BackupOutcome.NothingToDo => L.T("Nothing to do: the target was up to date."),
        BackupOutcome.Cancelled => L.T("Stopped."),
        BackupOutcome.Failed => Format("Failed: {0}", run.Message ?? string.Empty),
        _ => Format("{0} copied ({1}), {2} deleted, {3} kept as versions", run.Copied, SizeFormatter.Human(run.Bytes), run.Deleted, run.Versioned)
            + (run.Errors > 0 ? " · " + Format("{0} errors", run.Errors) : string.Empty),
    };
}
