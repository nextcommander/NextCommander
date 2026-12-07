using System.Security;
using System.Text;

namespace NextCommander.Core.Cleanup;

/// <summary>
/// The system task running the disk cleanup by itself while the program is closed (user's request, 7 December 2026):
/// every hour the program is started with <see cref="Switch"/>, cleans when the schedule says it is due and exits at
/// once otherwise (and while the program is open: then the program does it). The files and arguments of each system:
/// a launchd agent (macOS), a systemd user timer (Linux), a Task Scheduler task (Windows).
/// </summary>
public static class CleanupTask
{
    /// <summary>The command line switch: no window, the cleaning when due, then the process ends.</summary>
    public const string Switch = "--cleanup";

    public const string LaunchAgentLabel = "com.nextcommander.cleanup";

    public const string SystemdName = "nextcommander-cleanup";

    public const string TaskName = "NextCommander disk cleanup";

    /// <summary>The launchd agent's file (~/Library/LaunchAgents).</summary>
    public static string LaunchAgentPath(string home) => Path.Combine(home, "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

    /// <summary>The systemd user units' folder ($XDG_CONFIG_HOME/systemd/user).</summary>
    public static string SystemdFolder(string home, string? configHome) =>
        Path.Combine(string.IsNullOrEmpty(configHome) ? Path.Combine(home, ".config") : configHome, "systemd", "user");

    /// <summary>The launchd agent: the command every hour, in the background, at a low priority.</summary>
    public static string LaunchAgent(IReadOnlyList<string> command)
    {
        var text = new StringBuilder();
        text.Append("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key>
              <string>com.nextcommander.cleanup</string>
              <key>ProgramArguments</key>
              <array>

            """);
        foreach (var part in command)
        {
            text.Append("    <string>").Append(SecurityElement.Escape(part)).Append("</string>\n");
        }
        text.Append("""
              </array>
              <key>StartInterval</key>
              <integer>3600</integer>
              <key>ProcessType</key>
              <string>Background</string>
              <key>LowPriorityIO</key>
              <true/>
              <key>Nice</key>
              <integer>10</integer>
            </dict>
            </plist>

            """);
        return text.ToString();
    }

    /// <summary>The systemd service running the command once.</summary>
    public static string SystemdService(IReadOnlyList<string> command) =>
        "[Unit]\nDescription=NextCommander disk cleanup\n\n[Service]\nType=oneshot\nNice=10\nIOSchedulingClass=idle\nExecStart="
        + string.Join(' ', command.Select(SystemdQuote)) + "\n";

    /// <summary>The systemd timer: every hour, a time missed while the computer was off taken after the start.</summary>
    public static string SystemdTimer() =>
        "[Unit]\nDescription=NextCommander disk cleanup\n\n[Timer]\nOnCalendar=hourly\nPersistent=true\nRandomizedDelaySec=300\n\n[Install]\nWantedBy=timers.target\n";

    /// <summary>The schtasks arguments making (or replacing) the hourly task.</summary>
    public static IReadOnlyList<string> TaskSchedulerCreate(IReadOnlyList<string> command) =>
        ["/Create", "/F", "/SC", "HOURLY", "/TN", TaskName, "/TR", string.Join(' ', command.Select(WindowsQuote))];

    /// <summary>The schtasks arguments removing the task.</summary>
    public static IReadOnlyList<string> TaskSchedulerDelete() => ["/Delete", "/F", "/TN", TaskName];

    private static string SystemdQuote(string part) =>
        part.Length > 0 && part.All(c => char.IsLetterOrDigit(c) || c is '/' or '.' or '-' or '_' or '+' or ':' or '@')
            ? part.Replace("%", "%%", StringComparison.Ordinal)
            : "\"" + part.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal).Replace("%", "%%", StringComparison.Ordinal) + "\"";

    private static string WindowsQuote(string part) =>
        part.Length > 0 && !part.Any(c => c is ' ' or '\t' or '"') ? part : "\"" + part.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
