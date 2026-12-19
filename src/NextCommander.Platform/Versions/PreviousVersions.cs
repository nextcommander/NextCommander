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
/// Every one is a plain path, so the panel shows, views, compares and copies them as files.
/// </summary>
public static class PreviousVersions
{
    /// <summary>Tests: the backups in place of asking the system.</summary>
    public static Func<CancellationToken, Task<VersionBackups>>? BackupsOverride { get; set; }

    public static bool Supported => BackupsOverride is not null || OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    /// <summary>The earlier copies of <paramref name="path"/>, the newest first; one per content (same time and size).</summary>
    public static async Task<(IReadOnlyList<FileVersion> Versions, string? Problem)> FindAsync(string path, CancellationToken cancellationToken)
    {
        var backups = await (BackupsOverride ?? BackupsAsync)(cancellationToken).ConfigureAwait(false);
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
            if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                yield return backup.Root.TrimEnd('\\') + "\\" + full[prefix.Length..].TrimStart('\\');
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
