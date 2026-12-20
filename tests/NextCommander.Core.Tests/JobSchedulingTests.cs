using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>The queue's priorities and its parallel jobs by device (user's request, 20 December 2026).</summary>
public sealed class JobSchedulingTests
{
    /// <summary>A job that runs until it is let go, on the devices it is given.</summary>
    private sealed class FakeJob(string name, params string[] devices) : FileJob(name)
    {
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string[] Devices { get; } = devices;

        public Task Started => _started.Task;

        public void Finish() => _done.TrySetResult();

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            _started.TrySetResult();
            await _done.Task.WaitAsync(ct);
        }
    }

    private static JobQueue Queue(int parallel) => new() { MaxParallel = parallel, DevicesOf = j => ((FakeJob)j).Devices };

    private static async Task WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(10);
        }
    }

    /// <summary>A moment for a job that should not start to show that it does not.</summary>
    private static Task Settle() => Task.Delay(100);

    [Fact]
    public async Task Jobs_on_the_same_device_wait_for_each_other()
    {
        await using var queue = Queue(2);
        var a = new FakeJob("a", "disk1");
        var b = new FakeJob("b", "disk1", "disk2");
        queue.Enqueue(a);
        queue.Enqueue(b);
        await a.Started;
        await Settle();
        Assert.Equal(JobState.Pending, b.State);
        a.Finish();
        await b.Started;
        b.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public async Task Jobs_on_different_devices_run_at_the_same_time_up_to_the_limit()
    {
        await using var queue = Queue(2);
        var a = new FakeJob("a", "disk1");
        var b = new FakeJob("b", "disk2");
        var c = new FakeJob("c", "disk3");
        queue.Enqueue(a);
        queue.Enqueue(b);
        queue.Enqueue(c);
        await a.Started;
        await b.Started;
        await Settle();
        Assert.Equal(JobState.Pending, c.State); // two at a time
        Assert.Equal(["disk2"], queue.DevicesFor(b));
        b.Finish();
        await c.Started;
        a.Finish();
        c.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public async Task A_job_never_overtakes_a_waiting_job_on_its_device()
    {
        await using var queue = Queue(3);
        var a = new FakeJob("a", "disk1");
        var b = new FakeJob("b", "disk1", "server"); // waits for a
        var c = new FakeJob("c", "server"); // waits for b, which came first
        var d = new FakeJob("d", "disk2"); // free: runs
        foreach (var job in new[] { a, b, c, d })
        {
            queue.Enqueue(job);
        }
        await a.Started;
        await d.Started;
        await Settle();
        Assert.Equal(JobState.Pending, b.State);
        Assert.Equal(JobState.Pending, c.State);
        a.Finish();
        await b.Started;
        await Settle();
        Assert.Equal(JobState.Pending, c.State);
        b.Finish();
        await c.Started;
        c.Finish();
        d.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public async Task A_job_on_unknown_devices_runs_alone()
    {
        await using var queue = Queue(3);
        var a = new FakeJob("a", "disk1");
        var unknown = new FakeJob("unknown");
        var c = new FakeJob("c", "disk2");
        queue.Enqueue(a);
        queue.Enqueue(unknown);
        queue.Enqueue(c);
        await a.Started;
        await Settle();
        Assert.Equal(JobState.Pending, unknown.State);
        Assert.Equal(JobState.Pending, c.State); // behind the unknown one
        a.Finish();
        await unknown.Started;
        await Settle();
        Assert.Equal(JobState.Pending, c.State);
        unknown.Finish();
        await c.Started;
        c.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public async Task One_at_a_time_runs_the_jobs_one_after_another_whatever_their_devices()
    {
        await using var queue = Queue(1);
        var a = new FakeJob("a", "disk1");
        var b = new FakeJob("b", "disk2");
        queue.Enqueue(a);
        queue.Enqueue(b);
        await a.Started;
        await Settle();
        Assert.Equal(JobState.Pending, b.State);
        a.Finish();
        await b.Started;
        b.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public async Task Waiting_jobs_start_by_priority_and_can_be_raised_lowered_and_put_first()
    {
        await using var queue = Queue(1);
        var running = new FakeJob("running", "disk1");
        queue.Enqueue(running);
        await running.Started;
        var low = new FakeJob("low", "disk1") { Priority = JobPriority.Low };
        var normal = new FakeJob("normal", "disk1");
        var high = new FakeJob("high", "disk1") { Priority = JobPriority.High };
        queue.Enqueue(low);
        queue.Enqueue(normal);
        queue.Enqueue(high);
        string[] Waiting() => [.. queue.QueuedJobs.Where(j => j.State == JobState.Pending).Select(j => j.Title)];
        Assert.Equal(["high", "normal", "low"], Waiting());

        // a job moves only among the jobs of its priority; its priority takes it past the others
        Assert.False(queue.CanMove(normal, -1));
        Assert.True(queue.CanChangePriority(low, -1));
        Assert.False(queue.CanChangePriority(high, -1));
        Assert.False(queue.CanChangePriority(running, 1)); // a running job keeps its place
        Assert.True(queue.ChangePriority(low, -1));
        Assert.Equal(JobPriority.Normal, low.Priority);
        Assert.Equal(["high", "normal", "low"], Waiting()); // the last of the normal ones
        Assert.True(queue.CanMove(low, -1));
        Assert.True(queue.ChangePriority(normal, 1));
        Assert.Equal(["high", "low", "normal"], Waiting());

        // put first: it takes the first job's priority
        Assert.True(queue.MoveToFront(normal));
        Assert.Equal(JobPriority.High, normal.Priority);
        Assert.Equal(["normal", "high", "low"], Waiting());

        running.Finish();
        await normal.Started;
        normal.Finish();
        await high.Started;
        high.Finish();
        await low.Started;
        low.Finish();
        await WaitUntil(() => queue.QueuedJobs.Count == 0);
    }

    [Fact]
    public void The_devices_of_places_are_their_volume_or_server()
    {
        Assert.Equal("sftp://host.example", JobDevices.KeyOf(VfsPath.Parse("sftp://me@Host.example:2222/home/x")));
        Assert.Equal(JobDevices.KeyOf(VfsPath.Parse("ftp://a@srv/one")), JobDevices.KeyOf(VfsPath.Parse("ftp://b@srv:21/two")));
        var root = OperatingSystem.IsWindows() ? @"C:\" : "/";
        Assert.NotNull(JobDevices.DefaultVolumeOf(Path.Combine(root, "some", "folder")));
        Assert.True(JobDevices.Overlap(["a"], []));
        Assert.False(JobDevices.Overlap(["a"], ["b"]));
        Assert.Equal("?", JobDevices.Describe([]));
    }
}
