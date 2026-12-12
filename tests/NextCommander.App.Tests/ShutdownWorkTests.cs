using NextCommander.App.Services;

namespace NextCommander.App.Tests;

/// <summary>Quitting does not wait long for connections that do not close (user's report, 13 December 2026: force quit twice).</summary>
public sealed class ShutdownWorkTests
{
    [Fact]
    public void A_close_that_hangs_does_not_hold_the_quit()
    {
        var closed = 0;
        var started = DateTime.UtcNow;
        var done = ShutdownWork.CloseAll(
        [
            ("never", () => new TaskCompletionSource().Task), // a server that never answers
            ("quick", () => { Interlocked.Increment(ref closed); return Task.CompletedTask; }),
            ("failing", () => throw new IOException("gone")),
        ], TimeSpan.FromMilliseconds(300));
        Assert.False(done);
        Assert.Equal(1, closed);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Closes_that_end_are_waited_for()
    {
        var closed = 0;
        var done = ShutdownWork.CloseAll(
        [
            ("a", async () => { await Task.Delay(50); Interlocked.Increment(ref closed); }),
            ("b", async () => { await Task.Delay(80); Interlocked.Increment(ref closed); }),
        ], TimeSpan.FromSeconds(5));
        Assert.True(done);
        Assert.Equal(2, closed);
    }
}
