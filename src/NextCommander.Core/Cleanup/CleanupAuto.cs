namespace NextCommander.Core.Cleanup;

/// <summary>How often the disk cleanup runs by itself.</summary>
public enum CleanupSchedule
{
    Off,
    Daily,
    Weekly,
    Monthly,
}

/// <summary>
/// The disk cleanup by itself (user's request, 7 December 2026): on a schedule, only the rules that are safe, switched
/// on, the user's own and deleted for good (caches, temp files: never the trash, files to check first or the system's);
/// and the warning when a disk is nearly full.
/// </summary>
public static class CleanupAuto
{
    /// <summary>Whether a run is due: never run, or the schedule's time passed since the last.</summary>
    public static bool IsDue(CleanupSchedule schedule, DateTime? last, DateTime now) => schedule switch
    {
        CleanupSchedule.Off => false,
        _ when last is null => true,
        CleanupSchedule.Daily => now - last.Value >= TimeSpan.FromDays(1),
        CleanupSchedule.Weekly => now - last.Value >= TimeSpan.FromDays(7),
        _ => last.Value.AddMonths(1) <= now,
    };

    /// <summary>The rules a run by itself may clean.</summary>
    public static IReadOnlyList<CleanupRule> Rules(IEnumerable<CleanupRule> rules, CleanupOptions options) =>
        [.. rules.Where(r => r.Scope == CleanupScope.User && r.Risk == CleanupRisk.Safe && r.Delete == CleanupDelete.Permanent
            && r.FindsFiles && !r.PicksItems && options.IsChosen(r))];

    /// <summary>Measures and cleans the rules; the bytes freed (measured again after).</summary>
    public static async Task<long> RunAsync(IReadOnlyList<CleanupRule> rules, CleanupEnvironment environment, CancellationToken cancellationToken)
    {
        var before = await CleanupScanner.ScanAsync(rules, environment, null, cancellationToken).ConfigureAwait(false);
        var cleaned = before.Where(f => !f.IsEmpty).ToList();
        foreach (var finding in cleaned)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // files in use are left: the next run takes them
            await finding.Rule.CleanAsync(environment, finding, cancellationToken).ConfigureAwait(false);
        }
        if (cleaned.Count == 0)
        {
            return 0;
        }
        var after = await CleanupScanner.ScanAsync([.. cleaned.Select(f => f.Rule)], environment, null, cancellationToken).ConfigureAwait(false);
        return Math.Max(0, cleaned.Sum(f => f.Size) - after.Sum(f => f.Size));
    }

    /// <summary>How full a disk is, in percent (null: not known).</summary>
    public static int? FullPercent(long total, long free) =>
        total > 0 && free >= 0 && free <= total ? (int)Math.Round(100.0 * (total - free) / total) : null;
}
