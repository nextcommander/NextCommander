using Serilog;

namespace NextCommander.App.Services;

/// <summary>
/// Closing the connections when the program quits (user's report, 13 December 2026: the program hung on Quit and was force
/// quit twice; an FTP connection was open and its close waited for a server that no longer answered, on the UI thread).
/// The closes run on the pool side by side and are waited for a short while at most; what is still running is left to
/// end with the process.
/// </summary>
internal static class ShutdownWork
{
    /// <summary>How long quitting waits for the connections to close.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    /// <summary>Runs every close on the pool and waits for them up to <paramref name="limit"/>; true when all ended in time.</summary>
    public static bool CloseAll(IEnumerable<(string Name, Func<Task> Close)> closes, TimeSpan limit)
    {
        var tasks = closes.Select(c => Task.Run(async () =>
        {
            try
            {
                await c.Close().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Closing {Name} at exit failed", c.Name);
            }
        })).ToArray();
        if (Task.WaitAll(tasks, limit))
        {
            return true;
        }
        Log.Warning("Closing the connections took longer than {Limit}; quitting without waiting for {Count} of them", limit, tasks.Count(t => !t.IsCompleted));
        return false;
    }
}
