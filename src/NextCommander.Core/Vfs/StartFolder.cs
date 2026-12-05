namespace NextCommander.Core.Vfs;

/// <summary>
/// The folder a panel starts in when the one it was closed in is gone (user's request, 5 December 2026: an error
/// message came instead): a local folder that is gone gives the nearest folder above it that still exists, a drive that
/// is gone (a USB stick taken out, a network drive not connected) the system drive; an archive that is gone is treated
/// as the folder it was in. Server and other paths are left as they are (their errors say what is wrong with them).
/// </summary>
public static class StartFolder
{
    /// <summary>The root of the drive the operating system runs from ("C:\", or "/").</summary>
    public static string SystemDriveRoot =>
        OperatingSystem.IsWindows() && Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) is { Length: > 0 } root
            ? root
            : Path.DirectorySeparatorChar.ToString();

    /// <summary>
    /// Where to start for <paramref name="saved"/>: itself when its place is there (or not local), else the nearest local
    /// folder above it that exists, else <paramref name="systemRoot"/>.
    /// </summary>
    public static VfsPath For(VfsPath saved, Func<string, bool> directoryExists, Func<string, bool> fileExists, string systemRoot)
    {
        VfsPath? folder;
        if (saved.IsLocal)
        {
            if (directoryExists(saved.Path))
            {
                return saved;
            }
            folder = saved.Parent;
        }
        else if (saved.Scheme == VfsPath.ArchiveScheme && saved.LocalAnchor is { } archive)
        {
            if (fileExists(archive.Path))
            {
                return saved; // the archive is there: opened as before
            }
            folder = archive.Parent;
        }
        else
        {
            return saved;
        }
        for (; folder is not null; folder = folder.Parent)
        {
            if (directoryExists(folder.Path))
            {
                return folder;
            }
        }
        return VfsPath.Local(systemRoot); // the drive itself is gone
    }

    /// <summary><see cref="For(VfsPath, Func{string, bool}, Func{string, bool}, string)"/> on the real disks.</summary>
    public static VfsPath For(VfsPath saved) => For(saved, Directory.Exists, File.Exists, SystemDriveRoot);
}
