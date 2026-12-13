using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NextCommander.App.Services;

namespace NextCommander.App.Tests;

/// <summary>
/// The dialogs lent to plugins open on the UI thread whatever thread calls them (user's report, 13 December 2026: Git:
/// Switch branch... asked from the thread pool, and macOS aborted the program on the window made there).
/// </summary>
public sealed class PluginDialogsThreadTests
{
    [AvaloniaFact]
    public async Task Dialogs_asked_from_another_thread_open_on_the_UI_thread()
    {
        var onUi = new List<bool>();
        var fake = new FakeDialogs
        {
            QuickListHandler = items =>
            {
                onUi.Add(Dispatcher.UIThread.CheckAccess());
                return new QuickListResult(items[1], 0);
            },
        };
        var dialogs = new PluginDialogs(fake, () => null!);

        var chosen = await Task.Run(() => dialogs.ChooseAsync("Git: Switch branch", ["main", "development"]));
        var confirmed = await Task.Run(() => dialogs.ConfirmAsync("Git", "Sure?"));

        Assert.Equal("development", chosen);
        Assert.True(confirmed);
        Assert.Equal([true], onUi);
    }
}
