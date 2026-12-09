namespace NextCommander.Core.Cleanup;

/// <summary>
/// The disk cleanup's rules for this system (user's request, 7 December 2026): the trash, the program's own leftovers,
/// browser caches, then the system's own caches, logs and crash reports of the user. The names and descriptions are
/// English; the language files translate them where they are shown.
/// </summary>
public static partial class CleanupCatalog
{
    /// <summary>Temp names the program itself uses ("NextCommander-edit-…", "nc-mtp-…", "fm-thumb-…").</summary>
    public static readonly IReadOnlyList<string> OwnTempPrefixes = ["NextCommander", "nc-", "fm-"];

    public static IReadOnlyList<CleanupRule> For(CleanupEnvironment environment)
    {
        var rules = new List<CleanupRule>();
        if (environment.TrashContents is not null)
        {
            rules.Add(new TrashRule("trash", "Trash", "Everything in the trash, deleted for good.") { Risk = CleanupRisk.Review });
        }
        AddOwn(environment, rules);
        AddBrowsers(environment, rules);
        switch (environment.Os)
        {
            case CleanupOs.Windows:
                AddWindows(environment, rules);
                AddWindowsSystem(environment, rules);
                break;
            case CleanupOs.MacOS:
                AddMac(environment, rules);
                AddMacSystem(environment, rules);
                break;
            default:
                AddLinux(environment, rules);
                AddLinuxSystem(environment, rules);
                break;
        }
        AddDeveloper(environment, rules);
        AddLarge(environment, rules);
        return rules;
    }

    private static bool IsOwnTemp(string name) => OwnTempPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private static string[] OwnTempRoots(CleanupEnvironment environment) =>
        string.IsNullOrEmpty(environment.OwnTemp) || string.Equals(environment.OwnTemp, environment.Temp, StringComparison.Ordinal) ? [environment.Temp] : [environment.Temp, environment.OwnTemp];

    private static void AddOwn(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        rules.Add(new PathRule("app.temp", CleanupCategory.AppOwn, "NextCommander's temp files", "Copies the program made to open, edit or preview files, older than a day.")
        {
            Roots = OwnTempRoots(environment),
            Include = IsOwnTemp,
            OlderThan = TimeSpan.FromDays(1),
        });
        if (environment.SettingsFolder is { } settings)
        {
            rules.Add(new PathRule("app.thumbs", CleanupCategory.AppOwn, "NextCommander's thumbnails", "Small pictures kept on the disk; made again when needed.")
            {
                Roots = [Path.Combine(settings, "thumbs")],
            });
            rules.Add(new PathRule("app.tiles", CleanupCategory.AppOwn, "Map tiles", "The map of photos' tiles; downloaded again when needed.")
            {
                Roots = [Path.Combine(settings, "tiles")],
            });
            rules.Add(new PathRule("app.logs", CleanupCategory.AppOwn, "NextCommander's old logs", "Logs not written for 30 days.")
            {
                Roots = [Path.Combine(settings, "logs")],
                OlderThan = TimeSpan.FromDays(30),
            });
            if (environment.LegacySettingsFolder is { } legacy && Directory.Exists(settings) && Path.GetDirectoryName(legacy) is { } parent
                && !string.Equals(Path.GetFullPath(legacy), Path.GetFullPath(settings), StringComparison.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(legacy);
                rules.Add(new PathRule("app.legacy", CleanupCategory.AppOwn, "Settings of the earlier name", "The FileManager settings folder, copied to NextCommander's at its first start.")
                {
                    Roots = [parent],
                    Include = n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase),
                    Delete = CleanupDelete.Trash,
                    Risk = CleanupRisk.Review,
                });
            }
        }
    }

    /// <summary>A browser: its cache folders and its process names.</summary>
    private sealed record Browser(string Id, string Name, string[] Roots, string[] Processes);

    private static IEnumerable<Browser> Browsers(CleanupEnvironment environment)
    {
        var home = environment.Home;
        switch (environment.Os)
        {
            case CleanupOs.Windows:
            {
                var local = environment.LocalAppData;
                string[] Chromium(string userData) =>
                    [Path.Combine(userData, "*", "Cache"), Path.Combine(userData, "*", "Code Cache"), Path.Combine(userData, "*", "GPUCache")];
                yield return new Browser("browser.chrome", "Google Chrome", Chromium(Path.Combine(local, "Google", "Chrome", "User Data")), ["chrome"]);
                yield return new Browser("browser.edge", "Microsoft Edge", Chromium(Path.Combine(local, "Microsoft", "Edge", "User Data")), ["msedge"]);
                yield return new Browser("browser.brave", "Brave", Chromium(Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")), ["brave"]);
                yield return new Browser("browser.firefox", "Firefox", [Path.Combine(local, "Mozilla", "Firefox", "Profiles", "*", "cache2")], ["firefox"]);
                break;
            }
            case CleanupOs.MacOS:
            {
                var caches = Path.Combine(home, "Library", "Caches");
                yield return new Browser("browser.chrome", "Google Chrome", [Path.Combine(caches, "Google", "Chrome")], ["Google Chrome"]);
                yield return new Browser("browser.edge", "Microsoft Edge", [Path.Combine(caches, "Microsoft Edge")], ["Microsoft Edge"]);
                yield return new Browser("browser.brave", "Brave", [Path.Combine(caches, "BraveSoftware", "Brave-Browser")], ["Brave Browser"]);
                yield return new Browser("browser.firefox", "Firefox", [Path.Combine(caches, "Firefox", "Profiles", "*", "cache2")], ["firefox"]);
                yield return new Browser("browser.safari", "Safari", [Path.Combine(caches, "com.apple.Safari")], ["Safari"]);
                break;
            }
            default:
            {
                var cache = environment.CacheHome;
                yield return new Browser("browser.chrome", "Google Chrome", [Path.Combine(cache, "google-chrome")], ["chrome"]);
                yield return new Browser("browser.chromium", "Chromium", [Path.Combine(cache, "chromium")], ["chromium"]);
                yield return new Browser("browser.edge", "Microsoft Edge", [Path.Combine(cache, "microsoft-edge")], ["msedge"]);
                yield return new Browser("browser.brave", "Brave", [Path.Combine(cache, "BraveSoftware")], ["brave"]);
                yield return new Browser("browser.firefox", "Firefox", [Path.Combine(cache, "mozilla", "firefox", "*", "cache2")], ["firefox"]);
                break;
            }
        }
    }

    /// <summary>The top-level cache folders the browser rules take (left out of the system's cache rule).</summary>
    private static readonly string[] s_macBrowserCaches = ["Google", "Microsoft Edge", "BraveSoftware", "Firefox", "com.apple.Safari"];

    private static readonly string[] s_linuxBrowserCaches = ["google-chrome", "chromium", "microsoft-edge", "BraveSoftware", "mozilla"];

    private static void AddBrowsers(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        foreach (var browser in Browsers(environment))
        {
            rules.Add(new PathRule(browser.Id, CleanupCategory.Browser, browser.Name, "Pages and pictures the browser keeps to open sites faster; passwords, history and cookies stay.")
            {
                Roots = browser.Roots,
                RunningPrograms = browser.Processes,
                ProgramName = browser.Name,
            });
        }
    }

    private static void AddWindows(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        var local = environment.LocalAppData;
        rules.Add(new PathRule("win.temp", CleanupCategory.SystemCache, "Temporary files", "Files programs left in your temp folder, older than a day.")
        {
            Roots = [environment.Temp],
            Include = name => !IsOwnTemp(name),
            OlderThan = TimeSpan.FromDays(1),
        });
        rules.Add(new PathRule("win.inetcache", CleanupCategory.SystemCache, "Internet cache", "Files Windows and its apps downloaded to show web content.")
        {
            Roots = [Path.Combine(local, "Microsoft", "Windows", "INetCache")],
        });
        rules.Add(new PathRule("win.thumbcache", CleanupCategory.SystemCache, "Thumbnail cache", "Explorer's small pictures; made again when needed (those in use are left).")
        {
            Roots = [Path.Combine(local, "Microsoft", "Windows", "Explorer")],
            Include = name => name.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".db", StringComparison.OrdinalIgnoreCase),
        });
        rules.Add(new PathRule("win.d3dscache", CleanupCategory.SystemCache, "Shader cache", "Graphics shaders programs compiled; compiled again when needed.")
        {
            Roots = [Path.Combine(local, "D3DSCache"), Path.Combine(local, "NVIDIA", "DXCache"), Path.Combine(local, "AMD", "DxCache")],
        });
        rules.Add(new PathRule("win.crashdumps", CleanupCategory.CrashReports, "Crash dumps", "Memory dumps programs left when they crashed.")
        {
            Roots = [Path.Combine(local, "CrashDumps")],
        });
        rules.Add(new PathRule("win.wer", CleanupCategory.CrashReports, "Error reports", "Windows Error Reporting's reports of crashed programs.")
        {
            Roots = [Path.Combine(local, "Microsoft", "Windows", "WER", "ReportArchive"), Path.Combine(local, "Microsoft", "Windows", "WER", "ReportQueue")],
        });
    }

    private static void AddMac(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        var library = Path.Combine(environment.Home, "Library");
        rules.Add(new PathRule("mac.caches", CleanupCategory.AppCache, "App caches", "Files apps keep to start and work faster (~/Library/Caches); made again when needed.")
        {
            Roots = [Path.Combine(library, "Caches")],
            Exclude = [.. s_macBrowserCaches, .. s_macDeveloperCaches],
        });
        rules.Add(new PathRule("mac.logs", CleanupCategory.Logs, "Logs and crash reports", "Logs and diagnostic reports of apps (~/Library/Logs).")
        {
            Roots = [Path.Combine(library, "Logs")],
        });
        rules.Add(new PathRule("mac.maildownloads", CleanupCategory.AppCache, "Mail attachments opened", "Copies of attachments Mail saved when they were opened; the mails keep theirs.")
        {
            Roots = [Path.Combine(library, "Containers", "com.apple.mail", "Data", "Library", "Mail Downloads")],
            Risk = CleanupRisk.Review,
        });
    }

    private static void AddLinux(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        rules.Add(new PathRule("linux.cache", CleanupCategory.AppCache, "App caches", "Files apps keep to start and work faster (~/.cache), thumbnails too; made again when needed.")
        {
            Roots = [environment.CacheHome],
            Exclude = [.. s_linuxBrowserCaches, .. s_linuxDeveloperCaches, "NextCommander"],
        });
    }
}

/// <summary>How a cleaning was started.</summary>
public enum CleanupRunKind
{
    ByHand,
    ByItself,
    WhileClosed,
}

/// <summary>One cleaning of the history (user's request, 7 December 2026): when, how much was freed, how it was started.</summary>
public sealed record CleanupRun(DateTime Time, long Freed, CleanupRunKind Kind);

/// <summary>The disk cleanup's switches (user's request, 7 December 2026), kept between runs.</summary>
public sealed class CleanupOptions
{
    /// <summary>The switches the user turned (rule id → on); the others follow the rule's risk.</summary>
    public Dictionary<string, bool> Choices { get; set; } = [];

    /// <summary>The folders searched for projects' build output (empty: the usual ones in the home folder).</summary>
    public List<string> ProjectFolders { get; set; } = [];

    /// <summary>A project's build output is offered when the project was not changed for this many days.</summary>
    public int ProjectDays { get; set; } = 30;

    /// <summary>Installers in Downloads are offered when older than this many days.</summary>
    public int OldDownloadDays { get; set; } = 30;

    /// <summary>Large files: at least this many megabytes ...</summary>
    public int LargeFileMegabytes { get; set; } = 500;

    /// <summary>... and not changed for this many days.</summary>
    public int LargeFileDays { get; set; } = 180;

    /// <summary>Items the user switched off in a list (large files, installers, backups), by path; kept for the next time.</summary>
    public List<string> LeftItems { get; set; } = [];

    /// <summary>How many switched-off items are kept at most (the oldest go first).</summary>
    public const int MaxLeftItems = 2000;

    /// <summary>How often the safe rules are cleaned by themselves (while the program runs).</summary>
    public CleanupSchedule Schedule { get; set; } = CleanupSchedule.Off;

    /// <summary>When the safe rules were last cleaned by themselves.</summary>
    public DateTime? LastAutoClean { get; set; }

    /// <summary>A strip in the main window when the home folder's disk is fuller than <see cref="WarnPercent"/>.</summary>
    public bool WarnWhenFull { get; set; } = true;

    public int WarnPercent { get; set; } = 90;

    /// <summary>The schedule kept also while the program is closed (a system task: <see cref="CleanupTask"/>).</summary>
    public bool WhileClosed { get; set; }

    /// <summary>The bytes freed while the program was closed, told by a strip at the next start (then zero).</summary>
    public long FreedWhileClosed { get; set; }

    /// <summary>The command of the system task put in place (null: none), so it is made again when the program moved.</summary>
    public string? TaskCommand { get; set; }

    /// <summary>The last cleanings, the newest last (<see cref="MaxHistory"/> at most).</summary>
    public List<CleanupRun> History { get; set; } = [];

    public const int MaxHistory = 30;

    /// <summary>Adds a cleaning to the history (the oldest go).</summary>
    public void AddRun(CleanupRun run)
    {
        History.Add(run);
        if (History.Count > MaxHistory)
        {
            History.RemoveRange(0, History.Count - MaxHistory);
        }
    }

    /// <summary>The bytes freed since a time (the history's).</summary>
    public long FreedSince(DateTime time) => History.Where(r => r.Time >= time).Sum(r => r.Freed);

    /// <summary>When the Task Scheduler task ends unless made longer (Windows; null elsewhere: those tasks do not end).</summary>
    public DateTime? TaskEnds { get; set; }

    /// <summary>The environment with the folders, days and sizes of these options.</summary>
    public CleanupEnvironment ApplyTo(CleanupEnvironment environment) => environment with
    {
        ProjectFolders = ProjectFolders.Count > 0 ? [.. ProjectFolders] : environment.ProjectFolders,
        ProjectAge = TimeSpan.FromDays(Math.Max(1, ProjectDays)),
        DownloadAge = TimeSpan.FromDays(Math.Max(1, OldDownloadDays)),
        LargeFileSize = Math.Max(1, LargeFileMegabytes) * 1024L * 1024,
        LargeFileAge = TimeSpan.FromDays(Math.Max(1, LargeFileDays)),
    };

    public bool IsChosen(CleanupRule rule) => Choices.TryGetValue(rule.Id, out var on) ? on : rule.Risk == CleanupRisk.Safe;

    public CleanupOptions Clone() => new() { Choices = new Dictionary<string, bool>(Choices), ProjectFolders = [.. ProjectFolders], ProjectDays = ProjectDays,
        OldDownloadDays = OldDownloadDays, LargeFileMegabytes = LargeFileMegabytes, LargeFileDays = LargeFileDays, LeftItems = [.. LeftItems],
        Schedule = Schedule, LastAutoClean = LastAutoClean, WarnWhenFull = WarnWhenFull, WarnPercent = WarnPercent,
        WhileClosed = WhileClosed, FreedWhileClosed = FreedWhileClosed, TaskCommand = TaskCommand, TaskEnds = TaskEnds, History = [.. History] };
}

/// <summary>Measures every rule, a few at a time.</summary>
public static class CleanupScanner
{
    public static async Task<IReadOnlyList<CleanupFinding>> ScanAsync(
        IReadOnlyList<CleanupRule> rules, CleanupEnvironment environment, Action<CleanupFinding>? found, CancellationToken cancellationToken)
    {
        var findings = new CleanupFinding?[rules.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, rules.Count), new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken },
            async (i, ct) =>
            {
                CleanupFinding finding;
                try
                {
                    finding = await rules[i].MeasureAsync(environment, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                {
                    finding = new CleanupFinding(rules[i], []) { Incomplete = true };
                }
                findings[i] = finding;
                found?.Invoke(finding);
            }).ConfigureAwait(false);
        return [.. findings.Select(f => f!)];
    }
}

/// <summary>Cleans rules by their ids: what the elevated helper runs for the system's rules.</summary>
public static class CleanupRunner
{
    /// <summary>
    /// The system's rules of <paramref name="ruleIds"/> (nothing else: the request names rules, never paths) measured
    /// again with the rights of the helper and cleaned; the errors.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RunSystemAsync(CleanupEnvironment environment, IReadOnlyCollection<string> ruleIds, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var rule in CleanupCatalog.For(environment).Where(r => r.Scope == CleanupScope.System && ruleIds.Contains(r.Id)))
        {
            try
            {
                var finding = await rule.MeasureAsync(environment, cancellationToken).ConfigureAwait(false);
                if (!finding.IsEmpty)
                {
                    errors.AddRange(await rule.CleanAsync(environment, finding, cancellationToken).ConfigureAwait(false));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                errors.Add($"{rule.Name}: {ex.Message}");
            }
        }
        return errors;
    }
}
