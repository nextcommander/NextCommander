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
        var text = jobs == 0
            ? L.T("NextCommander did not close properly last time. Open its tabs again?")
            : Format("NextCommander did not close properly last time. Open its tabs again and queue the {0} unfinished copies again?", jobs);
        Notice = new NoticeMessage(text, L.T("Restore"), "nc_RestoreSession") { SecondText = L.T("Dismiss"), SecondCommand = "nc_DismissSession" };
    }

    /// <summary>The session now.</summary>
    internal SessionSnapshot CaptureSession()
    {
        var jobs = _jobs.ActiveJobs.Concat(_jobs.QueuedJobs).OfType<CopyMoveJob>()
            .Where(j => j.State is JobState.Pending or JobState.Running or JobState.Paused)
            .Select(j => new SessionJob { Sources = [.. j.Sources.Select(s => s.Path.ToString())], Target = j.TargetDirectory.ToString(), Move = j.IsMove })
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

    /// <summary>A clean exit: the session file goes.</summary>
    public void EndSession()
    {
        _sessionTimer?.Stop();
        _session?.End();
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
        await OpenWorkspaceAsync(crashed.Tabs);
        LeftSide.RestoreSplit((SideSplit)crashed.LeftSplit, crashed.LeftSecond);
        RightSide.RestoreSplit((SideSplit)crashed.RightSplit, crashed.RightSecond);
        var queued = 0;
        foreach (var saved in crashed.Jobs)
        {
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
                continue;
            }
            // a copy cut off by the crash goes on where it stopped
            var options = new CopyOptions { CopyFileLinksAsLinks = _settings.CopyFileLinksAsLinks, Verify = _settings.VerifyCopy, ResumePartial = true };
            var job = new CopyMoveJob(_registry, sources, target, saved.Move, Configured(options)) { Interaction = new Services.UiJobInteraction(_dialogs) };
            await RunJobAsync(job, queue: true, source: null, sources);
            queued++;
        }
        if (crashed.Jobs.Count > 0 && queued < crashed.Jobs.Count)
        {
            await _dialogs.ShowMessageAsync("Restore the session", queued == 0
                ? "The unfinished copies were not queued again: their files are no longer there."
                : Format("{0} of the {1} unfinished copies were queued again; the files of the others are no longer there.", queued, crashed.Jobs.Count));
        }
        SaveSession();
    }
}
