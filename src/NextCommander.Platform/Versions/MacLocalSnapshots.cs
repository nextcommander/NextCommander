using System.Diagnostics;
using System.Text;

namespace NextCommander.Platform.Versions;

/// <summary>One APFS snapshot of the startup disk ("com.apple.TimeMachine.2026-12-01-120000.local") and when it was made.</summary>
public sealed record LocalSnapshot(string Name, DateTime Made);

/// <summary>
/// Time Machine's local snapshots on the startup disk (user's request, 20 December 2026): kept for a day even without a
/// backup disk, listed by <c>tmutil listlocalsnapshots /</c> without rights, but opened only by root (mount_apfs -s).
/// So one script run with the administrator's password mounts each snapshot read-only, copies the file out of it into
/// a folder of this user (<see cref="Script"/>; a folder only up to <see cref="FolderLimitKb"/>) and unmounts it again: nothing stays mounted, and the copies are plain
/// files the panel lists like any other version.
/// </summary>
public static class MacLocalSnapshots
{
    /// <summary>The data volume the snapshots are of; /Users and the rest of the user's files are on it.</summary>
    public const string DataVolume = "/System/Volumes/Data";

    /// <summary>A folder is copied out of a snapshot only up to this size (KB, by du), so a big one does not fill the disk.</summary>
    public const long FolderLimitKb = 2L * 1024 * 1024;

    /// <summary>Tests: the output of <c>tmutil listlocalsnapshots /</c>.</summary>
    public static Func<CancellationToken, Task<string>>? ListOverride { get; set; }

    public static bool Supported => ListOverride is not null || OperatingSystem.IsMacOS();

    /// <summary>The local snapshots, the newest first.</summary>
    public static async Task<IReadOnlyList<LocalSnapshot>> ListAsync(CancellationToken cancellationToken)
    {
        if (!Supported)
        {
            return [];
        }
        string output;
        if (ListOverride is { } list)
        {
            output = await list(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            var info = new ProcessStartInfo("/usr/bin/tmutil") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            info.ArgumentList.Add("listlocalsnapshots");
            info.ArgumentList.Add("/");
            try
            {
                using var process = Process.Start(info);
                if (process is null)
                {
                    return [];
                }
                output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return [];
            }
        }
        return Parse(output);
    }

    /// <summary>The snapshots of tmutil's lines ("Snapshots for disk /:" and the names), the newest first.</summary>
    public static IReadOnlyList<LocalSnapshot> Parse(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.StartsWith("com.apple.TimeMachine.", StringComparison.Ordinal))
            .Select(line => PreviousVersions.TimeOfName(line["com.apple.TimeMachine.".Length..]) is { } made ? new LocalSnapshot(line, made) : null)
            .OfType<LocalSnapshot>()
            .OrderByDescending(s => s.Made)
            .ToList();

    /// <summary>Where a file of the startup disk is inside a mounted snapshot of the data volume ("Users/a/b.txt"); null when it is not on it.</summary>
    public static string? RelativeOf(string full)
    {
        if (full.StartsWith(DataVolume + "/", StringComparison.Ordinal))
        {
            return full[(DataVolume.Length + 1)..];
        }
        // the system's own volume and other disks are not in the data volume's snapshots
        return full.StartsWith('/') && !full.StartsWith("/Volumes/", StringComparison.Ordinal) && !full.StartsWith("/System/", StringComparison.Ordinal)
            ? full.TrimStart('/')
            : null;
    }

    /// <summary>Where a snapshot's copy goes: <paramref name="output"/>/yyyy-MM-dd-HHmmss/name.</summary>
    public static string CopyOf(string output, LocalSnapshot snapshot, string full) =>
        FolderOf(output, snapshot) + "/" + Path.GetFileName(full);

    /// <summary>The folder of a snapshot's copy; joined with "/", as it is always a path of macOS (Path.Combine puts "\" on Windows).</summary>
    private static string FolderOf(string output, LocalSnapshot snapshot) =>
        output.TrimEnd('/') + "/" + snapshot.Made.ToString("yyyy-MM-dd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// The sh script (run as root) mounting each snapshot in turn, copying <paramref name="full"/> out of it with its
    /// times to <see cref="CopyOf"/>, giving the copy to <paramref name="owner"/> and unmounting it; null for a file not on the data volume.
    /// </summary>
    public static string? Script(string full, IEnumerable<LocalSnapshot> snapshots, string output, string owner)
    {
        if (RelativeOf(full) is not { } relative)
        {
            return null;
        }
        var script = new StringBuilder();
        foreach (var snapshot in snapshots)
        {
            var copy = CopyOf(output, snapshot, full);
            var source = "\"$m\"/" + Quote(relative);
            var into = Quote(FolderOf(output, snapshot));
            script.Append("m=$(/usr/bin/mktemp -d /tmp/nc-snapshot.XXXXXX) && ")
                .Append("if /sbin/mount_apfs -o rdonly,nobrowse -s ").Append(Quote(snapshot.Name)).Append(' ').Append(DataVolume).Append(" \"$m\"; then ")
                .Append("if [ -f ").Append(source).Append(" ]; then ")
                .Append("/bin/mkdir -p ").Append(into).Append(" && ")
                .Append("/bin/cp -p ").Append(source).Append(' ').Append(Quote(copy)).Append(" && ")
                .Append("/usr/sbin/chown -R ").Append(Quote(owner)).Append(' ').Append(into).Append("; ")
                // a folder only up to FolderLimitKb
                .Append("elif [ -d ").Append(source).Append(" ] && [ \"$(/usr/bin/du -sk ").Append(source).Append(" | /usr/bin/cut -f1)\" -le ").Append(FolderLimitKb).Append(" ]; then ")
                .Append("/bin/mkdir -p ").Append(into).Append(" && ")
                .Append("/bin/cp -Rp ").Append(source).Append(' ').Append(Quote(copy)).Append(" && ")
                .Append("/usr/sbin/chown -R ").Append(Quote(owner)).Append(' ').Append(into).Append("; fi; ")
                .Append("/sbin/umount \"$m\"; fi; /bin/rmdir \"$m\"\n");
        }
        return script.ToString();
    }

    private static string Quote(string text) => "'" + text.Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>What tells two versions apart: a file's time and size, a folder's time and the size of its files; null when it is not there.</summary>
    public static (DateTime, long)? KeyOf(string path)
    {
        if (File.Exists(path))
        {
            return (File.GetLastWriteTimeUtc(path), new FileInfo(path).Length);
        }
        if (!Directory.Exists(path))
        {
            return null;
        }
        try
        {
            var files = new DirectoryInfo(path).EnumerateFiles("*", SearchOption.AllDirectories).ToList();
            return (files.Count == 0 ? Directory.GetLastWriteTimeUtc(path) : files.Max(f => f.LastWriteTimeUtc), files.Sum(f => f.Length));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The copies <see cref="Script"/> made, as versions (newest first, one per content).</summary>
    public static IReadOnlyList<FileVersion> Copies(string full, IEnumerable<LocalSnapshot> snapshots, string output)
    {
        var seen = new HashSet<(DateTime, long)>();
        var versions = new List<FileVersion>();
        foreach (var snapshot in snapshots.OrderByDescending(s => s.Made))
        {
            var copy = CopyOf(output, snapshot, full);
            if (KeyOf(copy) is { } key && seen.Add(key))
            {
                versions.Add(new FileVersion(copy, snapshot.Made, "Local snapshot"));
            }
        }
        return versions;
    }
}
