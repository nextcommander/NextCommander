using System.Diagnostics;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Config;

namespace NextCommander.App.Services;

/// <summary>
/// The disk cleanup while the program is closed (user's request, 7 December 2026): <see cref="Run"/> is the process the
/// system task starts (<see cref="CleanupTask.Switch"/>, no window); <see cref="Register"/> puts the task in place or
/// takes it away as the settings say.
/// </summary>
public static class CleanupWhileClosed
{
    /// <summary>Tests: runs a system program (launchctl, systemctl, schtasks) instead of starting it; its exit code.</summary>
    internal static Func<string, IReadOnlyList<string>, int>? RunOverride { get; set; }

    /// <summary>Whether the task ends unless made longer (the Task Scheduler's; tests: on elsewhere too).</summary>
    internal static bool TaskExpires { get; set; } = OperatingSystem.IsWindows();

    /// <summary>When a task put in place now ends (null: it does not).</summary>
    internal static DateTime? EndOfNewTask(DateTime now) => TaskExpires ? now + CleanupTask.Lifetime : null;

    /// <summary>Tests: the home folder the task's files go to.</summary>
    internal static string? HomeOverride { get; set; }

    /// <summary>
    /// The task's run: nothing while the program is open (it cleans itself) or when the schedule is not due; else the
    /// safe rules are cleaned, the time and the bytes freed written into the settings. The process's exit code.
    /// </summary>
    public static int Run(SettingsStore? store = null, Func<CleanupEnvironment>? environment = null, bool? programOpen = null)
    {
        store ??= new SettingsStore();
        if (programOpen ?? IsProgramOpen(store))
        {
            return 0;
        }
        var settings = store.TryRead();
        var options = settings?.DiskCleanup;
        if (settings is null || options is null || !options.WhileClosed)
        {
            return 0;
        }
        // the task's end moved on while the program is there (a deleted program's task ends by itself)
        DateTime? renewed = null;
        if (options.TaskCommand is not null && CleanupTask.NeedsRenewal(options.TaskEnds, DateTime.Now))
        {
            var ends = EndOfNewTask(DateTime.Now);
            if (Register(true))
            {
                renewed = ends;
            }
        }
        if (!CleanupAuto.IsDue(options.Schedule, options.LastAutoClean, DateTime.Now))
        {
            if (renewed is not null)
            {
                options.TaskEnds = renewed;
                return Save(store, settings);
            }
            return 0;
        }
        var legacy = Path.Combine(Path.GetDirectoryName(store.Directory.TrimEnd(Path.DirectorySeparatorChar)) ?? string.Empty, SettingsStore.LegacyAppFolderName);
        var env = options.ApplyTo(environment?.Invoke() ?? CleanupEnvironment.Current(store.Directory, Directory.Exists(legacy) ? legacy : null, null));
        var rules = CleanupAuto.Rules(CleanupCatalog.For(env), options);
        long freed;
        try
        {
            freed = CleanupAuto.RunAsync(rules, env, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            freed = 0;
        }
        // read again: the file may have changed while cleaning (the program started and closed)
        settings = store.TryRead() ?? settings;
        settings.DiskCleanup.LastAutoClean = DateTime.Now;
        settings.DiskCleanup.FreedWhileClosed += freed;
        settings.DiskCleanup.AddRun(new CleanupRun(DateTime.Now, freed, CleanupRunKind.WhileClosed));
        if (renewed is not null)
        {
            settings.DiskCleanup.TaskEnds = renewed;
        }
        return Save(store, settings);
    }

    private static int Save(SettingsStore store, AppSettings settings)
    {
        try
        {
            store.Save(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
        return 0;
    }

    /// <summary>Whether a window of the program is open (its single-window pipe answers, or another process of it runs).</summary>
    private static bool IsProgramOpen(SettingsStore store)
    {
        if (SingleInstance.IsRunning(SingleInstance.PipeName(store.Directory)))
        {
            return true;
        }
        using var self = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(self.ProcessName);
        try
        {
            return others.Any(p => p.Id != self.Id);
        }
        finally
        {
            foreach (var process in others)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>The command the task runs: this program with the switch.</summary>
    internal static IReadOnlyList<string>? Command()
    {
        var program = Environment.ProcessPath;
        if (string.IsNullOrEmpty(program))
        {
            return null;
        }
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return AppRestart.ProgramDll() is { } dll ? [program, dll, CleanupTask.Switch] : null;
        }
        return [program, CleanupTask.Switch];
    }

    /// <summary>Puts the system task in place (<paramref name="on"/>) or takes it away; false when that failed.</summary>
    public static bool Register(bool on)
    {
        try
        {
            var home = HomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var command = Command();
            if (on && command is null)
            {
                return false;
            }
            if (OperatingSystem.IsMacOS())
            {
                return RegisterLaunchAgent(home, on ? command : null);
            }
            if (OperatingSystem.IsWindows())
            {
                return on ? RegisterScheduledTask(command!) : RunProgram("schtasks", CleanupTask.TaskSchedulerDelete()) is 0 or 1; // 1: there was none
            }
            return RegisterSystemd(home, on ? command : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Serilog.Log.Warning(ex, "Disk cleanup's system task");
            return false;
        }
    }

    private static bool RegisterScheduledTask(IReadOnlyList<string> command)
    {
        var now = DateTime.Now;
        var xml = Path.Combine(Path.GetTempPath(), $"nc-cleanup-task-{Environment.ProcessId}.xml");
        File.WriteAllText(xml, CleanupTask.TaskSchedulerXml(command, now, now + CleanupTask.Lifetime), System.Text.Encoding.Unicode);
        try
        {
            return RunProgram("schtasks", CleanupTask.TaskSchedulerCreate(xml)) == 0;
        }
        finally
        {
            File.Delete(xml);
        }
    }

    private static bool RegisterLaunchAgent(string home, IReadOnlyList<string>? command)
    {
        var path = CleanupTask.LaunchAgentPath(home);
        if (File.Exists(path))
        {
            RunProgram("launchctl", ["unload", path]);
        }
        if (command is null)
        {
            File.Delete(path);
            return true;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, CleanupTask.LaunchAgent(command, path));
        return RunProgram("launchctl", ["load", "-w", path]) == 0;
    }

    private static bool RegisterSystemd(string home, IReadOnlyList<string>? command)
    {
        var folder = CleanupTask.SystemdFolder(home, HomeOverride is null ? Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") : null);
        var service = Path.Combine(folder, CleanupTask.SystemdName + ".service");
        var timer = Path.Combine(folder, CleanupTask.SystemdName + ".timer");
        if (command is null)
        {
            if (File.Exists(timer))
            {
                RunProgram("systemctl", ["--user", "disable", "--now", CleanupTask.SystemdName + ".timer"]);
            }
            File.Delete(timer);
            File.Delete(service);
            RunProgram("systemctl", ["--user", "daemon-reload"]);
            return true;
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(service, CleanupTask.SystemdService(command, folder));
        File.WriteAllText(timer, CleanupTask.SystemdTimer());
        RunProgram("systemctl", ["--user", "daemon-reload"]);
        return RunProgram("systemctl", ["--user", "enable", "--now", CleanupTask.SystemdName + ".timer"]) == 0;
    }

    private static int RunProgram(string program, IReadOnlyList<string> arguments)
    {
        if (RunOverride is { } fake)
        {
            return fake(program, arguments);
        }
        var info = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException(program);
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            return -1;
        }
        return process.ExitCode;
    }
}
