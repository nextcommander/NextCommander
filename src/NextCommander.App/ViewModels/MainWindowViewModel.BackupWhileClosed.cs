using NextCommander.Core.Backup;
using NextCommander.Core.Config;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The backup jobs while the program is closed (user's request, 20 December 2026): the system task <c>--backup</c> is
/// put in place while a scheduled job has <see cref="BackupJobDefinition.RunWhileClosed"/> and taken away otherwise
/// (<see cref="Services.BackupWhileClosed"/>); the runs it made are told by the strip at the next start.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Tests: puts the system task in place or takes it away instead of <see cref="Services.BackupWhileClosed.Register"/>.</summary>
    internal Func<bool, bool>? BackupTaskOverride { get; set; }

    /// <summary>The running change of the system task (tests wait for it).</summary>
    public Task? BackupTaskChange { get; private set; }

    private void ApplyBackupWhileClosed()
    {
        TellBackupsWhileClosed();
        ApplyBackupTask();
    }

    /// <summary>The strip: "2 backups ran while NextCommander was closed. 1 failed." with Backups... (once).</summary>
    private void TellBackupsWhileClosed()
    {
        var state = _settings.BackupTask;
        if (state.RanWhileClosed <= 0)
        {
            return;
        }
        var text = (state.RanWhileClosed, state.FailedWhileClosed) switch
        {
            (1, 0) => L.T("A backup ran while NextCommander was closed."),
            (1, _) => L.T("A backup ran while NextCommander was closed and failed."),
            (var n, 0) => Format("{0} backups ran while NextCommander was closed.", n),
            (var n, var failed) => Format("{0} backups ran while NextCommander was closed; {1} failed.", n, failed),
        };
        Notice = new NoticeMessage(text, L.T("Backups..."), "nc_Backups");
        state.RanWhileClosed = 0;
        state.FailedWhileClosed = 0;
        SaveSettings();
    }

    /// <summary>The system task as the jobs say (in the background); made again when the program moved or it nears its end.</summary>
    private void ApplyBackupTask()
    {
        var state = _settings.BackupTask;
        var on = BackupClosedRuns.Wanted(_settings.BackupJobs);
        var command = on ? Services.BackupWhileClosed.Command() is { } parts ? ProgramTask.Backup.CommandText(parts) : null : null;
        if ((command == state.TaskCommand && !(on && ProgramTask.NeedsRenewal(state.TaskEnds, DateTime.Now))) || (on && command is null))
        {
            return; // in place (and not near its end), or nothing to take away
        }
        var register = BackupTaskOverride ?? Services.BackupWhileClosed.Register;
        var ends = on ? Services.SystemTasks.EndOfNewTask(DateTime.Now) : null;
        BackupTaskChange = Task.Run(() => register(on)).ContinueWith(t =>
        {
            if (t.Result)
            {
                state.TaskCommand = command;
                state.TaskEnds = ends;
                SaveSettings();
            }
            else
            {
                Notice = new NoticeMessage(L.T("The system task of the backup jobs could not be set up: they run only while the program runs."));
            }
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
}
