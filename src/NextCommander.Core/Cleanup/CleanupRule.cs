namespace NextCommander.Core.Cleanup;

/// <summary>The groups of the disk cleanup's list.</summary>
public enum CleanupCategory
{
    Trash,
    AppOwn,
    Browser,
    SystemCache,
    AppCache,
    Logs,
    CrashReports,
    OsUpdates,
    Drivers,
    Developer,
    OldDownloads,
    LargeFiles,
}

/// <summary>Whose files: the user's own (no rights needed) or the system's (administrator / root).</summary>
public enum CleanupScope
{
    User,
    System,
}

/// <summary>How a finding goes: deleted for good (caches, temp files: the trash would free nothing) or to the trash.</summary>
public enum CleanupDelete
{
    Permanent,
    Trash,
}

/// <summary>Safe: chosen at first; Review: the user's own files or something that cannot come back, off at first.</summary>
public enum CleanupRisk
{
    Safe,
    Review,
}

/// <summary>One thing the disk cleanup removes: a file or folder (deleted whole) found by a rule.</summary>
public sealed record CleanupItem(string Path, bool IsDirectory, long Size, long Files, DateTime LastWriteTime);

/// <summary>What a rule found: its items and their size.</summary>
public sealed record CleanupFinding(CleanupRule Rule, IReadOnlyList<CleanupItem> Items)
{
    public long Size => Items.Sum(i => i.Size);

    public long Files => Items.Sum(i => i.Files);

    /// <summary>Some folders could not be read: the size is at least this much.</summary>
    public bool Incomplete { get; init; }

    /// <summary>The program using these files is running (its name): they are left until it is closed.</summary>
    public string? RunningProgram { get; init; }

    /// <summary>Nothing to clean (or nothing that can be cleaned now).</summary>
    public bool IsEmpty => Items.Count == 0 || RunningProgram is not null;
}

/// <summary>
/// A kind of files the disk cleanup finds (user's request, 7 December 2026): its group, name and description (English,
/// translated where shown), whose files they are, how they are deleted and whether they are chosen at first.
/// </summary>
public abstract class CleanupRule(string id, CleanupCategory category, string name, string description)
{
    /// <summary>Unique and stable: the switches are kept by it, and the elevated helper runs rules by it.</summary>
    public string Id { get; } = id;

    public CleanupCategory Category { get; } = category;

    public string Name { get; } = name;

    public string Description { get; } = description;

    public CleanupScope Scope { get; init; } = CleanupScope.User;

    public CleanupDelete Delete { get; init; } = CleanupDelete.Permanent;

    public CleanupRisk Risk { get; init; } = CleanupRisk.Safe;

    public abstract Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken);
}

/// <summary>
/// Files and folders inside a few folders (<see cref="Roots"/>, a segment may be "*": every profile of a browser): each
/// entry right inside a root is an item, deleted whole; the roots themselves stay.
/// </summary>
public sealed class PathRule(string id, CleanupCategory category, string name, string description) : CleanupRule(id, category, name, description)
{
    public required IReadOnlyList<string> Roots { get; init; }

    /// <summary>Which entries of a root are taken (by name); null: all.</summary>
    public Func<string, bool>? Include { get; init; }

    /// <summary>Entries of a root left out by name (another rule's).</summary>
    public IReadOnlyList<string> Exclude { get; init; } = [];

    /// <summary>Only entries (a folder: all inside it) not changed for this long.</summary>
    public TimeSpan? OlderThan { get; init; }

    /// <summary>The programs using the files (process names): nothing is taken while one runs.</summary>
    public IReadOnlyList<string> RunningPrograms { get; init; } = [];

    /// <summary>The name of the program in <see cref="RunningPrograms"/> shown to the user.</summary>
    public string? ProgramName { get; init; }

    public override Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        Task.Run(() => Measure(environment, cancellationToken), cancellationToken);

    private CleanupFinding Measure(CleanupEnvironment environment, CancellationToken ct)
    {
        var items = new List<CleanupItem>();
        var incomplete = false;
        var limit = OlderThan is { } age ? environment.Now.ToUniversalTime() - age : (DateTime?)null;
        foreach (var root in CleanupPaths.Expand(Roots))
        {
            ct.ThrowIfCancellationRequested();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = new DirectoryInfo(root).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).ToList();
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                incomplete = true;
                continue;
            }
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || Exclude.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)
                    || (Include is not null && !Include(entry.Name))
                    || !CleanupSafety.IsSafe(entry.FullName, root, environment))
                {
                    continue;
                }
                var (size, files, newest, unreadable) = CleanupPaths.Measure(entry, ct);
                incomplete |= unreadable;
                if (limit is { } before && newest > before)
                {
                    continue;
                }
                items.Add(new CleanupItem(entry.FullName, entry is DirectoryInfo, size, files, newest.ToLocalTime()));
            }
        }
        var running = items.Count > 0 ? RunningPrograms.FirstOrDefault(environment.IsRunning) : null;
        return new CleanupFinding(this, items) { Incomplete = incomplete, RunningProgram = running is null ? null : ProgramName ?? running };
    }
}

/// <summary>The system's trash / Recycle Bin, emptied whole.</summary>
public sealed class TrashRule(string id, string name, string description) : CleanupRule(id, CleanupCategory.Trash, name, description)
{
    public override Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var (size, count) = environment.TrashContents?.Invoke() ?? (0, 0);
            IReadOnlyList<CleanupItem> items = count > 0 ? [new CleanupItem(string.Empty, true, size, count, environment.Now)] : [];
            return new CleanupFinding(this, items);
        }, cancellationToken);
}
