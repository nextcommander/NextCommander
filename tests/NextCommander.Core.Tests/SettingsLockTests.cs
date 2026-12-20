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
}
