using NextCommander.Core.Backup;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Backup jobs: mirror or backup, versions of replaced and deleted files, pruning, excluded names, schedules.</summary>
public sealed class BackupJobTests : IDisposable
{
    private static readonly DateTime s_old = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
    private static readonly DateTime s_new = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Local);
    private static readonly DateTime s_now = new(2026, 12, 20, 10, 15, 30);

    private readonly TempDir _dir = new();
    private readonly ProviderRegistry _registry = new([new LocalFileSystemProvider()]);

    public void Dispose() => _dir.Dispose();

    private string Source => Path.Combine(_dir.Root, "source");

    private string Target => Path.Combine(_dir.Root, "target");

    private static string Rel(string path) => path.Replace('/', Path.DirectorySeparatorChar);

    private void Write(string root, string relative, string text, DateTime time)
    {
        var path = Path.Combine(root, Rel(relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTime(path, time);
    }

    private string Read(string root, string relative) => File.ReadAllText(Path.Combine(root, Rel(relative)));

    private bool Exists(string root, string relative) => Path.Exists(Path.Combine(root, Rel(relative)));

    private BackupJobDefinition Job(BackupMode mode, int keepDays = 0, string exclude = "") =>
        new() { Name = "Test", Source = Source, Target = Target, Mode = mode, KeepVersionsDays = keepDays, Exclude = exclude };

    private async Task<BackupJob> RunAsync(BackupJobDefinition definition, DateTime? started = null)
    {
        var job = new BackupJob(_registry, definition, started ?? s_now);
        await job.RunAsync();
        Assert.Null(job.Failure);
        return job;
    }

    /// <summary>The sample: the target had a.txt (old), gone.txt, sub/keep.txt; the source has a.txt (new), new.txt, sub/keep.txt.</summary>
    private void Sample()
    {
        Write(Source, "a.txt", "new a", s_new);
        Write(Source, "new.txt", "new file", s_new);
        Write(Source, "sub/keep.txt", "same", s_old);
        Write(Target, "a.txt", "old", s_old);
        Write(Target, "gone.txt", "gone", s_old);
        Write(Target, "sub/keep.txt", "same", s_old);
        Write(Target, "oldsub/x.txt", "x", s_old);
    }

    [Fact]
    public async Task A_mirror_makes_the_target_like_the_source_with_deletions()
    {
        Sample();
        var plan = await BackupPlanner.PlanAsync(_registry, Job(BackupMode.Mirror), s_now);
        Assert.Equal(2, plan.Copies); // a.txt replaced, new.txt
        Assert.Equal(2, plan.Removals); // gone.txt, oldsub (its file goes with it)
        Assert.DoesNotContain(plan.Steps, s => s.RelativePath == "oldsub/x.txt");

        var job = await RunAsync(Job(BackupMode.Mirror));
        Assert.Equal("new a", Read(Target, "a.txt"));
        Assert.Equal("new file", Read(Target, "new.txt"));
        Assert.False(Exists(Target, "gone.txt"));
        Assert.False(Exists(Target, "oldsub"));
        Assert.Equal(s_new, File.GetLastWriteTime(Path.Combine(Target, "a.txt")));
        Assert.Equal(2, job.Copied);
        Assert.Equal(2, job.Deleted);
        Assert.False(Exists(Target, BackupJobDefinition.VersionsFolder));

        // alike now: nothing more to do
        Assert.True((await BackupPlanner.PlanAsync(_registry, Job(BackupMode.Mirror), s_now)).IsEmpty);
    }

    [Fact]
    public async Task A_backup_copies_new_and_changed_files_and_never_deletes()
    {
        Sample();
        var job = await RunAsync(Job(BackupMode.Backup));
        Assert.Equal("new a", Read(Target, "a.txt"));
        Assert.Equal("new file", Read(Target, "new.txt"));
        Assert.True(Exists(Target, "gone.txt"));
        Assert.True(Exists(Target, "oldsub/x.txt"));
        Assert.Equal(2, job.Copied);
        Assert.Equal(0, job.Deleted);
    }

    [Fact]
    public async Task A_missing_target_is_made_and_filled()
    {
        Write(Source, "a.txt", "a", s_old);
        Write(Source, "deep/er/b.txt", "b", s_old);
        Directory.CreateDirectory(Path.Combine(Source, "empty"));
        var job = await RunAsync(Job(BackupMode.Mirror));
        Assert.Equal(2, job.Copied);
        Assert.Equal("b", Read(Target, "deep/er/b.txt"));
        Assert.True(Directory.Exists(Path.Combine(Target, "empty")));
    }

    [Fact]
    public async Task Replaced_and_deleted_files_are_kept_as_versions()
    {
        Sample();
        var job = await RunAsync(Job(BackupMode.Mirror, keepDays: 30));
        var version = Path.Combine(Target, BackupJobDefinition.VersionsFolder, "2026-12-20 101530");
        Assert.Equal("old", Read(version, "a.txt"));
        Assert.Equal("gone", Read(version, "gone.txt"));
        Assert.Equal("x", Read(version, "oldsub/x.txt"));
        Assert.False(Exists(version, "sub/keep.txt")); // unchanged: not versioned
        Assert.Equal("new a", Read(Target, "a.txt"));
        Assert.False(Exists(Target, "gone.txt"));
        Assert.Equal(3, job.Versioned);
        Assert.Equal(2, job.Deleted);

        // the versions folder is never compared, copied or deleted by the mirror
        var again = await BackupPlanner.PlanAsync(_registry, Job(BackupMode.Mirror, keepDays: 30), s_now.AddHours(1));
        Assert.True(again.IsEmpty);
    }

    [Fact]
    public async Task Old_version_folders_are_pruned_after_their_days()
    {
        var versions = Path.Combine(Target, BackupJobDefinition.VersionsFolder);
        Write(versions, "2026-11-01 020000/a.txt", "old", s_old);
        Write(versions, "2026-12-15 020000/a.txt", "recent", s_old);
        Write(versions, "notes/readme.txt", "not a run", s_old);
        Write(Source, "a.txt", "a", s_old);

        Assert.Equal(["2026-11-01 020000"], BackupPlanner.ExpiredVersions(["2026-11-01 020000", "2026-12-15 020000", "notes"], 30, s_now));
        // versions off: the folders made before go after 30 days, newer ones stay
        Assert.Equal(["2026-11-01 020000"], BackupPlanner.ExpiredVersions(["2026-11-01 020000", "2026-12-15 020000"], 0, s_now));

        var job = await RunAsync(Job(BackupMode.Backup, keepDays: 30));
        Assert.Equal(1, job.Pruned);
        Assert.False(Exists(versions, "2026-11-01 020000"));
        Assert.True(Exists(versions, "2026-12-15 020000/a.txt"));
        Assert.True(Exists(versions, "notes/readme.txt"));
    }

    [Fact]
    public async Task Excluded_names_are_left_out_on_both_sides()
    {
        Write(Source, "a.txt", "a", s_old);
        Write(Source, "a.tmp", "tmp", s_old);
        Write(Source, "node_modules/lib.js", "lib", s_old);
        Write(Target, "keep.tmp", "target's own", s_old);
        Write(Target, "node_modules/other.js", "target's own", s_old);
        var definition = Job(BackupMode.Mirror, exclude: "*.tmp node_modules/");
        await RunAsync(definition);
        Assert.True(Exists(Target, "a.txt"));
        Assert.False(Exists(Target, "a.tmp"));
        Assert.False(Exists(Target, "node_modules/lib.js"));
        // excluded on the target too: the mirror does not delete them
        Assert.True(Exists(Target, "keep.tmp"));
        Assert.True(Exists(Target, "node_modules/other.js"));
    }

    [Fact]
    public async Task By_content_finds_a_change_that_keeps_size_and_time()
    {
        Write(Source, "a.txt", "AAAA", s_old);
        Write(Target, "a.txt", "BBBB", s_old);
        Assert.True((await BackupPlanner.PlanAsync(_registry, Job(BackupMode.Backup), s_now)).IsEmpty);
        var definition = Job(BackupMode.Backup);
        definition.ByContent = true;
        await RunAsync(definition);
        Assert.Equal("AAAA", Read(Target, "a.txt"));
    }

    [Fact]
    public async Task A_missing_source_fails_the_run()
    {
        var job = new BackupJob(_registry, Job(BackupMode.Mirror), s_now);
        await job.RunAsync();
        Assert.Equal(JobState.Failed, job.State);
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public async Task The_runner_writes_the_outcome_into_the_history()
    {
        Sample();
        var definition = Job(BackupMode.Mirror);
        var runner = new BackupRunner(_registry, job => job.RunAsync());
        var record = await runner.RunAsync(definition, s_now, scheduled: true);
        Assert.NotNull(record);
        Assert.Equal(BackupOutcome.Succeeded, record.Outcome);
        Assert.Equal(2, record.Copied);
        Assert.Equal(2, record.Deleted);
        Assert.Equal("new a".Length + "new file".Length, record.Bytes);
        Assert.Equal(s_now, definition.LastRun);
        Assert.Same(record, definition.Last);

        record = await runner.RunAsync(definition, s_now.AddHours(1), scheduled: false);
        Assert.Equal(BackupOutcome.NothingToDo, record!.Outcome);

        Directory.Delete(Source, recursive: true);
        record = await runner.RunAsync(definition, s_now.AddHours(2), scheduled: true);
        Assert.Equal(BackupOutcome.Failed, record!.Outcome);
        Assert.Contains("source", record.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, definition.History.Count);

        for (var i = 0; i < 30; i++)
        {
            definition.AddRun(new BackupRunRecord());
        }
        Assert.Equal(BackupJobDefinition.MaxHistory, definition.History.Count);
    }

    [Fact]
    public void Schedules_are_due_once_their_time_has_passed()
    {
        var created = new DateTime(2026, 12, 14, 12, 0, 0); // a Monday
        var daily = new BackupJobDefinition { Name = "d", Source = "/a", Target = "/b", Schedule = BackupSchedule.Daily, At = "02:30" };
        Assert.False(daily.IsDue(new DateTime(2026, 12, 14, 23, 0, 0), created)); // a new job waits for its time
        Assert.True(daily.IsDue(new DateTime(2026, 12, 15, 2, 31, 0), created));
        daily.LastRun = new DateTime(2026, 12, 15, 2, 31, 0);
        Assert.False(daily.IsDue(new DateTime(2026, 12, 15, 20, 0, 0), created));
        Assert.Equal(new DateTime(2026, 12, 16, 2, 30, 0), daily.NextRun(new DateTime(2026, 12, 15, 20, 0, 0), created));
        // missed while the program was closed: made up for once at the next start
        Assert.True(daily.IsDue(new DateTime(2026, 12, 18, 9, 0, 0), created));

        var hourly = new BackupJobDefinition { Name = "h", Source = "/a", Target = "/b", Schedule = BackupSchedule.Hourly, LastRun = new DateTime(2026, 12, 15, 9, 10, 0) };
        Assert.False(hourly.IsDue(new DateTime(2026, 12, 15, 9, 59, 0), created));
        Assert.True(hourly.IsDue(new DateTime(2026, 12, 15, 10, 0, 0), created));

        var weekly = new BackupJobDefinition { Name = "w", Source = "/a", Target = "/b", Schedule = BackupSchedule.Weekly, Day = DayOfWeek.Saturday, At = "03:00" };
        Assert.False(weekly.IsDue(new DateTime(2026, 12, 18, 9, 0, 0), created)); // Friday
        Assert.True(weekly.IsDue(new DateTime(2026, 12, 19, 3, 0, 0), created)); // Saturday 03:00
        Assert.Equal(new DateTime(2026, 12, 19, 3, 0, 0), weekly.NextRun(new DateTime(2026, 12, 16, 9, 0, 0), created));

        var manual = new BackupJobDefinition { Name = "m", Source = "/a", Target = "/b" };
        Assert.False(manual.IsDue(new DateTime(2027, 1, 1), created));
        Assert.Null(manual.NextRun(new DateTime(2027, 1, 1), created));

        Assert.Equal([daily], BackupRunner.Due([daily, hourly, weekly, manual], new DateTime(2026, 12, 18, 9, 5, 0), created).Where(j => j == daily));
    }

    [Fact]
    public void Problems_of_a_job()
    {
        Assert.Null(Job(BackupMode.Mirror).Problem());
        Assert.NotNull(new BackupJobDefinition { Name = "", Source = Source, Target = Target }.Problem());
        Assert.NotNull(new BackupJobDefinition { Name = "x", Source = "", Target = Target }.Problem());
        Assert.NotNull(new BackupJobDefinition { Name = "x", Source = Source, Target = Path.Combine(Source, "backup") }.Problem());
        Assert.NotNull(new BackupJobDefinition { Name = "x", Source = Source, Target = Target, Schedule = BackupSchedule.Daily, At = "soon" }.Problem());
        Assert.NotNull(new BackupJobDefinition { Name = "x", Source = Source, Target = Target, Exclude = "* | x" }.Problem());
        Assert.Null(new BackupJobDefinition { Name = "x", Source = Source, Target = "sftp://server/backup", Schedule = BackupSchedule.Weekly, At = "3:00" }.Problem());
    }
}
