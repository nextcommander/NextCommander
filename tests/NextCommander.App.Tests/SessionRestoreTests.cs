using System.Text.Json;
using Avalonia.Headless.XUnit;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>The crash session restore (user's request, 19 December 2026).</summary>
public sealed class SessionRestoreTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly string _settings = Path.Combine(Path.GetTempPath(), "nc-session-" + Guid.NewGuid().ToString("N")[..8]);

    public SessionRestoreTests() => Directory.CreateDirectory(_settings);

    public void Dispose()
    {
        _fx.Dispose();
        try
        {
            Directory.Delete(_settings, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string SessionFile => Path.Combine(_settings, SessionGuard.FileName);

    [AvaloniaFact]
    public async Task A_session_left_by_a_crash_is_offered_and_its_tabs_and_copies_come_back()
    {
        var (_, vm) = await _fx.OpenAsync();
        // the session of the program that crashed: two tabs on the left, a copy that ended and one whose file is gone
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await vm.ExecuteAsync("nc_OpenNewTab");
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        var crashed = new SessionSnapshot
        {
            ProcessId = 1,
            Tabs = vm.CaptureWorkspace("session"),
            Jobs =
            [
                new SessionJob { Sources = [VfsPath.Local(_fx.L("a.txt")).ToString()], Target = VfsPath.Local(_fx.R()).ToString() },
                new SessionJob { Sources = [VfsPath.Local(_fx.L("gone.txt")).ToString()], Target = VfsPath.Local(_fx.R()).ToString(), Move = true },
            ],
        };
        Assert.Equal(2, crashed.Tabs.Left.Count);
        File.WriteAllText(SessionFile, JsonSerializer.Serialize(crashed, SettingsStore.JsonOptions));
        await vm.ExecuteAsync("nc_CloseCurrentTab");
        Assert.Single(vm.LeftSide.Tabs);

        vm.StartSession(_settings, _ => false);
        Assert.NotNull(vm.CrashedSession);
        vm.OfferSessionRestore();
        Assert.Equal("nc_RestoreSession", vm.Notice?.Command);
        Assert.Equal("nc_DismissSession", vm.Notice?.SecondCommand);
        Assert.Contains("2 unfinished copies", vm.Notice!.Text, StringComparison.Ordinal);
        // the file is this program's now
        Assert.Contains($"\"ProcessId\": {Environment.ProcessId}", File.ReadAllText(SessionFile), StringComparison.Ordinal);

        await vm.ExecuteAsync("nc_RestoreSession");
        Assert.Null(vm.Notice);
        Assert.Null(vm.CrashedSession);
        Assert.Equal(2, vm.LeftSide.Tabs.Count);
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.R("a.txt")));
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("1 of the 2 unfinished copies were queued again", StringComparison.Ordinal));

        // a clean exit leaves nothing to offer
        vm.EndSession();
        Assert.False(File.Exists(SessionFile));
    }

    [AvaloniaFact]
    public async Task A_dismissed_session_is_forgotten_and_a_running_one_is_left_alone()
    {
        var (_, vm) = await _fx.OpenAsync();
        var crashed = new SessionSnapshot { ProcessId = 1, Tabs = vm.CaptureWorkspace("session") };
        File.WriteAllText(SessionFile, JsonSerializer.Serialize(crashed, SettingsStore.JsonOptions));

        // another copy of the program still running keeps its file
        vm.StartSession(_settings, pid => pid == 1);
        Assert.Null(vm.CrashedSession);
        Assert.Contains("\"ProcessId\": 1", File.ReadAllText(SessionFile), StringComparison.Ordinal);
        vm.EndSession();
        Assert.True(File.Exists(SessionFile));

        var second = vm; // the next start
        second.StartSession(_settings, _ => false);
        second.OfferSessionRestore();
        Assert.NotNull(second.Notice);
        await second.ExecuteAsync("nc_DismissSession");
        Assert.Null(second.Notice);
        Assert.Null(second.CrashedSession);
        second.EndSession();
        Assert.False(File.Exists(SessionFile));
    }

    [AvaloniaFact]
    public async Task Transfers_left_by_a_normal_exit_are_offered_and_continue()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.StartSession(_settings, _ => false);
        Assert.Null(vm.CrashedSession);

        // a copy still waiting in the queue when the program closes
        vm.Jobs.PauseQueue();
        var local = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        var source = await local.GetEntryAsync(VfsPath.Local(_fx.L("a.txt")), CancellationToken.None);
        var waiting = new NextCommander.Core.Operations.CopyMoveJob(new ProviderRegistry([local]), [source!], VfsPath.Local(_fx.R()), move: false,
            new NextCommander.Core.Operations.CopyOptions()) { Priority = NextCommander.Core.Operations.JobPriority.High };
        vm.Jobs.Enqueue(waiting);
        vm.EndSession();
        Assert.True(File.Exists(SessionFile));
        vm.Jobs.Remove(waiting);
        vm.Jobs.ResumeQueue();
        var tabs = vm.LeftSide.Tabs.Count;

        // the next start: the strip offers to continue them
        vm.StartSession(_settings, _ => true);
        Assert.True(vm.CrashedSession?.CleanExit);
        vm.OfferSessionRestore();
        Assert.Equal("1 transfer was not finished when NextCommander closed. Continue it?", vm.Notice?.Text);
        Assert.Equal("Continue", vm.Notice?.ActionText);
        Assert.Equal("Discard", vm.Notice?.SecondText);
        Assert.Equal("nc_RestoreSession", vm.Notice?.Command);

        await vm.ExecuteAsync("nc_RestoreSession");
        Assert.Null(vm.Notice);
        Assert.Equal(tabs, vm.LeftSide.Tabs.Count); // the tabs came with the settings
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.R("a.txt")) && vm.Jobs.ActiveJobs.Count == 0);
        vm.EndSession();
        Assert.False(File.Exists(SessionFile));
    }
}
