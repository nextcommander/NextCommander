using System.Diagnostics;
using System.Globalization;

namespace NextCommander.Platform.Versions;

/// <summary>An earlier copy of a file or folder: where it is (a path this program reads like any other) and when it was kept.</summary>
public sealed record FileVersion(string Path, DateTime Kept, string Source);

/// <summary>One backup or snapshot: its root folder and when it was made; <see cref="Prefix"/> = the volume it holds (Windows).</summary>
public sealed record VersionBackup(string Root, DateTime Made, string Source, string? Prefix = null);

/// <summary>The backups found, or why there are none.</summary>
public sealed record VersionBackups(IReadOnlyList<VersionBackup> Backups, string? Problem);

/// <summary>
/// Previous versions (user's request, 19 December 2026): the copies of a local file or folder kept by macOS' Time Machine
/// (<c>tmutil listbackups</c>: an APFS destination's snapshots under /Volumes/.timemachine, an older one's
/// Backups.backupdb) or Windows' shadow copies (Win32_ShadowCopy, read as \\?\GLOBALROOT\Device\HarddiskVolumeShadowCopyN).
/// On Linux (19 December 2026) the snapshots beside the file: Snapper's (Btrfs) <c>.snapshots/N/snapshot</c> with the
/// time of its info.xml, ZFS' <c>.zfs/snapshot/name</c> at a dataset's root, Timeshift's rsync snapshots under
/// /timeshift/snapshots (<see cref="SnapshotsFor"/>); Snapper's are often readable by root only.
/// Every one is a plain path, so the panel shows, views, compares and copies them as files.
/// </summary>
public static class PreviousVersions
{
    /// <summary>Tests: the backups in place of asking the system.</summary>
    public static Func<CancellationToken, Task<VersionBackups>>? BackupsOverride { get; set; }

    public static bool Supported => BackupsOverride is not null || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>The earlier copies of <paramref name="path"/>, the newest first; one per content (same time and size).</summary>
    public static async Task<(IReadOnlyList<FileVersion> Versions, string? Problem)> FindAsync(string path, CancellationToken cancellationToken)
    {
        var backups = BackupsOverride is null && OperatingSystem.IsLinux()
            ? await Task.Run(() => LinuxSnapshots(path), cancellationToken).ConfigureAwait(false)
            : await (BackupsOverride ?? BackupsAsync)(cancellationToken).ConfigureAwait(false);
        var found = Find(path, backups.Backups);
        return (found, found.Count == 0 ? backups.Problem : null);
    }

    /// <summary>The copies of <paramref name="path"/> in <paramref name="backups"/>, the newest first, one per content.</summary>
    public static IReadOnlyList<FileVersion> Find(string path, IEnumerable<VersionBackup> backups)
    {
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        var seen = new HashSet<(DateTime, long, bool)>();
        var versions = new List<FileVersion>();
        foreach (var backup in backups.OrderByDescending(b => b.Made))
        {
            foreach (var candidate in Candidates(backup, full))
            {
                var isFile = File.Exists(candidate);
                if (!isFile && !Directory.Exists(candidate))
                {
                    continue;
                }
                // Time Machine links unchanged files into every backup: the same time and size is one version
                var key = isFile
                    ? (File.GetLastWriteTimeUtc(candidate), new FileInfo(candidate).Length, true)
                    : (Directory.GetLastWriteTimeUtc(candidate), 0L, false);
                if (seen.Add(key))
                {
                    versions.Add(new FileVersion(candidate, backup.Made, backup.Source));
                }
                break;
            }
        }
        return versions;
    }

    /// <summary>
    /// Where a backup would hold <paramref name="full"/>: a shadow copy has the volume's folders at its root; a Time
    /// Machine backup a folder per backed-up disk ("Macintosh HD - Data"), the startup disk's files at their path, another
    /// disk's (/Volumes/Name/...) below its name.
    /// </summary>
    public static IEnumerable<string> Candidates(VersionBackup backup, string full)
    {
        if (backup.Prefix is { } prefix)
        {
            // a shadow copy (C:\) or a Linux snapshot of the folder Prefix: the rest of the path below it
            var separator = prefix.Contains('\\', StringComparison.Ordinal) ? '\\' : '/';
            var windows = separator == '\\';
            var root = prefix.TrimEnd(separator);
            if (full.StartsWith(root, windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                && (full.Length == root.Length || full[root.Length] == separator))
            {
                yield return backup.Root.TrimEnd(separator) + separator + full[root.Length..].TrimStart(separator);
            }
            yield break;
        }
        string[] disks;
        try
        {
            disks = Directory.GetDirectories(backup.Root);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        var parts = full.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var onOtherDisk = parts.Length >= 2 && parts[0] == "Volumes";
        foreach (var disk in disks.OrderBy(d => d.EndsWith(" - Data", StringComparison.Ordinal) ? 0 : 1))
        {
            if (onOtherDisk && Path.GetFileName(disk) == parts[1])
            {
                yield return Path.Combine([disk, .. parts[2..]]);
            }
            if (!onOtherDisk)
            {
                yield return Path.Combine([disk, .. parts]);
            }
        }
    }

    /// <summary>The time a backup folder's name holds ("2026-12-01-120000", ".backup" / ".previous" / ".inProgress" after it).</summary>
    public static DateTime? TimeOfName(string name)
    {
        var stem = name.Split('.')[0];
        return DateTime.TryParseExact(stem, "yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var time)
            ? time
            : null;
    }

    // ---------------------------------------------------------------- Linux' snapshots

    private static VersionBackups LinuxSnapshots(string path)
    {
        var found = SnapshotsFor(Path.GetFullPath(path));
        return new VersionBackups(found, found.Count > 0 ? null
            : "No snapshot of this folder could be read (Snapper on Btrfs, ZFS, Timeshift). Snapper's snapshots are often readable by root only.");
    }

    /// <summary>
    /// The snapshots holding <paramref name="full"/>: from its folder up, the first folder with Snapper's
    /// <c>.snapshots</c> and the first with ZFS' <c>.zfs/snapshot</c> (a subvolume's / dataset's root), and Timeshift's.
    /// </summary>
    public static IReadOnlyList<VersionBackup> SnapshotsFor(string full, string timeshift = "/timeshift/snapshots")
    {
        var found = new List<VersionBackup>();
        bool snapper = false, zfs = false;
        for (var folder = Path.GetDirectoryName(full); folder is not null && !(snapper && zfs); folder = Path.GetDirectoryName(folder))
        {
            if (!snapper && Children(Path.Combine(folder, ".snapshots")) is { Length: > 0 } numbered)
            {
                snapper = true;
                foreach (var snapshot in numbered.Where(d => int.TryParse(Path.GetFileName(d), CultureInfo.InvariantCulture, out _)))
                {
                    var root = Path.Combine(snapshot, "snapshot");
                    if (Directory.Exists(root))
                    {
                        found.Add(new VersionBackup(root, SnapperTime(snapshot) ?? Directory.GetLastWriteTime(root), "Snapper", folder));
                    }
                }
            }
            if (!zfs && Children(Path.Combine(folder, ".zfs", "snapshot")) is { Length: > 0 } named)
            {
                zfs = true;
                found.AddRange(named.Select(s => new VersionBackup(s, TimeInName(Path.GetFileName(s)) ?? Directory.GetLastWriteTime(s), "ZFS", folder)));
            }
        }
        foreach (var snapshot in Children(timeshift) ?? [])
        {
            var root = Path.Combine(snapshot, "localhost");
            if (Directory.Exists(root) && TimeInName(Path.GetFileName(snapshot)) is { } made)
            {
                found.Add(new VersionBackup(root, made, "Timeshift", "/"));
            }
        }
        return found;
    }

    private static string[]? Children(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Snapper's time of a snapshot: info.xml's &lt;date&gt; (UTC).</summary>
    private static DateTime? SnapperTime(string snapshot)
    {
        try
        {
            var info = File.ReadAllText(Path.Combine(snapshot, "info.xml"));
            var match = System.Text.RegularExpressions.Regex.Match(info, "<date>([^<]+)</date>");
            return match.Success && DateTime.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
                ? utc.ToLocalTime()
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A date and time in a snapshot's name (zfs-auto-snap_daily-2026-12-01-1200, autosnap_2026-12-01_12:00:00_daily, 2026-12-01_12-00-01).</summary>
    public static DateTime? TimeInName(string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(name, @"(\d{4})-(\d{2})-(\d{2})(?:[-_T ](\d{2})[:\-]?(\d{2})(?:[:\-]?(\d{2}))?)?");
        if (!match.Success)
        {
            return null;
        }
        int Part(int group) => match.Groups[group].Success ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        try
        {
            return new DateTime(Part(1), Part(2), Part(3), Part(4), Part(5), Part(6), DateTimeKind.Local);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- the system's backups

    private static Task<VersionBackups> BackupsAsync(CancellationToken cancellationToken) =>
        OperatingSystem.IsWindows() ? ShadowCopiesAsync(cancellationToken)
        : OperatingSystem.IsMacOS() ? TimeMachineAsync(cancellationToken)
        : Task.FromResult(new VersionBackups([], "This system keeps no previous versions NextCommander can read."));

    private static async Task<VersionBackups> TimeMachineAsync(CancellationToken cancellationToken)
    {
        var (exit, output, error) = await RunAsync("/usr/bin/tmutil", ["listbackups"], cancellationToken).ConfigureAwait(false);
        var backups = new List<VersionBackup>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('/') && TimeOfName(Path.GetFileName(line.TrimEnd('/'))) is { } made && !line.EndsWith(".inProgress", StringComparison.Ordinal))
            {
                backups.Add(new VersionBackup(line.TrimEnd('/'), made, "Time Machine"));
            }
        }
        if (backups.Count > 0)
        {
            return new VersionBackups(backups, null);
        }
        var text = (error + output).Trim();
        var problem = exit != 0 && text.Contains("Full Disk Access", StringComparison.OrdinalIgnoreCase)
            ? "macOS lets NextCommander read Time Machine's backups only with Full Disk Access."
            : exit != 0 && text.Contains("No machine directory", StringComparison.OrdinalIgnoreCase)
                ? "Time Machine has no backups of this Mac on a disk that is connected now."
                : "Time Machine has no backups of this Mac. Its backup disk may not be connected.";
        return new VersionBackups([], problem);
    }

    private static async Task<VersionBackups> ShadowCopiesAsync(CancellationToken cancellationToken)
    {
        const string script =
            "$v = @{}; Get-CimInstance Win32_Volume | ForEach-Object { if ($_.Name) { $v[$_.DeviceID] = $_.Name } }; " +
            "Get-CimInstance Win32_ShadowCopy | ForEach-Object { $_.DeviceObject + '|' + $v[$_.VolumeName] + '|' + $_.InstallDate.ToUniversalTime().ToString('o') }";
        var (exit, output, error) = await RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command", script], cancellationToken).ConfigureAwait(false);
        var backups = new List<VersionBackup>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = line.Split('|');
            if (fields.Length == 3 && fields[1].Length > 0
                && DateTime.TryParse(fields[2], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var made))
            {
                backups.Add(new VersionBackup(@"\\?\GLOBALROOT" + fields[0], made.ToLocalTime(), "Shadow copy", fields[1]));
            }
        }
        if (backups.Count > 0)
        {
            return new VersionBackups(backups, null);
        }
        var problem = exit != 0 && (error.Contains("Access denied", StringComparison.OrdinalIgnoreCase) || error.Contains("0x80041003", StringComparison.Ordinal))
            ? "Windows lists the shadow copies only to administrators."
            : "Windows keeps no shadow copies of this disk (System Protection or a restore point makes them).";
        return new VersionBackups([], problem);
    }

    private static async Task<(int Exit, string Output, string Error)> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }
        try
        {
            using var process = Process.Start(info);
            if (process is null)
            {
                return (-1, string.Empty, string.Empty);
            }
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                throw;
            }
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return (-1, string.Empty, e.Message);
        }
    }
}
