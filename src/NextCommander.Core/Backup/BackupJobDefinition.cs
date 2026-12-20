using System.Globalization;
using System.Text.Json.Serialization;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Backup;

/// <summary>What a backup job makes of its target.</summary>
public enum BackupMode
{
    /// <summary>The target is made like the source: new and changed files copied, files gone from the source deleted.</summary>
    Mirror,

    /// <summary>New and changed files are copied; nothing is ever deleted from the target.</summary>
    Backup,
}

/// <summary>When a backup job runs by itself.</summary>
public enum BackupSchedule
{
    /// <summary>Only when the user runs it.</summary>
    Manual,

    /// <summary>Once an hour.</summary>
    Hourly,

    /// <summary>Every day at <see cref="BackupJobDefinition.At"/>.</summary>
    Daily,

    /// <summary>Every week on <see cref="BackupJobDefinition.Day"/> at <see cref="BackupJobDefinition.At"/>.</summary>
    Weekly,
}

/// <summary>How a run of a backup job ended.</summary>
public enum BackupOutcome
{
    /// <summary>Everything was done.</summary>
    Succeeded,

    /// <summary>The source and the target were alike already.</summary>
    NothingToDo,

    /// <summary>Done, but some files failed.</summary>
    CompletedWithErrors,

    /// <summary>The run could not be done (the source or target missing, the server not answering ...).</summary>
    Failed,

    /// <summary>The user stopped it.</summary>
    Cancelled,
}

/// <summary>One run of a backup job (its history keeps the last <see cref="BackupJobDefinition.MaxHistory"/>).</summary>
public sealed class BackupRunRecord
{
    /// <summary>When the run started (local time).</summary>
    public DateTime Started { get; set; }

    /// <summary>How long it took.</summary>
    public TimeSpan Duration { get; set; }

    public BackupOutcome Outcome { get; set; }

    /// <summary>The run was started by the schedule (not by the user).</summary>
    public bool Scheduled { get; set; }

    /// <summary>The run was made by the system task while the program was closed (<see cref="BackupClosedRuns"/>).</summary>
    public bool WhileClosed { get; set; }

    /// <summary>Files copied to the target.</summary>
    public int Copied { get; set; }

    /// <summary>Files and folders deleted from the target (mirror only).</summary>
    public int Deleted { get; set; }

    /// <summary>Replaced or deleted target items kept in the versions folder.</summary>
    public int Versioned { get; set; }

    /// <summary>Old version folders removed.</summary>
    public int Pruned { get; set; }

    /// <summary>Bytes copied.</summary>
    public long Bytes { get; set; }

    /// <summary>Files that failed.</summary>
    public int Errors { get; set; }

    /// <summary>Why the run failed, or its first error.</summary>
    public string? Message { get; set; }

    /// <summary>The run went wrong (failed, or files failed).</summary>
    [JsonIgnore]
    public bool IsProblem => Outcome is BackupOutcome.Failed or BackupOutcome.CompletedWithErrors;
}

/// <summary>
/// A backup job (user's request, 20 December 2026): a source folder copied to a target folder (any places: a local folder,
/// a server, a cloud drive ...) as a mirror or as a backup that never deletes, on a schedule or by hand; replaced and
/// deleted target files can be kept in <c>&lt;target&gt;/.nc-versions/&lt;yyyy-MM-dd HHmmss&gt;/...</c> for some days.
/// Kept in <c>AppSettings.BackupJobs</c>.
/// </summary>
public sealed class BackupJobDefinition
{
    /// <summary>The versions folder at the target's root (never copied, compared or deleted).</summary>
    public const string VersionsFolder = ".nc-versions";

    /// <summary>The form of a version folder's name (a run's local start time).</summary>
    public const string VersionStampFormat = "yyyy-MM-dd HHmmss";

    /// <summary>How many runs the history keeps.</summary>
    public const int MaxHistory = 20;

    public string Name { get; set; } = string.Empty;

    /// <summary>The folder copied (a <see cref="VfsPath"/> text).</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>The folder copied into (a <see cref="VfsPath"/> text); made when it is not there.</summary>
    public string Target { get; set; } = string.Empty;

    public BackupMode Mode { get; set; } = BackupMode.Backup;

    /// <summary>Files of the same size and time are compared by their bytes too (slow, exact).</summary>
    public bool ByContent { get; set; }

    /// <summary>Names left out on both sides: "*.tmp node_modules\ .DS_Store" (a name ending in \ or / is a folder).</summary>
    public string Exclude { get; set; } = string.Empty;

    public BackupSchedule Schedule { get; set; } = BackupSchedule.Manual;

    /// <summary>The time of day of a daily or weekly run ("02:00").</summary>
    public string At { get; set; } = "02:00";

    /// <summary>The day of a weekly run.</summary>
    public DayOfWeek Day { get; set; } = DayOfWeek.Sunday;

    /// <summary>Replaced and deleted target files are kept this many days in the versions folder; 0: they are not kept.</summary>
    public int KeepVersionsDays { get; set; } = 30;

    /// <summary>
    /// A scheduled job also runs while the program is closed, through the system task <c>--backup</c> (user's request,
    /// 20 December 2026).
    /// </summary>
    public bool RunWhileClosed { get; set; }

    /// <summary>When the job was made (local time): a scheduled time before it is not made up for.</summary>
    public DateTime? Created { get; set; }

    /// <summary>When the job last started (local time); null: never.</summary>
    public DateTime? LastRun { get; set; }

    /// <summary>The last runs, the newest first.</summary>
    public List<BackupRunRecord> History { get; set; } = [];

    /// <summary>The last run, or null.</summary>
    [JsonIgnore]
    public BackupRunRecord? Last => History.Count > 0 ? History[0] : null;

    /// <summary>The time of day of <see cref="At"/>, or null when it is not one ("2:30", "02:30", "14:05").</summary>
    [JsonIgnore]
    public TimeSpan? TimeOfDay =>
        TimeSpan.TryParseExact(At.Trim(), ["h\\:mm", "hh\\:mm"], CultureInfo.InvariantCulture, out var time) && time < TimeSpan.FromDays(1) ? time : null;

    /// <summary>Adds a run at the top of the history (the oldest beyond <see cref="MaxHistory"/> go).</summary>
    public void AddRun(BackupRunRecord run)
    {
        History.Insert(0, run);
        if (History.Count > MaxHistory)
        {
            History.RemoveRange(MaxHistory, History.Count - MaxHistory);
        }
    }

    /// <summary>The last scheduled time at or before <paramref name="now"/>, or null (manual, or no time of day).</summary>
    public DateTime? LastSlot(DateTime now)
    {
        switch (Schedule)
        {
            case BackupSchedule.Hourly:
                return new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Kind);
            case BackupSchedule.Daily when TimeOfDay is { } time:
            {
                var slot = now.Date + time;
                return slot > now ? slot.AddDays(-1) : slot;
            }
            case BackupSchedule.Weekly when TimeOfDay is { } time:
            {
                var slot = now.Date.AddDays(-(((int)now.DayOfWeek - (int)Day + 7) % 7)) + time;
                return slot > now ? slot.AddDays(-7) : slot;
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// Whether the job is due at <paramref name="now"/>: the last scheduled time that has passed is after its last run
    /// (or after it was made; <paramref name="since"/> when neither is known). A time missed while the program was closed
    /// is made up for once at the next start.
    /// </summary>
    public bool IsDue(DateTime now, DateTime since) =>
        LastSlot(now) is { } slot && slot > (LastRun ?? Created ?? since) && Problem() is null;

    /// <summary>The next scheduled run after <paramref name="now"/> (now when it is due), or null for a manual job.</summary>
    public DateTime? NextRun(DateTime now, DateTime since)
    {
        if (LastSlot(now) is not { } slot)
        {
            return null;
        }
        if (IsDue(now, since))
        {
            return now;
        }
        return Schedule switch
        {
            BackupSchedule.Hourly => slot.AddHours(1),
            BackupSchedule.Daily => slot.AddDays(1),
            _ => slot.AddDays(7),
        };
    }

    /// <summary>The mask the folders are compared with: everything but the excluded names and the versions folder.</summary>
    [JsonIgnore]
    public string CompareMask => Exclude.Trim().Length == 0 ? $"* | {VersionsFolder}/" : $"* | {Exclude.Trim()} {VersionsFolder}/";

    /// <summary>What is wrong with the job, or null.</summary>
    public string? Problem()
    {
        if (string.IsNullOrWhiteSpace(Name))
        {
            return "The name is empty.";
        }
        if (string.IsNullOrWhiteSpace(Source) || !VfsPath.TryParse(Source.Trim(), out _))
        {
            return "The source folder is empty.";
        }
        if (string.IsNullOrWhiteSpace(Target) || !VfsPath.TryParse(Target.Trim(), out _))
        {
            return "The target folder is empty.";
        }
        if (Inside(Source, Target) || Inside(Target, Source))
        {
            return "The source and the target folder must not be inside each other.";
        }
        if (Exclude.Contains('|', StringComparison.Ordinal))
        {
            return "The excluded names cannot contain \"|\".";
        }
        if (Schedule is BackupSchedule.Daily or BackupSchedule.Weekly && TimeOfDay is null)
        {
            return $"\"{At}\" is not a time of day (e.g. 02:30).";
        }
        return KeepVersionsDays < 0 ? "The days to keep versions cannot be negative." : null;
    }

    /// <summary>Whether <paramref name="inner"/> is <paramref name="outer"/> or a folder inside it.</summary>
    private static bool Inside(string outer, string inner)
    {
        if (!VfsPath.TryParse(outer.Trim(), out var a) || !VfsPath.TryParse(inner.Trim(), out var b) || a is null || b is null)
        {
            return false;
        }
        for (VfsPath? p = b; p is not null; p = p.Parent)
        {
            if (p == a)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>A copy (the editor works on one).</summary>
    public BackupJobDefinition Clone() => new()
    {
        Name = Name, Source = Source, Target = Target, Mode = Mode, ByContent = ByContent, Exclude = Exclude, Schedule = Schedule,
        At = At, Day = Day, KeepVersionsDays = KeepVersionsDays, RunWhileClosed = RunWhileClosed, Created = Created, LastRun = LastRun, History = [.. History],
    };
}
