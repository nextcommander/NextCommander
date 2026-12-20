using System.Diagnostics;
using NextCommander.Core.Config;

namespace NextCommander.App.Services;

/// <summary>
/// Puts a <see cref="ProgramTask"/> (the disk cleanup's, the backup jobs') in place or takes it away: the launchd agent
/// (macOS), the systemd user units (Linux), the Task Scheduler task (Windows). Shared by <see cref="CleanupWhileClosed"/>
/// and <see cref="BackupWhileClosed"/>.
/// </summary>
public static class SystemTasks
{
    /// <summary>Tests: runs a system program (launchctl, systemctl, schtasks) instead of starting it; its exit code.</summary>
    internal static Func<string, IReadOnlyList<string>, int>? RunOverride { get; set; }

    /// <summary>Whether a task ends unless made longer (the Task Scheduler's; tests: on elsewhere too).</summary>
    internal static bool TaskExpires { get; set; } = OperatingSystem.IsWindows();

    /// <summary>Tests: the home folder the tasks' files go to.</summary>
    internal static string? HomeOverride { get; set; }

    /// <summary>When a task put in place now ends (null: it does not).</summary>
    internal static DateTime? EndOfNewTask(DateTime now) => TaskExpires ? now + ProgramTask.Lifetime : null;

    /// <summary>Whether a window of the program is open (its single-window pipe answers, or another process of it runs).</summary>
    internal static bool IsProgramOpen(SettingsStore store)
    {
        if (SingleInstance.IsRunning(SingleInstance.PipeName(store.Directory)))
        {
            return true;
        }
        using var self = Process.GetCurrentProcess();
        var others = Process.GetProcessesByName(self.ProcessName);
        try
        {
            var tasks = TaskProcesses(store);
            return others.Any(p => p.Id != self.Id && !tasks.Contains(p.Id));
        }
        finally
        {
            foreach (var process in others)
            {
                process.Dispose();
            }
        }
    }

    /// <summary>The folder where each running task process leaves a file named after its process id.</summary>
    private static string TaskFolder(SettingsStore store) => Path.Combine(store.Directory, "tasks");

    /// <summary>The process ids of the tasks running now (the cleanup's and the backups' are not the program's window).</summary>
    private static HashSet<int> TaskProcesses(SettingsStore store)
    {
        var ids = new HashSet<int>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(TaskFolder(store)))
            {
                if (int.TryParse(Path.GetFileName(file), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id))
                {
                    ids.Add(id);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return ids;
    }

    /// <summary>
    /// Marks this process as a task's until disposed, so another task starting meanwhile (the cleanup's while a backup
    /// runs) does not take it for the program's window.
    /// </summary>
    internal static IDisposable MarkTaskProcess(SettingsStore store)
    {
        var path = Path.Combine(TaskFolder(store), Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            Directory.CreateDirectory(TaskFolder(store));
            File.WriteAllText(path, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        return new TaskMark(path);
    }

    private sealed class TaskMark(string path) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>The command a task runs: this program with its switch.</summary>
    internal static IReadOnlyList<string>? Command(ProgramTask task)
    {
        var program = Environment.ProcessPath;
        if (string.IsNullOrEmpty(program))
        {
            return null;
        }
        if (Path.GetFileNameWithoutExtension(program).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return AppRestart.ProgramDll() is { } dll ? [program, dll, task.Switch] : null;
        }
        return [program, task.Switch];
    }

    /// <summary>Puts the system task in place (<paramref name="on"/>) or takes it away; false when that failed.</summary>
    public static bool Register(ProgramTask task, bool on)
    {
        try
        {
            var home = HomeOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var command = Command(task);
            if (on && command is null)
            {
                return false;
            }
            if (OperatingSystem.IsMacOS())
            {
                return RegisterLaunchAgent(task, home, on ? command : null);
            }
            if (OperatingSystem.IsWindows())
            {
                return on ? RegisterScheduledTask(task, command!) : RunProgram("schtasks", task.TaskSchedulerDelete()) is 0 or 1; // 1: there was none
            }
            return RegisterSystemd(task, home, on ? command : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Serilog.Log.Warning(ex, "System task {Task}", task.TaskName);
            return false;
        }
    }

    private static bool RegisterScheduledTask(ProgramTask task, IReadOnlyList<string> command)
    {
        var now = DateTime.Now;
        var xml = PrivateTemp.FilePath("nc-task", ".xml");
        File.WriteAllText(xml, task.TaskSchedulerXml(command, now, now + ProgramTask.Lifetime), System.Text.Encoding.Unicode);
        try
        {
            return RunProgram("schtasks", task.TaskSchedulerCreate(xml)) == 0;
        }
        finally
        {
            File.Delete(xml);
        }
    }

    private static bool RegisterLaunchAgent(ProgramTask task, string home, IReadOnlyList<string>? command)
    {
        var path = task.LaunchAgentPath(home);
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
        File.WriteAllText(path, task.LaunchAgent(command, path));
        return RunProgram("launchctl", ["load", "-w", path]) == 0;
    }

    private static bool RegisterSystemd(ProgramTask task, string home, IReadOnlyList<string>? command)
    {
        var folder = ProgramTask.SystemdFolder(home, HomeOverride is null ? Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") : null);
        var service = Path.Combine(folder, task.SystemdName + ".service");
        var timer = Path.Combine(folder, task.SystemdName + ".timer");
        if (command is null)
        {
            if (File.Exists(timer))
            {
                RunProgram("systemctl", ["--user", "disable", "--now", task.SystemdName + ".timer"]);
            }
            File.Delete(timer);
            File.Delete(service);
            RunProgram("systemctl", ["--user", "daemon-reload"]);
            return true;
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(service, task.SystemdService(command, folder));
        File.WriteAllText(timer, task.SystemdTimer());
        RunProgram("systemctl", ["--user", "daemon-reload"]);
        return RunProgram("systemctl", ["--user", "enable", "--now", task.SystemdName + ".timer"]) == 0;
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
