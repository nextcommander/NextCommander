using NextCommander.Core.Backup;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>The backup jobs while the program is closed: the system task's files, the due jobs, the runs merged into the settings.</summary>
public sealed class BackupClosedRunsTests
{
    private static readonly DateTime s_now = new(2026, 12, 20, 10, 15, 0);

    [Fact]
    public void The_backup_task_runs_the_program_with_its_own_switch_every_hour()
    {
        var task = ProgramTask.Backup;
        string[] command = ["/Applications/NextCommander.app/Contents/MacOS/NextCommander", task.Switch];
        var path = task.LaunchAgentPath("/Users/u");
        Assert.Equal(Path.Combine("/Users/u", "Library", "LaunchAgents", "com.nextcommander.backup.plist"), path);
        var plist = task.LaunchAgent(command, "/Users/u/Library/LaunchAgents/com.nextcommander.backup.plist");
        Assert.Contains("<string>com.nextcommander.backup</string>", plist, StringComparison.Ordinal);
        Assert.Contains("exec '/Applications/NextCommander.app/Contents/MacOS/NextCommander' '--backup'", plist, StringComparison.Ordinal);
        Assert.Contains("rm -f '/Users/u/Library/LaunchAgents/com.nextcommander.backup.plist'; launchctl remove com.nextcommander.backup", plist, StringComparison.Ordinal);
        Assert.Contains("<integer>3600</integer>", plist, StringComparison.Ordinal);
        System.Xml.Linq.XDocument.Parse(plist, System.Xml.Linq.LoadOptions.None);

        var service = task.SystemdService(["/opt/nc/NextCommander", "--backup"], "/h/.config/systemd/user");
        Assert.Contains("Description=NextCommander backup jobs", service, StringComparison.Ordinal);
        Assert.Contains("exec '/opt/nc/NextCommander' '--backup'; fi; systemctl --user disable nextcommander-backup.timer; rm -f "
            + "'/h/.config/systemd/user/nextcommander-backup.service' '/h/.config/systemd/user/nextcommander-backup.timer'", service, StringComparison.Ordinal);
        Assert.Contains("OnCalendar=hourly", task.SystemdTimer(), StringComparison.Ordinal);

        Assert.Equal(["/Create", "/F", "/TN", "NextCommander backup jobs", "/XML", @"C:\t.xml"], task.TaskSchedulerCreate(@"C:\t.xml"));
        Assert.Equal(["/Delete", "/F", "/TN", "NextCommander backup jobs"], task.TaskSchedulerDelete());
        var xml = System.Xml.Linq.XDocument.Parse(task.TaskSchedulerXml([@"C:\nc\NextCommander.exe", "--backup"], s_now, s_now + ProgramTask.Lifetime));
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("--backup", xml.Descendants(ns + "Arguments").Single().Value);
        Assert.Equal("PT0S", xml.Descendants(ns + "DeleteExpiredTaskAfter").Single().Value);
        Assert.Equal("NextCommander backup jobs (Tools > Backups)", xml.Descendants(ns + "Description").Single().Value);
        Assert.Equal("1: /opt/nc/NextCommander --backup", task.CommandText(["/opt/nc/NextCommander", "--backup"]));
    }

    [Fact]
    public void The_cleanup_task_keeps_its_names_and_files()
    {
        var task = ProgramTask.Cleanup;
        Assert.Equal(CleanupTask.Switch, task.Switch);
        Assert.Equal(CleanupTask.LaunchAgentLabel, task.LaunchAgentLabel);
        Assert.Equal(CleanupTask.SystemdName, task.SystemdName);
        Assert.Equal(CleanupTask.TaskName, task.TaskName);
        Assert.Equal(CleanupTask.Format, task.Format);
        var xml = System.Xml.Linq.XDocument.Parse(CleanupTask.TaskSchedulerXml([@"C:\nc\NextCommander.exe", "--cleanup"], s_now, s_now.AddDays(30)));
        System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("NextCommander disk cleanup (Configuration > Options > Operation > Disk cleanup)", xml.Descendants(ns + "Description").Single().Value);
        Assert.Contains("Description=NextCommander disk cleanup\n", CleanupTask.SystemdTimer(), StringComparison.Ordinal);
    }

    private static BackupJobDefinition Job(string name, bool whileClosed = true, BackupSchedule schedule = BackupSchedule.Hourly, DateTime? lastRun = null) => new()
    {
        Name = name, Source = Path.Combine(Path.GetTempPath(), "src", name), Target = Path.Combine(Path.GetTempPath(), "dst", name), Schedule = schedule, RunWhileClosed = whileClosed,
        Created = s_now.AddDays(-3), LastRun = lastRun,
    };

    [Fact]
    public void The_task_is_wanted_only_for_scheduled_jobs_that_ask_for_it()
    {
        Assert.False(BackupClosedRuns.Wanted([]));
        Assert.False(BackupClosedRuns.Wanted([Job("a", whileClosed: false)]));
        Assert.False(BackupClosedRuns.Wanted([Job("a", schedule: BackupSchedule.Manual)]));
        Assert.True(BackupClosedRuns.Wanted([Job("a", whileClosed: false), Job("b")]));
        var copy = Job("c").Clone();
        Assert.True(copy.RunWhileClosed);
    }

    [Fact]
    public async Task Due_jobs_run_the_others_are_left_and_a_failure_is_recorded()
    {
        var due = Job("due");
        var failing = Job("failing");
        var recent = Job("recent", lastRun: s_now.AddMinutes(-5)); // this hour's run made already
        var notClosed = Job("open only", whileClosed: false);
        var manual = Job("manual", schedule: BackupSchedule.Manual);
        var asked = new List<string>();
        var runs = await BackupClosedRuns.RunDueAsync([due, failing, recent, notClosed, manual], () => s_now, (job, started) =>
        {
            asked.Add(job.Name);
            if (job == failing)
            {
                throw new IOException("The server does not answer.");
            }
            return Task.FromResult<BackupRunRecord?>(new BackupRunRecord { Started = started, Outcome = BackupOutcome.Succeeded, Copied = 3 });
        });
        Assert.Equal(["due", "failing"], asked);
        Assert.Equal(2, runs.Count);
        Assert.All(runs, r => Assert.True(r.Record.WhileClosed && r.Record.Scheduled));
        Assert.Equal(BackupOutcome.Succeeded, runs[0].Record.Outcome);
        Assert.Equal(BackupOutcome.Failed, runs[1].Record.Outcome);
        Assert.Equal("The server does not answer.", runs[1].Record.Message);
    }

    [Fact]
    public void The_runs_go_into_the_settings_read_again_keeping_other_changes()
    {
        // the settings as the task read them, and as they are on the disk after the runs (the user changed things meanwhile)
        var fresh = new AppSettings { ShowHidden = true };
        fresh.BackupJobs.Add(Job("docs"));
        fresh.BackupJobs.Add(Job("photos"));
        fresh.BackupJobs.Add(Job("new one")); // added meanwhile
        fresh.BackupTask.RanWhileClosed = 1; // an earlier run not told yet
        var ok = new BackupRunRecord { Started = s_now, Outcome = BackupOutcome.Succeeded, WhileClosed = true };
        var failed = new BackupRunRecord { Started = s_now.AddMinutes(1), Outcome = BackupOutcome.Failed, WhileClosed = true, Message = "gone" };
        var orphan = new BackupRunRecord { Started = s_now, Outcome = BackupOutcome.Succeeded, WhileClosed = true };

        BackupClosedRuns.Merge(fresh, [("Docs", ok), ("photos", failed), ("deleted meanwhile", orphan)]);

        Assert.True(fresh.ShowHidden);
        Assert.Equal(3, fresh.BackupJobs.Count);
        Assert.Same(ok, fresh.BackupJobs[0].Last);
        Assert.Equal(s_now, fresh.BackupJobs[0].LastRun);
        Assert.Same(failed, fresh.BackupJobs[1].Last);
        Assert.Equal(s_now.AddMinutes(1), fresh.BackupJobs[1].LastRun);
        Assert.Empty(fresh.BackupJobs[2].History);
        Assert.Equal(3, fresh.BackupTask.RanWhileClosed);
        Assert.Equal(1, fresh.BackupTask.FailedWhileClosed);
    }

    [Fact]
    public void The_task_state_stays_on_this_computer()
    {
        var settings = new AppSettings();
        settings.BackupTask.TaskCommand = "1: nc --backup";
        settings.BackupTask.RanWhileClosed = 2;
        var shared = SettingsSync.Shared(settings);
        Assert.Null(shared.BackupTask.TaskCommand);
        Assert.Equal(0, shared.BackupTask.RanWhileClosed);
    }
}
