using NextCommander.Core.Config;

namespace NextCommander.Core.Cleanup;

/// <summary>
/// The system task running the disk cleanup by itself while the program is closed (user's request, 7 December 2026):
/// every hour the program is started with <see cref="Switch"/>, cleans when the schedule says it is due and exits at
/// once otherwise (and while the program is open: then the program does it). The files themselves are
/// <see cref="ProgramTask"/>'s (<see cref="ProgramTask.Cleanup"/>), shared with the backup jobs' task.
/// </summary>
public static class CleanupTask
{
    private static ProgramTask Task => ProgramTask.Cleanup;

    /// <summary>The command line switch: no window, the cleaning when due, then the process ends.</summary>
    public const string Switch = "--cleanup";

    public const string LaunchAgentLabel = "com.nextcommander.cleanup";

    public const string SystemdName = "nextcommander-cleanup";

    public const string TaskName = "NextCommander disk cleanup";

    /// <summary>The form of the task's files: a task of an earlier form is made again.</summary>
    public const int Format = 3;

    /// <inheritdoc cref="ProgramTask.Lifetime"/>
    public static TimeSpan Lifetime => ProgramTask.Lifetime;

    /// <inheritdoc cref="ProgramTask.RenewWithin"/>
    public static TimeSpan RenewWithin => ProgramTask.RenewWithin;

    /// <summary>Whether a task ending then should be made longer now.</summary>
    public static bool NeedsRenewal(DateTime? ends, DateTime now) => ProgramTask.NeedsRenewal(ends, now);

    /// <inheritdoc cref="ProgramTask.SelfRemoving"/>
    public static string SelfRemoving(IReadOnlyList<string> command, string removal) => ProgramTask.SelfRemoving(command, removal);

    /// <summary>A word for the POSIX shell, in single quotes.</summary>
    public static string ShellQuote(string part) => ProgramTask.ShellQuote(part);

    /// <summary>The launchd agent's file (~/Library/LaunchAgents).</summary>
    public static string LaunchAgentPath(string home) => Task.LaunchAgentPath(home);

    /// <summary>The systemd user units' folder ($XDG_CONFIG_HOME/systemd/user).</summary>
    public static string SystemdFolder(string home, string? configHome) => ProgramTask.SystemdFolder(home, configHome);

    /// <inheritdoc cref="ProgramTask.LaunchAgent"/>
    public static string LaunchAgent(IReadOnlyList<string> command, string plistPath) => Task.LaunchAgent(command, plistPath);

    /// <inheritdoc cref="ProgramTask.SystemdService"/>
    public static string SystemdService(IReadOnlyList<string> command, string folder) => Task.SystemdService(command, folder);

    /// <inheritdoc cref="ProgramTask.SystemdTimer"/>
    public static string SystemdTimer() => Task.SystemdTimer();

    /// <inheritdoc cref="ProgramTask.TaskSchedulerCreate"/>
    public static IReadOnlyList<string> TaskSchedulerCreate(string xmlPath) => Task.TaskSchedulerCreate(xmlPath);

    /// <inheritdoc cref="ProgramTask.TaskSchedulerXml"/>
    public static string TaskSchedulerXml(IReadOnlyList<string> command, DateTime start, DateTime end) => Task.TaskSchedulerXml(command, start, end);

    /// <inheritdoc cref="ProgramTask.TaskSchedulerDelete"/>
    public static IReadOnlyList<string> TaskSchedulerDelete() => Task.TaskSchedulerDelete();
}
