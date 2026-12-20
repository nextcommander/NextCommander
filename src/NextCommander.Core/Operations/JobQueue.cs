namespace NextCommander.Core.Operations;

/// <summary>
/// Runs file jobs either immediately (in parallel) or through the background queue ("F2 = queue" / the queue window):
/// the queue starts its jobs in their order (High priority first, <see cref="FileJob.Priority"/>), up to
/// <see cref="MaxParallel"/> of them at a time (one by default) as long as their devices (<see cref="DevicesOf"/>) do not
/// overlap a running job's: jobs on the same device wait in their order (user's request, 20 December 2026). It keeps the
/// finished ones (<see cref="FinishedJobs"/>) until they are cleared.
/// </summary>
public sealed class JobQueue : IAsyncDisposable
{
    /// <summary>The finished jobs kept (the oldest go first).</summary>
    public const int MaxFinished = 100;

    /// <summary>The finished jobs that keep their records of what they did (<see cref="FileJob.ReleaseRecords"/>).</summary>
    public const int KeepRecords = 5;

    private readonly List<FileJob> _active = [];
    private readonly List<FileJob> _queued = [];
    private readonly HashSet<FileJob> _running = [];
    private readonly List<Task> _tasks = [];
    private readonly List<(FileJob Job, DateTime Finished)> _finished = [];
    private readonly Dictionary<FileJob, IReadOnlyCollection<string>> _devices = [];
    private long _speedLimit;
    private int _maxParallel = 1;
    private bool _disposed;

    public event EventHandler<FileJob>? JobStarted;

    public event EventHandler<FileJob>? JobFinished;

    public IReadOnlyList<FileJob> ActiveJobs
    {
        get
        {
            lock (_active)
            {
                return [.. _active];
            }
        }
    }

    /// <summary>The jobs of the queue: the running ones and those waiting, in the order they run (F2 Queue).</summary>
    public IReadOnlyList<FileJob> QueuedJobs
    {
        get
        {
            lock (_active)
            {
                return [.. _queued];
            }
        }
    }

    /// <summary>The jobs of the queue that ended (done, failed, cancelled), the newest first, with the time they ended.</summary>
    public IReadOnlyList<(FileJob Job, DateTime Finished)> FinishedJobs
    {
        get
        {
            lock (_active)
            {
                return [.. _finished];
            }
        }
    }

    /// <summary>Forgets one finished job.</summary>
    public void RemoveFinished(FileJob job)
    {
        lock (_active)
        {
            _finished.RemoveAll(f => ReferenceEquals(f.Job, job));
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Forgets the finished jobs (the queue window's "Clear finished").</summary>
    public void ClearFinished()
    {
        lock (_active)
        {
            _finished.Clear();
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The queue waits: the running jobs are paused and no other one starts.</summary>
    public bool IsPaused { get; private set; }

    /// <summary><see cref="MaxParallel"/> changed (the queue window's choice is kept in the settings).</summary>
    public event EventHandler? MaxParallelChanged;

    /// <summary>How many jobs of the queue run at the same time (1 to 3; 1: one after another).</summary>
    public int MaxParallel
    {
        get => _maxParallel;
        set
        {
            var changed = _maxParallel != Math.Clamp(value, 1, 3);
            _maxParallel = Math.Clamp(value, 1, 3);
            if (changed)
            {
                MaxParallelChanged?.Invoke(this, EventArgs.Empty);
            }
            ApplySpeedLimit();
            Pump();
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The devices a job works on (<see cref="JobDevices.Of"/>; replaceable for tests). Empty: the job runs alone.</summary>
    public Func<FileJob, IReadOnlyCollection<string>> DevicesOf { get; set; } = JobDevices.Of;

    /// <summary>The devices of a job of the queue as they were found when it was added (empty: not known or not queued).</summary>
    public IReadOnlyCollection<string> DevicesFor(FileJob job)
    {
        lock (_active)
        {
            return _devices.GetValueOrDefault(job) ?? [];
        }
    }

    /// <summary>
    /// Bytes per second for the whole queue (0: unlimited), shared by its running jobs; applied to them at once.
    /// </summary>
    public long SpeedLimit
    {
        get => Interlocked.Read(ref _speedLimit);
        set
        {
            Interlocked.Exchange(ref _speedLimit, Math.Max(0, value));
            ApplySpeedLimit();
        }
    }

    /// <summary>Each job of the queue gets its share of the limit (the running ones split it).</summary>
    private void ApplySpeedLimit()
    {
        var limit = SpeedLimit;
        int running;
        lock (_active)
        {
            running = Math.Max(1, _running.Count);
        }
        foreach (var job in QueuedJobs)
        {
            job.SpeedLimit.BytesPerSecond = limit <= 0 ? 0 : Math.Max(1, limit / running);
        }
    }

    /// <summary>The queue changed: a job added, started or finished, paused or resumed (any thread).</summary>
    public event EventHandler? QueueChanged;

    public void PauseQueue()
    {
        if (IsPaused)
        {
            return;
        }
        IsPaused = true;
        foreach (var job in QueuedJobs.Where(j => j.State == JobState.Running))
        {
            job.TogglePause();
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ResumeQueue()
    {
        if (!IsPaused)
        {
            return;
        }
        IsPaused = false;
        foreach (var job in QueuedJobs.Where(j => j.State == JobState.Paused))
        {
            job.TogglePause();
        }
        Pump();
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Pauses or resumes one running job of the queue (the others go on).</summary>
    public void TogglePause(FileJob job)
    {
        if (job.State is JobState.Running or JobState.Paused)
        {
            job.TogglePause();
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Whether a waiting job of the queue can move by <paramref name="delta"/> places among the waiting ones (the running
    /// jobs stay first; jobs started at once are not in the queue).
    /// </summary>
    public bool CanMove(FileJob job, int delta)
    {
        lock (_active)
        {
            var waiting = WaitingLocked();
            var index = waiting.IndexOf(job);
            // a job moves among the jobs of its priority; a higher place of another priority is reached by its priority
            return index >= 0 && delta != 0 && index + delta >= 0 && index + delta < waiting.Count
                && waiting[index + delta].Priority == job.Priority;
        }
    }

    /// <summary>Moves a waiting job up (negative) or down among the waiting jobs; false when it cannot move.</summary>
    public bool Move(FileJob job, int delta)
    {
        lock (_active)
        {
            var waiting = WaitingLocked();
            var index = waiting.IndexOf(job);
            if (index < 0 || delta == 0)
            {
                return false;
            }
            var target = Math.Clamp(index + delta, 0, waiting.Count - 1);
            while (target != index && waiting[target].Priority != job.Priority)
            {
                target += Math.Sign(index - target); // not past a job of another priority
            }
            if (target == index)
            {
                return false;
            }
            // the waiting jobs keep their places in the queue list; only their order among themselves changes
            var slots = waiting.Select(w => _queued.IndexOf(w)).ToList();
            waiting.RemoveAt(index);
            waiting.Insert(target, job);
            for (var i = 0; i < slots.Count; i++)
            {
                _queued[slots[i]] = waiting[i];
            }
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
        Pump(); // a job moved before another on its device may run now
        return true;
    }

    /// <summary>Gives a waiting job priority: it runs next (it takes the first waiting job's priority when that is higher).</summary>
    public bool MoveToFront(FileJob job)
    {
        lock (_active)
        {
            var waiting = WaitingLocked();
            var index = waiting.IndexOf(job);
            if (index <= 0)
            {
                return false;
            }
            if (waiting[0].Priority < job.Priority)
            {
                job.Priority = waiting[0].Priority;
            }
            waiting.RemoveAt(index);
            waiting.Insert(0, job);
            WriteWaitingLocked(waiting);
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
        Pump();
        return true;
    }

    /// <summary>A waiting job can get the priority one step higher (negative) or lower (positive).</summary>
    public bool CanChangePriority(FileJob job, int delta)
    {
        lock (_active)
        {
            var target = (int)job.Priority + Math.Sign(delta);
            return delta != 0 && WaitingLocked().Contains(job) && target >= (int)JobPriority.High && target <= (int)JobPriority.Low;
        }
    }

    /// <summary>
    /// Changes the priority of a waiting job: it goes after the waiting jobs of its new priority (the last of them), before
    /// the lower ones. A running job keeps its place (the value is only noted).
    /// </summary>
    public void SetPriority(FileJob job, JobPriority priority)
    {
        lock (_active)
        {
            job.Priority = priority;
            var waiting = WaitingLocked();
            if (waiting.Remove(job))
            {
                waiting.Insert(InsertIndex(waiting, priority), job);
                WriteWaitingLocked(waiting);
            }
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
        Pump();
    }

    /// <summary>Raises (negative) or lowers (positive) a waiting job's priority by a step; false when it cannot.</summary>
    public bool ChangePriority(FileJob job, int delta)
    {
        if (!CanChangePriority(job, delta))
        {
            return false;
        }
        SetPriority(job, (JobPriority)((int)job.Priority + Math.Sign(delta)));
        return true;
    }

    /// <summary>Where a job of this priority goes among the waiting ones: after every job of the same or a higher priority.</summary>
    private static int InsertIndex(List<FileJob> waiting, JobPriority priority)
    {
        var index = waiting.FindIndex(w => w.Priority > priority);
        return index < 0 ? waiting.Count : index;
    }

    /// <summary>The waiting jobs keep their places in the queue list; only their order among themselves changes.</summary>
    private void WriteWaitingLocked(List<FileJob> waiting)
    {
        var slots = _queued.Select((j, i) => (j, i)).Where(x => x.j.State == JobState.Pending && !_running.Contains(x.j)).Select(x => x.i).ToList();
        for (var i = 0; i < slots.Count && i < waiting.Count; i++)
        {
            _queued[slots[i]] = waiting[i];
        }
    }

    /// <summary>The place of a waiting job among the waiting ones (1: runs next), 0 when it is not waiting.</summary>
    public int PlaceOf(FileJob job)
    {
        lock (_active)
        {
            return WaitingLocked().IndexOf(job) + 1;
        }
    }

    /// <summary>The jobs of the queue that have not started, in the order they run.</summary>
    private List<FileJob> WaitingLocked() => [.. _queued.Where(j => j.State == JobState.Pending && !_running.Contains(j))];

    /// <summary>Takes a job out of the queue: a waiting one never runs, a running one is cancelled.</summary>
    public void Remove(FileJob job)
    {
        bool waiting;
        lock (_active)
        {
            waiting = WaitingLocked().Contains(job);
            if (waiting)
            {
                _queued.Remove(job);
                _devices.Remove(job);
            }
        }
        if (waiting)
        {
            job.CancelBeforeStart();
            Untrack(job);
        }
        else
        {
            job.Cancel();
            if (job.State == JobState.Paused)
            {
                job.TogglePause(); // a paused job sees the cancellation once it goes on
            }
        }
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Starts the job right away and returns when it finishes.</summary>
    public Task RunAsync(FileJob job)
    {
        Track(job);
        return Task.Run(async () =>
        {
            try
            {
                await job.RunAsync().ConfigureAwait(false);
            }
            finally
            {
                Untrack(job);
            }
        });
    }

    /// <summary>Adds the job to the queue; it starts when its turn comes.</summary>
    public void Enqueue(FileJob job)
    {
        IReadOnlyCollection<string> devices;
        try
        {
            devices = DevicesOf(job);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            devices = []; // not known: the job runs alone
        }
        Track(job);
        lock (_active)
        {
            var waiting = WaitingLocked();
            _devices[job] = devices;
            _queued.Add(job);
            // a job of a higher priority goes before the lower ones already waiting
            waiting.Insert(InsertIndex(waiting, job.Priority), job);
            WriteWaitingLocked(waiting);
        }
        ApplySpeedLimit();
        Pump();
        QueueChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Starts the waiting jobs that may run now (not while paused): in their order, while fewer than
    /// <see cref="MaxParallel"/> run, each only when its devices overlap neither a running job's nor an earlier waiting
    /// job's (so a job never overtakes another on its device). With one at a time this is the plain order.
    /// </summary>
    private void Pump()
    {
        var started = new List<FileJob>();
        lock (_active)
        {
            if (!_disposed && !IsPaused)
            {
                foreach (var next in PickLocked())
                {
                    _running.Add(next);
                    started.Add(next);
                }
            }
            foreach (var job in started)
            {
                _tasks.Add(Task.Run(() => RunQueuedAsync(job)));
            }
        }
        if (started.Count > 0)
        {
            ApplySpeedLimit();
        }
    }

    /// <summary>The waiting jobs to start now (see <see cref="Pump"/>).</summary>
    private List<FileJob> PickLocked()
    {
        var picked = new List<FileJob>();
        var taken = new List<IReadOnlyCollection<string>>(_running.Select(j => _devices.GetValueOrDefault(j) ?? []));
        foreach (var job in WaitingLocked())
        {
            if (_running.Count + picked.Count >= _maxParallel)
            {
                break;
            }
            var devices = _devices.GetValueOrDefault(job) ?? [];
            if (!taken.Any(t => JobDevices.Overlap(t, devices)))
            {
                picked.Add(job);
            }
            taken.Add(devices); // started or waiting: the later jobs on its devices wait behind it
        }
        return picked;
    }

    private async Task RunQueuedAsync(FileJob job)
    {
        try
        {
            QueueChanged?.Invoke(this, EventArgs.Empty);
            await job.RunAsync().ConfigureAwait(false);
        }
        finally
        {
            lock (_active)
            {
                _queued.Remove(job);
                _running.Remove(job);
                _devices.Remove(job);
                _finished.Insert(0, (job, DateTime.Now));
                if (_finished.Count > MaxFinished)
                {
                    _finished.RemoveAt(_finished.Count - 1);
                }
                if (_finished.Count > KeepRecords)
                {
                    // its record of every file copied was used when it ended (undo, tags); a copy of a million files
                    // kept it among the last 100 jobs (memory audit, 4 December 2026)
                    _finished[KeepRecords].Job.ReleaseRecords();
                }
                _tasks.RemoveAll(t => t.IsCompleted);
            }
            Untrack(job);
            ApplySpeedLimit();
            Pump();
            QueueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task[] tasks;
        lock (_active)
        {
            _disposed = true;
            tasks = [.. _tasks];
        }
        foreach (var job in ActiveJobs)
        {
            job.Cancel();
            if (job.State == JobState.Paused)
            {
                job.TogglePause();
            }
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private void Track(FileJob job)
    {
        lock (_active)
        {
            _active.Add(job);
        }
        JobStarted?.Invoke(this, job);
    }

    private void Untrack(FileJob job)
    {
        lock (_active)
        {
            _active.Remove(job);
        }
        JobFinished?.Invoke(this, job);
    }
}
