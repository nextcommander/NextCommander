using System.Text;

namespace NextCommander.Core.Config;

/// <summary>
/// A system task starting the program every hour with a switch while it is closed (the disk cleanup's, the backup
/// jobs'): no window, the work when it is due, then the process ends. The files and arguments of each system: a launchd
/// agent (macOS), a systemd user timer (Linux), a Task Scheduler task (Windows). On macOS and Linux the task runs the
/// program through <c>/bin/sh -c</c> and takes itself away when the program's file is gone; a Task Scheduler task ends
/// by itself after <see cref="Lifetime"/> unless the program makes it longer.
/// </summary>
/// <param name="Switch">The command line switch ("--cleanup").</param>
/// <param name="LaunchAgentLabel">The launchd label ("com.nextcommander.cleanup").</param>
/// <param name="SystemdName">The systemd units' name without extension ("nextcommander-cleanup").</param>
/// <param name="TaskName">The Task Scheduler task's name ("NextCommander disk cleanup").</param>
/// <param name="Description">The units' description.</param>
/// <param name="SettingsPlace">Where the user switches it, for the Task Scheduler's description.</param>
/// <param name="Format">The form of the task's files: a task of an earlier form is made again.</param>
public sealed record ProgramTask(string Switch, string LaunchAgentLabel, string SystemdName, string TaskName, string Description, string SettingsPlace, int Format)
{
    /// <summary>The disk cleanup while the program is closed (user's request, 7 December 2026).</summary>
    public static readonly ProgramTask Cleanup = new("--cleanup", "com.nextcommander.cleanup", "nextcommander-cleanup", "NextCommander disk cleanup",
        "NextCommander disk cleanup", "Configuration > Options > Operation > Disk cleanup", 3);

    /// <summary>The backup jobs while the program is closed (user's request, 20 December 2026).</summary>
    public static readonly ProgramTask Backup = new("--backup", "com.nextcommander.backup", "nextcommander-backup", "NextCommander backup jobs",
        "NextCommander backup jobs", "Tools > Backups", 1);

    /// <summary>
    /// How long a Task Scheduler task lives: Windows deletes it when this has passed (a portable copy deleted by hand
    /// leaves no task behind for long). Its own runs and the program's starts make it longer while the program is there.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    /// <summary>The task is made longer when less than this is left (about once a week).</summary>
    public static readonly TimeSpan RenewWithin = TimeSpan.FromDays(23);

    /// <summary>Whether a task ending then should be made longer now.</summary>
    public static bool NeedsRenewal(DateTime? ends, DateTime now) => ends is { } end && end - now < RenewWithin;

    /// <summary>
    /// The shell line the task runs on macOS and Linux: the program when it is still there, else the task takes itself
    /// away (the program was deleted without switching the task off).
    /// </summary>
    public static string SelfRemoving(IReadOnlyList<string> command, string removal) =>
        $"if [ -e {ShellQuote(command[^2])} ]; then exec {string.Join(' ', command.Select(ShellQuote))}; fi; {removal}";

    /// <summary>A word for the POSIX shell, in single quotes.</summary>
    public static string ShellQuote(string part) => "'" + part.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>The systemd user units' folder ($XDG_CONFIG_HOME/systemd/user).</summary>
    public static string SystemdFolder(string home, string? configHome) =>
        Path.Combine(string.IsNullOrEmpty(configHome) ? Path.Combine(home, ".config") : configHome, "systemd", "user");

    /// <summary>The text kept in the settings for the task in place: its form and command (another one is made again).</summary>
    public string CommandText(IReadOnlyList<string> command) => $"{Format}: {string.Join(' ', command)}";

    /// <summary>The launchd agent's file (~/Library/LaunchAgents).</summary>
    public string LaunchAgentPath(string home) => Path.Combine(home, "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

    /// <summary>
    /// The launchd agent: the command every hour, in the background, at a low priority; without the program it removes
    /// its file and itself.
    /// </summary>
    public string LaunchAgent(IReadOnlyList<string> command, string plistPath)
    {
        string[] arguments = ["/bin/sh", "-c", SelfRemoving(command, $"rm -f {ShellQuote(plistPath)}; launchctl remove {LaunchAgentLabel}")];
        var text = new StringBuilder();
        text.Append("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key>

            """);
        text.Append("  <string>").Append(XmlText(LaunchAgentLabel)).Append("</string>\n");
        text.Append("""
              <key>ProgramArguments</key>
              <array>

            """);
        foreach (var part in arguments)
        {
            text.Append("    <string>").Append(XmlText(part)).Append("</string>\n");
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

    /// <summary>The systemd service running the command once; without the program it removes the timer and itself.</summary>
    public string SystemdService(IReadOnlyList<string> command, string folder)
    {
        // a systemd unit is a Linux file: its paths are joined with "/" whatever system wrote it
        var service = folder.TrimEnd('/') + "/" + SystemdName + ".service";
        var timer = folder.TrimEnd('/') + "/" + SystemdName + ".timer";
        var line = SelfRemoving(command,
            $"systemctl --user disable {SystemdName}.timer; rm -f {ShellQuote(service)} {ShellQuote(timer)}; systemctl --user daemon-reload");
        return $"[Unit]\nDescription={Description}\n\n[Service]\nType=oneshot\nNice=10\nIOSchedulingClass=idle\nExecStart=/bin/sh -c "
            + SystemdQuote(line) + "\n";
    }

    /// <summary>The systemd timer: every hour, a time missed while the computer was off taken after the start.</summary>
    public string SystemdTimer() =>
        $"[Unit]\nDescription={Description}\n\n[Timer]\nOnCalendar=hourly\nPersistent=true\nRandomizedDelaySec=300\n\n[Install]\nWantedBy=timers.target\n";

    /// <summary>The schtasks arguments making (or replacing) the task from its XML file.</summary>
    public IReadOnlyList<string> TaskSchedulerCreate(string xmlPath) => ["/Create", "/F", "/TN", TaskName, "/XML", xmlPath];

    /// <summary>The schtasks arguments removing the task.</summary>
    public IReadOnlyList<string> TaskSchedulerDelete() => ["/Delete", "/F", "/TN", TaskName];

    /// <summary>
    /// The Task Scheduler task (saved as UTF-16 for schtasks): every hour from <paramref name="start"/> until
    /// <paramref name="end"/>, then deleted by Windows itself (DeleteExpiredTaskAfter); a missed hour runs when the
    /// computer is on again; in the user's session with the user's rights, at a low priority.
    /// </summary>
    public string TaskSchedulerXml(IReadOnlyList<string> command, DateTime start, DateTime end)
    {
        static string Time(DateTime time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        var arguments = string.Join(' ', command.Skip(1).Select(WindowsQuote));
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>{XmlText($"{Description} ({SettingsPlace})")}</Description>
              </RegistrationInfo>
              <Triggers>
                <TimeTrigger>
                  <Repetition>
                    <Interval>PT1H</Interval>
                    <StopAtDurationEnd>false</StopAtDurationEnd>
                  </Repetition>
                  <StartBoundary>{Time(start)}</StartBoundary>
                  <EndBoundary>{Time(end)}</EndBoundary>
                  <Enabled>true</Enabled>
                </TimeTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <DeleteExpiredTaskAfter>PT0S</DeleteExpiredTaskAfter>
                <ExecutionTimeLimit>PT2H</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{XmlText(command[0])}</Command>
                  <Arguments>{XmlText(arguments)}</Arguments>
                </Exec>
              </Actions>
            </Task>

            """;
    }

    /// <summary>A plist string's text: only &amp;, &lt; and &gt; escaped (the shell line's quotes stay as they are).</summary>
    private static string XmlText(string text) =>
        text.Replace("&", "&amp;", StringComparison.Ordinal).Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal);

    /// <summary>One word of ExecStart: in double quotes, with systemd's own % and $ doubled.</summary>
    private static string SystemdQuote(string part) =>
        "\"" + part.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("%", "%%", StringComparison.Ordinal).Replace("$", "$$", StringComparison.Ordinal) + "\"";

    private static string WindowsQuote(string part) =>
        part.Length > 0 && !part.Any(c => c is ' ' or '\t' or '"') ? part : "\"" + part.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
