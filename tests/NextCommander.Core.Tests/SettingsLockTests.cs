using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>Two system tasks reading, changing and saving the settings at once keep both changes (20 December 2026).</summary>
public sealed class SettingsLockTests
{
    [Fact]
    public async Task Reads_changes_and_saves_under_the_lock_do_not_lose_each_other()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        store.Save(new AppSettings());

        Task Change(string name) => Task.Run(() => store.WithFileLock(() =>
        {
            var settings = store.TryRead()!;
            Thread.Sleep(300); // the other one tries meanwhile
            settings.RecentFiles.Add(name);
            store.Save(settings);
            return 0;
        }));
        await Task.WhenAll(Change("from the cleanup"), Change("from the backups"));

        var saved = store.TryRead()!;
        Assert.Contains("from the cleanup", saved.RecentFiles);
        Assert.Contains("from the backups", saved.RecentFiles);
        Assert.False(File.Exists(Path.Combine(dir.Root, "settings.lock"))); // gone with its holder
    }

    [Fact]
    public async Task A_save_of_the_program_waits_for_a_task_holding_the_lock()
    {
        using var dir = new TempDir();
        var store = new SettingsStore(dir.Root);
        store.Save(new AppSettings());
        var holding = new TaskCompletionSource();
        var task = Task.Run(() => store.WithFileLock(() =>
        {
            holding.SetResult();
            Thread.Sleep(500);
            var settings = store.TryRead()!;
            settings.RecentFiles.Add("from the task");
            store.Save(settings); // inside the lock: no second lock asked for
            return 0;
        }));
        await holding.Task;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Task.Run(() =>
        {
            var mine = store.TryRead()!;
            mine.RecentFiles.Add("from the program");
            store.Save(mine);
        });
        Assert.True(clock.ElapsedMilliseconds >= 300, $"saved after {clock.ElapsedMilliseconds} ms");
        await task;
        Assert.Contains("from the program", store.TryRead()!.RecentFiles); // the later save wins, whole
    }
}

