using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The crash session restore's file (user's request, 19 December 2026).</summary>
public sealed class SessionGuardTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static SessionSnapshot Snapshot(int pid, params string[] leftFolders) => new()
    {
        ProcessId = pid,
        Tabs = new Workspace { Left = [.. leftFolders.Select(f => new PanelSettings { Path = f })] },
        Jobs = [new SessionJob { Sources = ["/a/b.txt"], Target = "/c", Move = true }],
    };

    [Fact]
    public void A_session_left_by_a_program_that_ended_is_offered_once_and_a_clean_exit_leaves_nothing()
    {
        var first = new SessionGuard(_dir.Root);
        Assert.Null(first.Begin(100, _ => false)); // nothing before
        first.Save(Snapshot(100, "/home", "/tmp"));
        // the program is gone without End: the next start finds its session
        var second = new SessionGuard(_dir.Root);
        var crashed = second.Begin(200, _ => false);
        Assert.NotNull(crashed);
        Assert.Equal(["/home", "/tmp"], crashed!.Tabs.Left.Select(t => t.Path));
        Assert.True(crashed.Jobs[0].Move);
        Assert.NotEqual(default, crashed.Saved);

        second.End();
        Assert.False(File.Exists(second.FilePath));
        Assert.Null(new SessionGuard(_dir.Root).Begin(300, _ => false));
    }

    [Fact]
    public void A_second_copy_running_at_the_same_time_leaves_the_file_alone()
    {
        var running = new SessionGuard(_dir.Root);
        running.Begin(100, _ => false);
        running.Save(Snapshot(100, "/home"));
        var before = File.ReadAllText(running.FilePath);

        var second = new SessionGuard(_dir.Root);
        Assert.Null(second.Begin(200, pid => pid == 100));
        Assert.False(second.Active);
        second.Save(Snapshot(200, "/other"));
        second.End();
        Assert.Equal(before, File.ReadAllText(running.FilePath));
    }

    [Fact]
    public void A_damaged_file_offers_nothing_and_an_empty_session_is_not_offered()
    {
        File.WriteAllText(Path.Combine(_dir.Root, SessionGuard.FileName), "{ \"ProcessId\": 1, \"Tabs\": ");
        Assert.Null(new SessionGuard(_dir.Root).Begin(5, _ => false));

        var guard = new SessionGuard(_dir.Root);
        guard.Begin(6, _ => false); // wrote an empty session
        Assert.Null(new SessionGuard(_dir.Root).Begin(7, _ => false));
        Assert.False(SessionGuard.IsRunning(int.MaxValue - 7));
        Assert.True(SessionGuard.IsRunning(Environment.ProcessId));
    }

    [Fact]
    public void A_clean_exit_with_unfinished_transfers_keeps_only_them_for_the_next_start()
    {
        var first = new SessionGuard(_dir.Root);
        Assert.Null(first.Begin(100, _ => false));
        first.Save(Snapshot(100, "/home"));
        first.End([new SessionJob { Sources = ["/a/big.iso"], Target = "/d", Priority = NextCommander.Core.Operations.JobPriority.High }]);
        Assert.True(File.Exists(first.FilePath));
        Assert.False(first.Active);

        // the next start (even with the process id in use again) offers the jobs, not the tabs
        var second = new SessionGuard(_dir.Root);
        var kept = second.Begin(200, _ => true);
        Assert.NotNull(kept);
        Assert.True(kept!.CleanExit);
        Assert.Empty(kept.Tabs.Left);
        Assert.Equal(["/a/big.iso"], kept.Jobs.Single().Sources);
        Assert.Equal(NextCommander.Core.Operations.JobPriority.High, kept.Jobs[0].Priority);

        // a clean exit with nothing left deletes the file
        second.End([]);
        Assert.False(File.Exists(second.FilePath));
        Assert.Null(new SessionGuard(_dir.Root).Begin(300, _ => false));
    }
}
