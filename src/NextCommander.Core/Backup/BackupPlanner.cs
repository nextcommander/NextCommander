using System.Globalization;
using NextCommander.Core.Compare;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Backup;

/// <summary>What one step of a backup run does.</summary>
public enum BackupStepKind
{
    /// <summary>A folder of the source made in the target.</summary>
    CreateFolder,

    /// <summary>A file (or, after a type change, a whole folder) of the source copied over the target's.</summary>
    Copy,

    /// <summary>A target item moved into the run's versions folder (before it is replaced, or instead of deleting it).</summary>
    Version,

    /// <summary>A target item deleted (a mirror whose source no longer has it, versions off).</summary>
    Delete,
}

/// <summary>
/// One step of a <see cref="BackupPlan"/>: the relative path with the source's and the target's entry;
/// <paramref name="Removal"/>: the target item goes because the source no longer has it (mirror), not because it is replaced.
/// </summary>
public sealed record BackupStep(BackupStepKind Kind, string RelativePath, VfsEntry? Source, VfsEntry? Target, bool Removal = false);

/// <summary>What a run of a backup job will do, in order (folders before what they hold).</summary>
public sealed class BackupPlan
{
    public required IReadOnlyList<BackupStep> Steps { get; init; }

    /// <summary>The run's versions folder (<c>&lt;target&gt;/.nc-versions/&lt;stamp&gt;</c>); null when versions are off.</summary>
    public VfsPath? VersionsFolder { get; init; }

    /// <summary>Files copied.</summary>
    public int Copies => Steps.Count(s => s.Kind == BackupStepKind.Copy);

    /// <summary>Target items deleted (or moved into the versions folder instead).</summary>
    public int Removals { get; init; }

    /// <summary>Target items kept as versions.</summary>
    public int Versions => Steps.Count(s => s.Kind == BackupStepKind.Version);

    /// <summary>Bytes the copies send (a folder copied whole after a type change counts 0).</summary>
    public long Bytes => Steps.Where(s => s.Kind == BackupStepKind.Copy).Sum(s => s.Source?.Size ?? 0);

    public bool IsEmpty => Steps.Count == 0;
}

/// <summary>
/// Plans a run of a <see cref="BackupJobDefinition"/>: the folders compared by Synchronize directories' comparer
/// (<see cref="DirectoryComparer"/>, size + time or the bytes, the excluded names and the versions folder left out on both
/// sides), then what is copied, deleted (mirror only) and kept as a version. Nothing is written.
/// </summary>
public static class BackupPlanner
{
    /// <summary>The run's versions folder under <paramref name="target"/> for a run started at <paramref name="started"/>.</summary>
    public static VfsPath VersionsFolderOf(VfsPath target, DateTime started) =>
        target.Combine(BackupJobDefinition.VersionsFolder).Combine(started.ToString(BackupJobDefinition.VersionStampFormat, CultureInfo.InvariantCulture));

    /// <summary>
    /// The plan for <paramref name="job"/> at <paramref name="started"/> (the run's start: the versions folder's name).
    /// The source must exist; a missing target is planned as an empty one.
    /// </summary>
    public static async Task<BackupPlan> PlanAsync(ProviderRegistry registry, BackupJobDefinition job, DateTime started,
        IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        var source = VfsPath.Parse(job.Source.Trim());
        var target = VfsPath.Parse(job.Target.Trim());
        var sourceEntry = await registry.Resolve(source).GetEntryAsync(source, cancellationToken).ConfigureAwait(false);
        if (sourceEntry is not { IsDirectory: true })
        {
            throw new IOException($"The source folder {source.ToDisplayString()} does not exist.");
        }
        var options = new SyncOptions
        {
            Subdirectories = true,
            Asymmetric = true,
            Method = job.ByContent ? SyncCompareMethod.Content : SyncCompareMethod.DateAndSize,
            Mask = job.CompareMask,
        };
        var comparer = new DirectoryComparer(registry, options);
        IReadOnlyList<SyncItem> items;
        if (await registry.Resolve(target).GetEntryAsync(target, cancellationToken).ConfigureAwait(false) is { IsDirectory: true })
        {
            items = await comparer.CompareAsync(source, target, progress, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // no target yet: every item of the source is new
            var all = new List<SyncItem>();
            await ListAllAsync(registry, source, string.Empty, Matching.WildcardMatcher.Parse(job.CompareMask), all, cancellationToken).ConfigureAwait(false);
            items = all;
        }
        return Plan(job, items, target, started);
    }

    /// <summary>Every item under <paramref name="folder"/> the mask takes, as new ones (folders before what they hold).</summary>
    private static async Task ListAllAsync(ProviderRegistry registry, VfsPath folder, string relative, Matching.WildcardMatcher mask,
        List<SyncItem> result, CancellationToken cancellationToken)
    {
        var entries = await registry.Resolve(folder).ListListableAsync(folder, cancellationToken).ConfigureAwait(false);
        foreach (var entry in entries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase))
        {
            var path = relative.Length == 0 ? entry.Name : relative + "/" + entry.Name;
            if (entry.IsDirectory)
            {
                if (mask.IsDirectoryExcluded(entry.Name))
                {
                    continue;
                }
                result.Add(new SyncItem { RelativePath = path, Left = entry, Status = SyncStatus.LeftOnly });
                await ListAllAsync(registry, entry.Path, path, mask, result, cancellationToken).ConfigureAwait(false);
            }
            else if (mask.MatchesFile(entry.Name))
            {
                result.Add(new SyncItem { RelativePath = path, Left = entry, Status = SyncStatus.LeftOnly });
            }
        }
    }

    /// <summary>The plan from a comparison of the source (left) with the target (right).</summary>
    public static BackupPlan Plan(BackupJobDefinition job, IReadOnlyList<SyncItem> items, VfsPath target, DateTime started)
    {
        var keep = job.KeepVersionsDays > 0;
        var mirror = job.Mode == BackupMode.Mirror;
        var steps = new List<BackupStep>();
        var removed = new List<string>(); // target folders already deleted / versioned whole: what they hold goes with them
        var removals = 0;

        bool UnderRemoved(string relative) => removed.Any(r => relative.StartsWith(r + "/", StringComparison.Ordinal));

        void Remove(SyncItem item)
        {
            steps.Add(new BackupStep(keep ? BackupStepKind.Version : BackupStepKind.Delete, item.RelativePath, item.Left, item.Right, Removal: true));
            removals++;
            if (item.Right!.IsDirectory)
            {
                removed.Add(item.RelativePath);
            }
        }

        foreach (var item in items)
        {
            if (UnderRemoved(item.RelativePath))
            {
                continue;
            }
            switch (item.Status)
            {
                case SyncStatus.LeftOnly:
                    steps.Add(new BackupStep(item.Left!.IsDirectory ? BackupStepKind.CreateFolder : BackupStepKind.Copy, item.RelativePath, item.Left, null));
                    break;
                case SyncStatus.LeftNewer or SyncStatus.RightNewer or SyncStatus.Different:
                    if (keep)
                    {
                        steps.Add(new BackupStep(BackupStepKind.Version, item.RelativePath, item.Left, item.Right));
                    }
                    steps.Add(new BackupStep(BackupStepKind.Copy, item.RelativePath, item.Left, item.Right));
                    break;
                case SyncStatus.RightOnly when mirror:
                    Remove(item);
                    break;
                case SyncStatus.TypeMismatch when mirror:
                    // a file where the source has a folder (or the other way round): the target's goes, the source's is copied whole
                    Remove(item);
                    steps.Add(new BackupStep(BackupStepKind.Copy, item.RelativePath, item.Left, null));
                    break;
            }
        }
        return new BackupPlan { Steps = steps, Removals = removals, VersionsFolder = keep ? VersionsFolderOf(target, started) : null };
    }

    /// <summary>How long version folders made before stay once versions are turned off (they were never pruned before).</summary>
    public const int LeftoverVersionDays = 30;

    /// <summary>
    /// The version folders (their names) older than <paramref name="keepDays"/> days at <paramref name="now"/>; with 0
    /// days (versions off) the folders made before go after <see cref="LeftoverVersionDays"/>. Names that are not a run's
    /// stamp are never listed.
    /// </summary>
    public static IReadOnlyList<string> ExpiredVersions(IEnumerable<string> names, int keepDays, DateTime now)
    {
        var limit = now.AddDays(-(keepDays > 0 ? keepDays : LeftoverVersionDays));
        return [.. names.Where(n => DateTime.TryParseExact(n, BackupJobDefinition.VersionStampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) && at < limit)];
    }

    /// <summary>Deletes the version folders of <paramref name="target"/> older than the job's days (versions off: <see cref="LeftoverVersionDays"/>); how many went.</summary>
    public static async Task<int> PruneAsync(ProviderRegistry registry, VfsPath target, int keepDays, DateTime now, CancellationToken cancellationToken = default)
    {
        var folder = target.Combine(BackupJobDefinition.VersionsFolder);
        var provider = registry.Resolve(folder);
        if (await provider.GetEntryAsync(folder, cancellationToken).ConfigureAwait(false) is not { IsDirectory: true })
        {
            return 0;
        }
        var entries = await provider.ListAsync(folder, cancellationToken).ConfigureAwait(false);
        var expired = ExpiredVersions(entries.Where(e => e.IsDirectory).Select(e => e.Name), keepDays, now);
        foreach (var name in expired)
        {
            await provider.DeleteAsync(folder.Combine(name), recursive: true, cancellationToken).ConfigureAwait(false);
        }
        if (expired.Count > 0 && (await provider.ListAsync(folder, cancellationToken).ConfigureAwait(false)).Count == 0)
        {
            await provider.DeleteAsync(folder, recursive: false, cancellationToken).ConfigureAwait(false);
        }
        return expired.Count;
    }
}
