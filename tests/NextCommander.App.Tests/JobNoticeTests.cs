using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using NextCommander.App.ViewModels;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Vfs.Local;

namespace NextCommander.App.Tests;

/// <summary>A notification when a long job ends in the background (user's request, 19 December 2026).</summary>
public sealed class JobNoticeTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly List<(string Title, string Text)> _shown = [];

    public JobNoticeTests()
    {
        Notifications.Override = (title, text) => _shown.Add((title, text));
        MainWindowViewModel.NoticeAfter = TimeSpan.Zero;
    }

    public void Dispose()
    {
        Notifications.Override = null;
        MainWindowViewModel.NoticeAfter = TimeSpan.FromSeconds(10);
        _fx.Dispose();
    }

    private async Task DeleteAsync(MainWindowViewModel vm, string name)
    {
        File.WriteAllText(_fx.L(name), "x");
        var local = new LocalFileSystemProvider();
        var entry = (await local.GetEntryAsync(VfsPath.Local(_fx.L(name)), CancellationToken.None))!;
        await vm.Jobs.RunAsync(new DeleteJob(new ProviderRegistry([local]), [entry], trash: null));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task A_job_ending_in_the_background_is_told()
    {
        var (_, vm) = await _fx.OpenAsync();
        var active = false;
        vm.WindowIsActive = () => active;

        await DeleteAsync(vm, "one.txt");
        var (title, text) = Assert.Single(_shown);
        Assert.Equal("Delete", title);
        Assert.StartsWith("Finished in ", text, StringComparison.Ordinal);

        active = true; // the user is looking at the window
        await DeleteAsync(vm, "two.txt");
        Assert.Single(_shown);

        active = false;
        vm.Settings.NotifyWhenJobsEnd = false;
        await DeleteAsync(vm, "three.txt");
        Assert.Single(_shown);

        vm.Settings.NotifyWhenJobsEnd = true;
        MainWindowViewModel.NoticeAfter = TimeSpan.FromHours(1); // a short job
        await DeleteAsync(vm, "four.txt");
        Assert.Single(_shown);
    }
}
