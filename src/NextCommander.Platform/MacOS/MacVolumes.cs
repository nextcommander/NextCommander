namespace NextCommander.Platform.MacOS;

/// <summary>
/// macOS volumes that can be ejected (user's request, 5 December 2026): external disks, card readers, mounted disk images
/// and network shares, all under /Volumes. Ejected like Finder's Eject: <c>diskutil eject</c> (the whole disk, or a disk
/// image detached), <c>diskutil unmount</c> for what is not a disk (a network share).
/// </summary>
public static class MacVolumes
{
    /// <summary>The mounted folders of the volumes (tests set it); null: the system's.</summary>
    public static Func<IReadOnlyList<string>>? MountPoints { get; set; }

    private static IReadOnlyList<string> CurrentMountPoints()
    {
        if (MountPoints is { } fake)
        {
            return fake();
        }
        try
        {
            return [.. DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName.TrimEnd('/'))];
        }
        catch (IOException)
        {
            return [];
        }
    }

    /// <summary>
    /// Whether <paramref name="root"/> is a volume that can be ejected: a mounted folder right under /Volumes (not the
    /// system's own volumes: the start-up disk appears there as a link to "/", Recovery and the like are left out).
    /// </summary>
    public static bool CanEject(string root)
    {
        root = root.TrimEnd('/');
        if (!root.StartsWith("/Volumes/", StringComparison.Ordinal) || root.IndexOf('/', "/Volumes/".Length) >= 0
            || root.StartsWith("/Volumes/Recovery", StringComparison.Ordinal))
        {
            return false;
        }
        return CurrentMountPoints().Contains(root, StringComparer.Ordinal);
    }

    /// <summary>The ejectable volume a path is on ("/Volumes/USB" for "/Volumes/USB/photos/a.jpg"), or null.</summary>
    public static string? VolumeOf(string path)
    {
        if (!path.StartsWith("/Volumes/", StringComparison.Ordinal))
        {
            return null;
        }
        var end = path.IndexOf('/', "/Volumes/".Length);
        var root = end < 0 ? path.TrimEnd('/') : path[..end];
        return root.Length > "/Volumes/".Length && CanEject(root) ? root : null;
    }

    /// <summary>
    /// Ejects the volume mounted at <paramref name="root"/>; an <see cref="IOException"/> says why it could not (in use by
    /// a program, ...). A disk with more volumes ejects them all, as Finder does.
    /// </summary>
    public static async Task EjectAsync(string root, CancellationToken cancellationToken)
    {
        var (exit, output, error) = await DiskImages.Run("diskutil", ["eject", root], cancellationToken).ConfigureAwait(false);
        if (exit == 0)
        {
            return;
        }
        // a network share or another volume without a disk of its own: unmounted instead
        var unmount = await DiskImages.Run("diskutil", ["unmount", root], cancellationToken).ConfigureAwait(false);
        if (unmount.Exit == 0)
        {
            return;
        }
        var reason = (error.Trim().Length > 0 ? error : output).Trim();
        throw new IOException($"{Path.GetFileName(root)} could not be ejected: {(reason.Length > 0 ? reason : "exit code " + exit)}");
    }
}
