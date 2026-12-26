using System.Text.Json;
using Avalonia.Threading;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The crash session restore (user's request, 19 December 2026): the session (tabs, split sides, the copies and moves
/// not ended) is kept in session.json of the settings folder every <see cref="SessionSaveInterval"/> and when a job
/// starts or ends; a clean exit deletes it (<see cref="EndSession"/>). After a start that finds the file of a program that
/// ended without closing, a strip offers it again: <c>nc_RestoreSession</c> opens the tabs and queues the jobs again.
/// A clean exit that leaves copies or moves unfinished keeps them in the same file (<see cref="SessionSnapshot.CleanExit"/>),
/// offered by the same strip as "Continue / Discard" and queued again by the same code (user's request, 20 December 2026).
/// </summary>
public partial class MainWindowViewModel
{
    private SessionGuard? _session;
    private DispatcherTimer? _sessionTimer;

    /// <summary>The session found after a crash, until it is restored or dismissed.</summary>
    public SessionSnapshot? CrashedSession { get; private set; }

    /// <summary>How often the session is saved while the program runs.</summary>
    public static TimeSpan SessionSaveInterval { get; set; } = TimeSpan.FromSeconds(20);

    private void RegisterSessionCommands(CommandRegistry c)
    {
        c.Register("nc_RestoreSession", "Restore the tabs and unfinished copies of the session that ended without closing", _ => RestoreSessionAsync());
        c.Register("nc_DismissSession", "Forget the session that ended without closing", _ =>
        {
            CrashedSession = null;
            Notice = null;
            return Task.CompletedTask;
        });
    }

    /// <summary>At the start: takes session.json of the settings folder over and starts saving the session.</summary>
    public void StartSession(string directory, Func<int, bool>? isRunning = null)
    {
        _session = new SessionGuard(directory);
        CrashedSession = _session.Begin(Environment.ProcessId, isRunning);
        if (!_session.Active)
        {
            return;
        }
        if (CrashedSession is not null)
        {
            Serilog.Log.Warning("The previous session ended without closing ({Saved:u}): offered again", CrashedSession.Saved);
        }
        _jobs.JobStarted += (_, _) => Dispatcher.UIThread.Post(SaveSession);
        _jobs.JobFinished += (_, _) => Dispatcher.UIThread.Post(SaveSession);
        _jobs.QueueChanged += (_, _) => Dispatcher.UIThread.Post(SaveSession);
        _sessionTimer = new DispatcherTimer { Interval = SessionSaveInterval };
        _sessionTimer.Tick += (_, _) => SaveSession();
        _sessionTimer.Start();
        SaveSession();
    }

    /// <summary>The strip offering the crashed session (after the window is shown).</summary>
    public void OfferSessionRestore()
    {
        if (CrashedSession is not { } crashed)
        {
            return;
        }
        var jobs = crashed.Jobs.Count;
        if (crashed.CleanExit)
        {
            // a normal exit with transfers not done: only they are offered, they continue where they stopped
            var unfinished = jobs == 1
                ? L.T("1 transfer was not finished when NextCommander closed. Continue it?")
                : Format("{0} transfers were not finished when NextCommander closed. Continue them?", jobs);
            Notice = new NoticeMessage(unfinished, L.T("Continue"), "nc_RestoreSession") { SecondText = L.T("Discard"), SecondCommand = "nc_DismissSession" };
            return;
        }
        var text = jobs == 0
            ? L.T("NextCommander did not close properly last time. Open its tabs again?")
            : Format("NextCommander did not close properly last time. Open its tabs again and queue the {0} unfinished jobs again?", jobs);
        Notice = new NoticeMessage(text, L.T("Restore"), "nc_RestoreSession") { SecondText = L.T("Dismiss"), SecondCommand = "nc_DismissSession" };
    }

    /// <summary>The session now.</summary>
    internal SessionSnapshot CaptureSession()
    {
        // a queued job is active too; every kind is kept (user's request, 20 December 2026), copies and moves as before
        var jobs = _jobs.ActiveJobs.Concat(_jobs.QueuedJobs).Distinct()
            .Where(j => j.State is JobState.Pending or JobState.Running or JobState.Paused)
            .Select(j => j is CopyMoveJob copy
                ? new SessionJob { Sources = [.. copy.Sources.Select(s => s.Path.ToString())], Target = copy.TargetDirectory.ToString(), Move = copy.IsMove, Priority = copy.Priority }
                : DescribeJob(j))
            .OfType<SessionJob>()
            .ToList();
        return new SessionSnapshot
        {
            ProcessId = Environment.ProcessId,
            Tabs = CaptureWorkspace("session"),
            LeftSplit = LeftSide.SecondPane is null ? 0 : (int)LeftSide.Split,
            LeftSecond = LeftSide.SecondPane is { } l ? LeftSide.Tabs.IndexOf(l) : -1,
            RightSplit = RightSide.SecondPane is null ? 0 : (int)RightSide.Split,
            RightSecond = RightSide.SecondPane is { } r ? RightSide.Tabs.IndexOf(r) : -1,
            Jobs = jobs,
        };
    }

    internal void SaveSession()
    {
        if (_session is { Active: true } session)
        {
            session.Save(CaptureSession());
        }
    }

    /// <summary>A clean exit: the session file goes, or keeps the copies and moves not finished for the next start.</summary>
    public void EndSession()
    {
        _sessionTimer?.Stop();
        if (_session is { Active: true } session)
        {
            session.End(CaptureSession().Jobs);
        }
    }

    /// <summary>nc_RestoreSession: the crashed session's tabs and split sides, then its jobs queued again (items no longer there left out).</summary>
    public async Task RestoreSessionAsync()
    {
        if (CrashedSession is not { } crashed)
        {
            return;
        }
        CrashedSession = null;
        Notice = null;
        if (!crashed.CleanExit)
        {
            // after a normal exit the tabs came back with the settings
            await OpenWorkspaceAsync(crashed.Tabs);
            LeftSide.RestoreSplit((SideSplit)crashed.LeftSplit, crashed.LeftSecond);
            RightSide.RestoreSplit((SideSplit)crashed.RightSplit, crashed.RightSecond);
        }
        var queued = 0;
        // deleting for good again is asked once for all such jobs
        var forGood = crashed.Jobs.Where(DeletesForGood).ToList();
        if (forGood.Count > 0 && !await _dialogs.ConfirmAsync("Restore the session",
            Format("Delete for good again? {0}", string.Join(", ", forGood.Select(j => j.Title ?? j.Kind))), "Delete"))
        {
            crashed.Jobs.RemoveAll(forGood.Contains);
        }
        var left = new List<string>();
        foreach (var saved in crashed.Jobs)
        {
            if (saved.Kind == "backup")
            {
                // a backup runs again through its job's definition (planned anew, recorded in its history)
                var name = saved.Data?.Deserialize<NameData>(s_sessionJson)?.Name;
                if (_settings.BackupJobs.FirstOrDefault(b => b.Name == name) is { } backup)
                {
                    _ = RunBackupAsync(backup, scheduled: false);
                    queued++;
                }
                else
                {
                    left.Add(saved.Title ?? saved.Kind);
                }
                continue;
            }
            if (saved.Kind is not null)
            {
                if (await RebuildJobAsync(saved) is { } rebuilt)
                {
                    await RunJobAsync(rebuilt.Job, queue: true, source: null, rebuilt.Sources);
                    queued++;
                }
                else
                {
                    left.Add(saved.Title ?? saved.Kind);
                }
                continue;
            }
            if (!VfsPath.TryParse(saved.Target, out var target) || target is null)
            {
                continue;
            }
            var sources = new List<VfsEntry>();
            foreach (var text in saved.Sources)
            {
                if (!VfsPath.TryParse(text, out var path) || path is null)
                {
                    continue;
                }
                try
                {
                    if (await _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None) is { } entry)
                    {
                        sources.Add(entry);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    // gone or out of reach: a move that was done already
                }
            }
            if (sources.Count == 0)
            {
                left.Add(saved.Move ? L.T("Move") : L.T("Copy"));
                continue;
            }
            // a copy cut off by the crash goes on where it stopped
            var options = new CopyOptions { CopyFileLinksAsLinks = _settings.CopyFileLinksAsLinks, Verify = _settings.VerifyCopy, ResumePartial = true };
            var job = new CopyMoveJob(_registry, sources, target, saved.Move, Configured(options))
            {
                Interaction = new Services.UiJobInteraction(_dialogs),
                Priority = saved.Priority,
            };
            await RunJobAsync(job, queue: true, source: null, sources);
            queued++;
        }
        if (crashed.Jobs.Count > 0 && queued < crashed.Jobs.Count)
        {
            await _dialogs.ShowMessageAsync("Restore the session", queued == 0
                ? L.T("The unfinished jobs were not queued again: their files are no longer there (or a password was not given).") + "\n" + string.Join("\n", left)
                : Format("{0} of the {1} unfinished jobs were queued again; the files of the others are no longer there (or a password was not given):", queued, crashed.Jobs.Count)
                    + "\n" + string.Join("\n", left));
        }
        SaveSession();
    }
}
