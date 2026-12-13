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

/// <summary>
/// One thing the disk cleanup removes: a file or folder (deleted whole) found by a rule, or, for a rule that runs a
/// program, what that program removes (<see cref="Label"/> shown, <see cref="Argument"/> given to it: a driver's
/// published name, a snapshot's date ...).
/// </summary>
public sealed record CleanupItem(string Path, bool IsDirectory, long Size, long Files, DateTime LastWriteTime, string? Label = null, string? Argument = null);

/// <summary>What a rule found: its items and their size.</summary>
public sealed record CleanupFinding(CleanupRule Rule, IReadOnlyList<CleanupItem> Items)
{
    public long Size => Items.Sum(i => i.Size);

    public long Files => Items.Sum(i => i.Files);

    /// <summary>Some folders could not be read: the size is at least this much.</summary>
    public bool Incomplete { get; init; }

    /// <summary>The size cannot be known before cleaning (the system's component store, snapshots).</summary>
    public bool SizeUnknown { get; init; }

    /// <summary>The program using these files is running (its name): they are left until it is closed.</summary>
    public string? RunningProgram { get; init; }

    /// <summary>Why the rule could not measure (English, translated where shown): nothing can be cleaned then.</summary>
    public string? Problem { get; init; }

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

    /// <summary>The user picks the items one by one (large files, backups): the list has a switch for each.</summary>
    public bool PicksItems { get; init; }

    /// <summary>The items are files and folders the view deletes itself (a job: to the trash, Ctrl+Z), not a program's.</summary>
    public virtual bool FindsFiles => false;

    public abstract Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken);

    /// <summary>
    /// Removes what was found, for good (the elevated helper; the view deletes the user's files through a job of its
    /// own); returns the errors (files in use ...).
    /// </summary>
    public virtual Task<IReadOnlyList<string>> CleanAsync(CleanupEnvironment environment, CleanupFinding finding, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var errors = new List<string>();
            foreach (var item in finding.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (IsSafe(item, environment))
                {
                    CleanupPaths.Delete(item.Path, errors);
                }
            }
            return errors;
        }, cancellationToken);

    /// <summary>Whether an item may be deleted (checked again just before).</summary>
    protected virtual bool IsSafe(CleanupItem item, CleanupEnvironment environment) => false;
}

/// <summary>
/// Files and folders inside a few folders (<see cref="Roots"/>, a segment may be "*": every profile of a browser): each
/// entry right inside a root is an item, deleted whole; the roots themselves stay. <see cref="Deep"/>: the files
/// anywhere inside instead (rotated logs).
/// </summary>
public sealed class PathRule(string id, CleanupCategory category, string name, string description) : CleanupRule(id, category, name, description)
{
    public required IReadOnlyList<string> Roots { get; init; }

    /// <summary>Which entries of a root are taken (by name); null: all.</summary>
    public Func<string, bool>? Include { get; init; }

    /// <summary>Entries kept by their full path (an emulator image a device uses, the newest version of an IDE).</summary>
    public Func<string, bool>? Keep { get; init; }

    /// <summary>Entries of a root left out by name (another rule's).</summary>
    public IReadOnlyList<string> Exclude { get; init; } = [];

    /// <summary>Only entries (a folder: all inside it) not changed for this long.</summary>
    public TimeSpan? OlderThan { get; init; }

    /// <summary>The files anywhere inside the roots that <see cref="Include"/> takes, instead of the entries right inside.</summary>
    public bool Deep { get; init; }

    /// <summary>The newest this many entries of each root stay (the last versions of a device's support files).</summary>
    public int KeepNewest { get; init; }

    /// <summary>The programs using the files (process names): nothing is taken while one runs.</summary>
    public IReadOnlyList<string> RunningPrograms { get; init; } = [];

    /// <summary>The name of the program in <see cref="RunningPrograms"/> shown to the user.</summary>
    public string? ProgramName { get; init; }

    /// <summary>Run before an item is deleted (with the rights of the helper: taking a folder over).</summary>
    public Func<CleanupEnvironment, CleanupItem, CancellationToken, Task>? BeforeDelete { get; init; }

    /// <summary>What the list shows for an entry instead of its path (a backup's device); null: the path.</summary>
    public Func<string, string?>? LabelOf { get; init; }

    public override bool FindsFiles => true;

    public override Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        Task.Run(() => Measure(environment, cancellationToken), cancellationToken);

    public override async Task<IReadOnlyList<string>> CleanAsync(CleanupEnvironment environment, CleanupFinding finding, CancellationToken cancellationToken)
    {
        if (BeforeDelete is { } before)
        {
            foreach (var item in finding.Items.Where(i => IsSafe(i, environment)))
            {
                await before(environment, item, cancellationToken).ConfigureAwait(false);
            }
        }
        return await base.CleanAsync(environment, finding, cancellationToken).ConfigureAwait(false);
    }

    protected override bool IsSafe(CleanupItem item, CleanupEnvironment environment) =>
        CleanupPaths.Expand(Roots).Any(root => CleanupSafety.IsSafe(item.Path, root, environment));

    private CleanupFinding Measure(CleanupEnvironment environment, CancellationToken ct)
    {
        var items = new List<CleanupItem>();
        var incomplete = false;
        var limit = OlderThan is { } age ? environment.Now.ToUniversalTime() - age : (DateTime?)null;
        foreach (var root in CleanupPaths.Expand(Roots))
        {
            ct.ThrowIfCancellationRequested();
            List<FileSystemInfo> entries;
            try
            {
                var options = new EnumerationOptions { AttributesToSkip = Deep ? FileAttributes.ReparsePoint : 0, IgnoreInaccessible = Deep, RecurseSubdirectories = Deep };
                entries = Deep
                    ? [.. new DirectoryInfo(root).EnumerateFiles("*", options)]
                    : [.. new DirectoryInfo(root).EnumerateFileSystemInfos("*", options)];
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                incomplete = true;
                continue;
            }
            var found = new List<CleanupItem>();
            foreach (var entry in entries)
            {
                ct.ThrowIfCancellationRequested();
                if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || Exclude.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)
                    || (Include is not null && !Include(entry.Name))
                    || (Keep is not null && Keep(entry.FullName))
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
                found.Add(new CleanupItem(entry.FullName, entry is DirectoryInfo, size, files, newest.ToLocalTime(), LabelOf?.Invoke(entry.FullName)));
            }
            items.AddRange(KeepNewest > 0 ? found.OrderByDescending(i => i.LastWriteTime).Skip(KeepNewest) : found);
        }
        var running = items.Count > 0 ? RunningPrograms.FirstOrDefault(environment.IsRunning) : null;
        return new CleanupFinding(this, items) { Incomplete = incomplete, RunningProgram = running is null ? null : ProgramName ?? running };
    }
}

/// <summary>
/// What a program of the system measures and removes (package caches, old drivers, snapshots): <see cref="Measure"/>
/// lists the items, <see cref="Clean"/> runs the program for them.
/// </summary>
public sealed class CommandRule(string id, CleanupCategory category, string name, string description) : CleanupRule(id, category, name, description)
{
    public required Func<CleanupEnvironment, CancellationToken, Task<CleanupFinding>> Measure { get; init; }

    public required Func<CleanupEnvironment, CleanupFinding, CancellationToken, Task<IReadOnlyList<string>>> Clean { get; init; }

    public override async Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        await Measure(environment, cancellationToken).ConfigureAwait(false) with { Rule = this };

    public override Task<IReadOnlyList<string>> CleanAsync(CleanupEnvironment environment, CleanupFinding finding, CancellationToken cancellationToken) =>
        Clean(environment, finding, cancellationToken);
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
