using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Backup;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.App.Tests;

/// <summary>
/// The backup jobs while the program is closed (user's request, 20 December 2026): the task's run, its files (a fake
/// home, no real launchctl / systemctl / schtasks), the strip at the next start and the job form's switch.
/// </summary>
public sealed class BackupWhileClosedTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly ProviderRegistry _registry = new([new LocalFileSystemProvider()]);

    public void Dispose()
    {
        SystemTasks.RunOverride = null;
        SystemTasks.HomeOverride = null;
        SystemTasks.TaskExpires = OperatingSystem.IsWindows();
        _fx.Dispose();
    }

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_fx.Root, name)).FullName;

    private SettingsStore Store() => new(Path.Combine(_fx.Root, "task-settings"));

    [AvaloniaFact]
    public void Due_jobs_run_while_closed_and_their_runs_are_merged_into_the_settings()
    {
        var store = Store();
        var source = Folder("source");
        File.WriteAllText(Path.Combine(source, "a.txt"), "a");
        var target = Path.Combine(_fx.Root, "target");
        var now = new DateTime(2026, 12, 20, 3, 10, 0);
        var settings = new AppSettings();
        settings.BackupJobs.Add(new BackupJobDefinition
        {
            Name = "Docs", Source = source, Target = target, Schedule = BackupSchedule.Daily, At = "02:00", RunWhileClosed = true, Created = now.AddDays(-2),
        });
        settings.BackupJobs.Add(new BackupJobDefinition
        {
            Name = "Gone", Source = Path.Combine(_fx.Root, "missing"), Target = Path.Combine(_fx.Root, "t2"), Schedule = BackupSchedule.Hourly,
            RunWhileClosed = true, Created = now.AddDays(-2),
        });
        settings.BackupJobs.Add(new BackupJobDefinition
        {
            Name = "Open only", Source = source, Target = Path.Combine(_fx.Root, "t3"), Schedule = BackupSchedule.Hourly, Created = now.AddDays(-2),
        });
        store.Save(settings);

        Assert.Equal(0, BackupWhileClosed.Run(store, _registry, programOpen: true, clock: () => now));
        Assert.False(Directory.Exists(target)); // the open program runs them itself

        // the user changes a setting while the backups run: kept
        var calls = 0;
        DateTime Clock()
        {
            if (++calls == 3)
            {
                var changed = store.TryRead()!;
                changed.ShowHidden = true;
                store.Save(changed);
            }
            return now;
        }
        Assert.Equal(0, BackupWhileClosed.Run(store, _registry, programOpen: false, clock: Clock));
        Assert.Equal("a", File.ReadAllText(Path.Combine(target, "a.txt")));
        Assert.False(Directory.Exists(Path.Combine(_fx.Root, "t3"))); // not asked to run while closed

        var after = store.TryRead()!;
        Assert.True(after.ShowHidden);
        var docs = after.BackupJobs[0].Last!;
        Assert.True(docs.WhileClosed);
        Assert.Equal(BackupOutcome.Succeeded, docs.Outcome);
        var gone = after.BackupJobs[1].Last!;
        Assert.Equal(BackupOutcome.Failed, gone.Outcome);
        Assert.True(gone.WhileClosed);
        Assert.Empty(after.BackupJobs[2].History);
        Assert.Equal(2, after.BackupTask.RanWhileClosed);
        Assert.Equal(1, after.BackupTask.FailedWhileClosed);

        // the failed one is not tried again before its next time
        Assert.Equal(0, BackupWhileClosed.Run(store, _registry, programOpen: false, clock: () => now.AddMinutes(20)));
        Assert.Single(store.TryRead()!.BackupJobs[1].History);
    }

    [AvaloniaFact]
    public void A_damaged_settings_file_is_never_overwritten()
    {
        var store = Store();
        Assert.Equal(0, BackupWhileClosed.Run(store, _registry, programOpen: false));
        Assert.False(File.Exists(store.FilePath)); // no settings: nothing written
        Directory.CreateDirectory(store.Directory);
        File.WriteAllText(store.FilePath, "{ damaged");
        Assert.Equal(0, BackupWhileClosed.Run(store, _registry, programOpen: false));
        Assert.Equal("{ damaged", File.ReadAllText(store.FilePath));
    }

    [AvaloniaFact]
    public void The_task_is_put_in_place_and_taken_away()
    {
        var calls = new List<string>();
        SystemTasks.RunOverride = (program, arguments) =>
        {
            calls.Add(program + " " + string.Join(' ', arguments));
            return 0;
        };
        var home = Folder("home");
        SystemTasks.HomeOverride = home;
        Assert.True(BackupWhileClosed.Register(true));
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains(calls, c => c.StartsWith("schtasks /Create", StringComparison.Ordinal) && c.Contains(ProgramTask.Backup.TaskName, StringComparison.Ordinal));
        }
        else
        {
            var file = OperatingSystem.IsMacOS() ? ProgramTask.Backup.LaunchAgentPath(home)
                : Path.Combine(ProgramTask.SystemdFolder(home, null), ProgramTask.Backup.SystemdName + ".timer");
            Assert.True(File.Exists(file));
            if (OperatingSystem.IsMacOS())
            {
                Assert.Contains("--backup", File.ReadAllText(file), StringComparison.Ordinal);
                Assert.False(File.Exists(ProgramTask.Cleanup.LaunchAgentPath(home))); // its own file, not the cleanup's
            }
            Assert.Contains(calls, c => c.Contains("load -w", StringComparison.Ordinal) || c.Contains("enable --now", StringComparison.Ordinal));
            calls.Clear();
            Assert.True(BackupWhileClosed.Register(false));
            Assert.False(File.Exists(file));
        }
    }

    [AvaloniaFact]
    public async Task The_main_window_sets_the_task_while_a_job_wants_it()
    {
        var (_, vm) = await _fx.OpenAsync();
        var asked = new List<bool>();
        vm.BackupTaskOverride = on =>
        {
            asked.Add(on);
            return true;
        };
        vm.BackupStartDelay = TimeSpan.FromHours(1);
        var job = new BackupJobDefinition
        {
            Name = "Docs", Source = Folder("s"), Target = Path.Combine(_fx.Root, "t"), Schedule = BackupSchedule.Daily, RunWhileClosed = true,
        };
        vm.SaveBackupJob(null, job);
        await vm.BackupTaskChange!;
        Assert.Equal([true], asked);
        Assert.StartsWith("1: ", vm.Settings.BackupTask.TaskCommand, StringComparison.Ordinal);

        vm.ApplyBackupSchedule();
        Assert.Single(asked); // in place already

        var edited = job.Clone();
        edited.RunWhileClosed = false;
        vm.SaveBackupJob(job, edited);
        await vm.BackupTaskChange!;
        Assert.Equal([true, false], asked);
        Assert.Null(vm.Settings.BackupTask.TaskCommand);
        vm.StopBackupSchedule();
    }

    [AvaloniaFact]
    public async Task The_strip_tells_what_ran_while_closed()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.BackupTaskOverride = _ => true;
        vm.Settings.BackupTask.RanWhileClosed = 2;
        vm.Settings.BackupTask.FailedWhileClosed = 1;
        vm.ApplyBackupSchedule();
        Assert.Equal("2 backups ran while NextCommander was closed; 1 failed.", vm.Notice?.Text);
        Assert.Equal("nc_Backups", vm.Notice?.Command);
        Assert.Equal(0, vm.Settings.BackupTask.RanWhileClosed);
        Assert.Equal(0, vm.Settings.BackupTask.FailedWhileClosed);

        vm.Notice = null;
        vm.ApplyBackupSchedule();
        Assert.Null(vm.Notice); // told once

        vm.Settings.BackupTask.RanWhileClosed = 1;
        vm.ApplyBackupSchedule();
        Assert.Equal("A backup ran while NextCommander was closed.", vm.Notice?.Text);
        vm.StopBackupSchedule();
    }

    [AvaloniaFact]
    public void The_job_form_has_the_switch_for_scheduled_jobs()
    {
        var dialog = new BackupJobDialog(null, null);
        dialog.Fill("Docs", Folder("s2"), Path.Combine(_fx.Root, "t2"), BackupMode.Backup, BackupSchedule.Manual);
        Assert.False(dialog.WhileClosedSwitch.IsVisible);
        dialog.WhileClosedSwitch.IsChecked = true;
        Assert.False(dialog.Edited.RunWhileClosed); // a job run by hand has no schedule to keep

        dialog.Fill("Docs", Folder("s2"), Path.Combine(_fx.Root, "t2"), BackupMode.Backup, BackupSchedule.Hourly);
        Assert.True(dialog.WhileClosedSwitch.IsVisible);
        Assert.True(dialog.Edited.RunWhileClosed);
        dialog.WhileClosedSwitch.IsChecked = false;
        Assert.False(dialog.Edited.RunWhileClosed);

        var edited = new BackupJobDialog(new BackupJobDefinition
        {
            Name = "X", Source = Folder("s3"), Target = Path.Combine(_fx.Root, "t3"), Schedule = BackupSchedule.Weekly, RunWhileClosed = true,
        }, null);
        Assert.True(edited.WhileClosedSwitch.IsChecked);
        Assert.True(edited.Edited.RunWhileClosed);
    }
}
