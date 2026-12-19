using System.Diagnostics;

namespace NextCommander.Platform.Trash;

/// <summary>
/// The macOS Trash: <c>~/.Trash</c>. Finder keeps the original places ("Put Back") in its own private data, so items can be
/// copied out or deleted here but not put back. Listing <c>~/.Trash</c> needs Full Disk Access; without it Finder lists the
/// Trash (user's request, 19 December 2026; the Automation permission, asked once by macOS), with the items of other
/// disks' Trashes too: an item whose path is known is read, entered and deleted without that permission.
/// </summary>
public sealed class MacTrash(string folder) : ITrashStore
{
    public MacTrash()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash"))
    {
    }

    public string Name => "Trash";

    public bool CanRestore => false;

    public IReadOnlyList<TrashItem> List()
    {
        string[] entries;
        try
        {
            entries = Directory.Exists(folder) ? Directory.GetFileSystemEntries(folder) : [];
        }
        catch (UnauthorizedAccessException ex)
        {
            // no Full Disk Access: Finder lists it
            entries = [.. (FinderListOverride ?? FinderList)().Select(p => p.TrimEnd('/')).Where(p => p.Length > 0)];
            if (entries.Length == 0 && FinderRefused)
            {
                // the panel offers to open that page of the settings
                throw new PrivacyPermissionException(
                    "NextCommander reads the Trash through Finder when it may control Finder (System Settings > Privacy & Security > Automation), or directly with Full Disk Access.",
                    PrivacyPermissionException.MacAutomation, ex);
            }
        }
        // Finder's list holds the Trashes of other disks too: the same name twice gets an id of its own
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return entries
            .Where(e => Path.GetFileName(e) != ".DS_Store" && Path.Exists(e))
            .Select(e =>
            {
                var name = Path.GetFileName(e);
                var id = name;
                for (var n = 2; !ids.Add(id); n++)
                {
                    id = $"{name} ({n})";
                }
                var isDirectory = Directory.Exists(e) && !File.GetAttributes(e).HasFlag(FileAttributes.ReparsePoint);
                return new TrashItem(id, name, null, File.GetLastWriteTime(e), TrashFiles.SizeOf(e), isDirectory, e);
            })
            .ToList();
    }

    /// <summary>Tests: the paths Finder would give, in place of asking it.</summary>
    public Func<IReadOnlyList<string>>? FinderListOverride { get; set; }

    /// <summary>The last time Finder was asked, it refused (no Automation permission) or did not answer.</summary>
    private bool FinderRefused { get; set; }

    /// <summary>The paths of the items of the Trash as Finder lists them (osascript); empty when it refuses.</summary>
    private IReadOnlyList<string> FinderList()
    {
        FinderRefused = false;
        try
        {
            var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var line in s_listScript)
            {
                start.ArgumentList.Add("-e");
                start.ArgumentList.Add(line);
            }
            using var process = Process.Start(start);
            if (process is null)
            {
                FinderRefused = true;
                return [];
            }
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            // the first time macOS asks the user whether NextCommander may control Finder: time to answer
            if (!process.WaitForExit(120_000))
            {
                process.Kill();
                FinderRefused = true;
                return [];
            }
            if (process.ExitCode != 0)
            {
                FinderRefused = true;
                return [];
            }
            return output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            FinderRefused = true;
            return [];
        }
    }

    // every item of the Trash (of every disk) as a POSIX path, one per line
    private static readonly string[] s_listScript =
    [
        "tell application \"Finder\" to set found to (every item of trash) as alias list",
        "set out to \"\"",
        "repeat with each in found",
        "set out to out & POSIX path of each & linefeed",
        "end repeat",
        "return out",
    ];

    public void Restore(TrashItem item) =>
        throw new NotSupportedException("macOS does not tell other applications where an item in the Trash came from: copy it out instead.");

    public void Delete(TrashItem item) => TrashFiles.DeleteTree(item.ContentPath);

    public void Empty()
    {
        foreach (var item in List())
        {
            Delete(item);
        }
    }
}
