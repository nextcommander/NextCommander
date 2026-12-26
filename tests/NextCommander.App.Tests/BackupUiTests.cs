using Avalonia.Headless.XUnit;
using NextCommander.App.Views;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Backup;
using NextCommander.Core.Operations;

namespace NextCommander.App.Tests;

/// <summary>Backup jobs (Tools > Backups...): a job run through the job queue, a failing scheduled run's strip, the window.</summary>
public sealed class BackupUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MainWindow.BackupsOpened = null;
        BackupsWindow.EditOverride = null;
        _fx.Dispose();
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_fx.Root, name)).FullName;

    [AvaloniaFact]
    public async Task A_job_runs_through_the_queue_and_keeps_its_history()
    {
        var (_, vm) = await _fx.OpenAsync();
        var source = Folder("source");
        var target = Path.Combine(_fx.Root, "target");
        File.WriteAllText(Path.Combine(source, "a.txt"), "a");
        Directory.CreateDirectory(Path.Combine(source, "sub"));
        File.WriteAllText(Path.Combine(source, "sub", "b.txt"), "bb");
        var job = new BackupJobDefinition { Name = "Docs", Source = source, Target = target, Mode = BackupMode.Mirror };
        vm.SaveBackupJob(null, job);
        Assert.Contains(job, vm.BackupJobs);
        Assert.NotNull(job.Created);

        BackupJob? queued = null;
        vm.BackupRunner.Started += (_, j) => queued = j;
        FileJob? tracked = null;
        vm.Jobs.JobStarted += (_, j) => tracked ??= j;
        var record = await vm.RunBackupAsync(job, scheduled: false);
        Assert.NotNull(record);
        Assert.Equal(BackupOutcome.Succeeded, record.Outcome);
        Assert.Equal(2, record.Copied);
        Assert.Equal("bb", File.ReadAllText(Path.Combine(target, "sub", "b.txt")));
        Assert.NotNull(queued);
        Assert.Same(queued, tracked); // went through the program's job queue (run at once, so not among the finished queued jobs)
        Assert.Same(record, job.Last);
    }

    [AvaloniaFact]
    public async Task A_scheduled_run_that_fails_shows_the_strip()
    {
        var (_, vm) = await _fx.OpenAsync();
        var now = new DateTime(2026, 12, 20, 3, 0, 0);
        vm.BackupClockOverride = () => now;
        var job = new BackupJobDefinition
        {
            Name = "Gone", Source = Path.Combine(_fx.Root, "missing"), Target = Path.Combine(_fx.Root, "target"),
            Schedule = BackupSchedule.Daily, At = "02:00", Created = now.AddDays(-2),
        };
        vm.Settings.BackupJobs.Add(job);
        await vm.RunDueBackupsAsync();
        await Task.Delay(50);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(BackupOutcome.Failed, job.Last?.Outcome);
        Assert.Contains("Gone", vm.Notice?.Text, StringComparison.Ordinal);
        Assert.Equal("nc_Backups", vm.Notice?.Command);
        Assert.Equal(now, job.LastRun);

        // not due again until its next time
        await vm.RunDueBackupsAsync();
        Assert.Single(job.History);
    }

    [AvaloniaFact]
    public async Task The_window_lists_makes_and_deletes_jobs()
    {
        var (_, vm) = await _fx.OpenAsync();
        BackupsWindow? window = null;
        MainWindow.BackupsOpened = w => window = w;
        await vm.ExecuteAsync("nc_Backups");
        Assert.NotNull(window);
        Assert.Empty(window.Shown);

        var source = Folder("src");
        BackupsWindow.EditOverride = dialog =>
        {
            dialog.Fill("Photos", source, Path.Combine(_fx.Root, "dst"), BackupMode.Backup, BackupSchedule.Weekly, "03:00");
            Assert.Equal(string.Empty, dialog.ProblemText);
            return dialog.Edited;
        };
        await window.NewAsync();
        Assert.Equal(["Photos"], window.Shown);
        Assert.Equal(BackupSchedule.Weekly, vm.BackupJobs[0].Schedule);
        Assert.NotNull(vm.NextBackupRun(vm.BackupJobs[0]));

        BackupsWindow.EditOverride = dialog =>
        {
            dialog.Fill("Photos", source, Path.Combine(source, "inside"), BackupMode.Backup);
            Assert.NotEqual(string.Empty, dialog.ProblemText); // a target inside the source is refused
            return null;
        };
        await window.EditAsync();
        Assert.Equal(Path.Combine(_fx.Root, "dst"), vm.BackupJobs[0].Target);

        window.AskDelete();
        window.ConfirmDelete();
        Assert.Empty(vm.BackupJobs);
        Assert.Empty(window.Shown);
        window.Close();
    }
}
