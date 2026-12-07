using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;

namespace NextCommander.App.Tests;

/// <summary>The disk cleanup while the program is closed (user's request, 7 December 2026): the task's run and its files.</summary>
public sealed class CleanupWhileClosedTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        CleanupWhileClosed.RunOverride = null;
        CleanupWhileClosed.HomeOverride = null;
        CleanupWhileClosed.TaskExpires = OperatingSystem.IsWindows();
        _fx.Dispose();
    }

    private string Home => Path.Combine(_fx.Root, "home");

    private CleanupEnvironment Environment() => new()
    {
        Os = CleanupOs.Linux,
        Home = Home,
        Temp = Path.Combine(_fx.Root, "temp"),
        CacheHome = Path.Combine(Home, ".cache"),
        Protected = [Home],
        IsRunning = _ => false,
        SystemRoot = Path.Combine(_fx.Root, "system"),
        FindProgram = _ => null,
    };

    private string Cache(string name, int bytes)
    {
        var path = Path.Combine(Home, ".cache", "x", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    [AvaloniaFact]
    public void The_task_cleans_when_due_and_only_while_the_program_is_closed()
    {
        var store = new SettingsStore(Path.Combine(_fx.Root, "task-settings"));
        Assert.Equal(0, CleanupWhileClosed.Run(store, Environment, programOpen: false));
        Assert.False(File.Exists(store.FilePath)); // no settings: nothing written

        var settings = new AppSettings();
        settings.DiskCleanup.Schedule = CleanupSchedule.Weekly;
        settings.DiskCleanup.WhileClosed = true;
        store.Save(settings);
        var cache = Cache("a.bin", 3000);

        CleanupWhileClosed.Run(store, Environment, programOpen: true);
        Assert.True(File.Exists(cache)); // the open program cleans itself

        Assert.Equal(0, CleanupWhileClosed.Run(store, Environment, programOpen: false));
        Assert.False(File.Exists(cache));
        var after = store.TryRead()!.DiskCleanup;
        Assert.NotNull(after.LastAutoClean);
        Assert.Equal(3000, after.FreedWhileClosed);
        Assert.Equal(new CleanupRun(after.History[0].Time, 3000, CleanupRunKind.WhileClosed), Assert.Single(after.History));

        var later = Cache("b.bin", 10);
        CleanupWhileClosed.Run(store, Environment, programOpen: false);
        Assert.True(File.Exists(later)); // not due again this week

        settings = store.TryRead()!;
        settings.DiskCleanup.WhileClosed = false;
        settings.DiskCleanup.LastAutoClean = null;
        store.Save(settings);
        CleanupWhileClosed.Run(store, Environment, programOpen: false);
        Assert.True(File.Exists(later)); // switched off
    }

    [AvaloniaFact]
    public void The_task_is_put_in_place_and_taken_away()
    {
        var calls = new List<string>();
        string? taskXml = null;
        CleanupWhileClosed.RunOverride = (program, arguments) =>
        {
            calls.Add(program + " " + string.Join(' ', arguments));
            // the task comes from an XML file (schtasks /XML), deleted after the call: read while it is there
            if (arguments.ToList() is var list && list.IndexOf("/XML") is >= 0 and var at && at + 1 < list.Count)
            {
                taskXml = File.ReadAllText(list[at + 1]);
            }
            return 0;
        };
        CleanupWhileClosed.HomeOverride = Home;
        Assert.True(CleanupWhileClosed.Register(true));
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains(calls, c => c.StartsWith("schtasks /Create", StringComparison.Ordinal) && c.Contains("/XML", StringComparison.Ordinal));
            Assert.NotNull(taskXml);
            var task = System.Xml.Linq.XDocument.Parse(taskXml);
            System.Xml.Linq.XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            Assert.Contains(CleanupTask.Switch, task.Descendants(ns + "Arguments").Single().Value, StringComparison.Ordinal);
            Assert.False(string.IsNullOrEmpty(task.Descendants(ns + "Command").Single().Value)); // the program itself
        }
        else
        {
            var file = OperatingSystem.IsMacOS() ? CleanupTask.LaunchAgentPath(Home)
                : Path.Combine(CleanupTask.SystemdFolder(Home, null), CleanupTask.SystemdName + ".timer");
            Assert.True(File.Exists(file));
            if (OperatingSystem.IsMacOS())
            {
                // launchd reads it: the system's own check of the property list
                using var lint = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("plutil", ["-lint", file]) { RedirectStandardOutput = true })!;
                lint.WaitForExit();
                Assert.Equal(0, lint.ExitCode);
            }
            Assert.Contains(calls, c => c.Contains("load -w", StringComparison.Ordinal) || c.Contains("enable --now", StringComparison.Ordinal));
        }
        calls.Clear();
        Assert.True(CleanupWhileClosed.Register(false));
        if (OperatingSystem.IsWindows())
        {
            Assert.Contains(calls, c => c.StartsWith("schtasks /Delete", StringComparison.Ordinal));
        }
        else
        {
            Assert.False(File.Exists(OperatingSystem.IsMacOS() ? CleanupTask.LaunchAgentPath(Home)
                : Path.Combine(CleanupTask.SystemdFolder(Home, null), CleanupTask.SystemdName + ".timer")));
        }
    }

    [AvaloniaFact]
    public async Task The_main_window_sets_the_task_and_tells_what_was_freed_while_closed()
    {
        var (_, vm) = await _fx.OpenAsync();
        var asked = new List<bool>();
        vm.CleanupTaskOverride = on =>
        {
            asked.Add(on);
            return true;
        };
        var options = vm.Settings.DiskCleanup;
        options.FreedWhileClosed = 5 * 1024 * 1024;
        options.Schedule = CleanupSchedule.Daily;
        options.WhileClosed = true;
        options.LastAutoClean = DateTime.Now; // not due: the loop does nothing
        vm.CleanupStartDelay = TimeSpan.FromHours(1);
        vm.ApplyCleanupSchedule();
        Assert.Contains("While the program was closed, disk cleanup freed", vm.Notice?.Text, StringComparison.Ordinal);
        Assert.Equal(0, options.FreedWhileClosed);
        await vm.CleanupTaskChange!;
        Assert.Equal([true], asked);
        Assert.NotNull(options.TaskCommand);

        vm.ApplyCleanupSchedule();
        Assert.Single(asked); // in place already

        options.WhileClosed = false;
        vm.ApplyCleanupSchedule();
        await vm.CleanupTaskChange!;
        Assert.Equal([true, false], asked);
        Assert.Null(options.TaskCommand);
        vm.StopCleanupSchedule();
    }

    [AvaloniaFact]
    public async Task A_task_that_ends_is_made_longer_while_the_program_is_there()
    {
        var calls = 0;
        CleanupWhileClosed.RunOverride = (_, _) =>
        {
            calls++;
            return 0;
        };
        CleanupWhileClosed.HomeOverride = Home;
        CleanupWhileClosed.TaskExpires = true; // as the Task Scheduler's

        var store = new SettingsStore(Path.Combine(_fx.Root, "task-settings"));
        var settings = new AppSettings();
        var options = settings.DiskCleanup;
        options.Schedule = CleanupSchedule.Weekly;
        options.WhileClosed = true;
        options.LastAutoClean = DateTime.Now; // not due
        options.TaskCommand = "3: program --cleanup";
        options.TaskEnds = DateTime.Now.AddDays(5);
        store.Save(settings);
        CleanupWhileClosed.Run(store, Environment, programOpen: false);
        Assert.True(calls > 0);
        var ends = store.TryRead()!.DiskCleanup.TaskEnds!.Value;
        Assert.InRange(ends, DateTime.Now.AddDays(29), DateTime.Now.AddDays(31));
        calls = 0;
        CleanupWhileClosed.Run(store, Environment, programOpen: false);
        Assert.Equal(0, calls); // far from its end: left alone

        var (_, vm) = await _fx.OpenAsync();
        var asked = 0;
        vm.CleanupTaskOverride = _ =>
        {
            asked++;
            return true;
        };
        vm.CleanupStartDelay = TimeSpan.FromHours(1);
        var mine = vm.Settings.DiskCleanup;
        mine.Schedule = CleanupSchedule.Daily;
        mine.WhileClosed = true;
        mine.LastAutoClean = DateTime.Now;
        vm.ApplyCleanupSchedule();
        await vm.CleanupTaskChange!;
        Assert.Equal(1, asked);
        Assert.NotNull(mine.TaskEnds);
        mine.TaskEnds = DateTime.Now.AddDays(2); // the program was not started for weeks
        vm.ApplyCleanupSchedule();
        await vm.CleanupTaskChange!;
        Assert.Equal(2, asked);
        Assert.InRange(mine.TaskEnds!.Value, DateTime.Now.AddDays(29), DateTime.Now.AddDays(31));
        vm.StopCleanupSchedule();
    }
}
