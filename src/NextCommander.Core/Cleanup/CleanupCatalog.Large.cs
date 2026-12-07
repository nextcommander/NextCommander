using System.Net;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Cleanup;

/// <summary>
/// Large and old files (step 4, user's request, 7 December 2026): installers left in Downloads, large files not changed
/// for a long time, iPhone and iPad backups. The user's own files: to the trash, off at first, picked one by one.
/// </summary>
public static partial class CleanupCatalog
{
    /// <summary>The extensions of installers and disk images.</summary>
    public static readonly IReadOnlyList<string> InstallerExtensions =
        [".dmg", ".pkg", ".mpkg", ".exe", ".msi", ".msix", ".msixbundle", ".appx", ".deb", ".rpm", ".appimage", ".snap", ".flatpak", ".iso"];

    internal static bool IsInstaller(string name) => InstallerExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    private static void AddLarge(CleanupEnvironment environment, List<CleanupRule> rules)
    {
        var downloads = Path.Combine(environment.Home, "Downloads");
        rules.Add(new PathRule("large.installers", CleanupCategory.OldDownloads, "Old installers",
            "Installers and disk images in Downloads not changed for a while; the programs they installed stay.")
        {
            Roots = [downloads],
            Include = IsInstaller,
            OlderThan = environment.DownloadAge,
            Delete = CleanupDelete.Trash,
            Risk = CleanupRisk.Review,
            PicksItems = true,
        });
        rules.Add(new LargeFileRule("large.files", "Large old files", "Large files in your home folder not changed for a long time; pick the ones you no longer need.")
        {
            Delete = CleanupDelete.Trash,
            Risk = CleanupRisk.Review,
            PicksItems = true,
        });
        var backups = environment.Os switch
        {
            CleanupOs.MacOS => [Path.Combine(environment.Home, "Library", "Application Support", "MobileSync", "Backup")],
            CleanupOs.Windows => new[]
            {
                Path.Combine(environment.RoamingAppData.Length > 0 ? environment.RoamingAppData : Path.Combine(environment.Home, "AppData", "Roaming"), "Apple Computer", "MobileSync", "Backup"),
                Path.Combine(environment.Home, "Apple", "MobileSync", "Backup"), // the Microsoft Store's iTunes
            },
            _ => [],
        };
        if (backups.Length > 0)
        {
            rules.Add(new PathRule("large.iosbackups", CleanupCategory.LargeFiles, "iPhone and iPad backups",
                "Backups Finder or iTunes made of your devices; a device backed up to iCloud or newer here may not need its old one.")
            {
                Roots = backups,
                Include = name => !name.StartsWith('.'),
                LabelOf = BackupDevice,
                Delete = CleanupDelete.Trash,
                Risk = CleanupRisk.Review,
                PicksItems = true,
            });
        }
    }

    /// <summary>The device name and date of a backup from its Info.plist ("Ayşe's iPhone · 2026-11-02"); null: not known.</summary>
    internal static string? BackupDevice(string folder)
    {
        try
        {
            var info = Path.Combine(folder, "Info.plist");
            if (!File.Exists(info) || new FileInfo(info).Length > 4 * 1024 * 1024)
            {
                return null;
            }
            var text = File.ReadAllText(info);
            var name = PlistValue(text, "Device Name") ?? PlistValue(text, "Display Name");
            var date = PlistValue(text, "Last Backup Date");
            return name is null ? null : date is { Length: >= 10 } ? $"{name} · {date[..10]}" : name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? PlistValue(string plist, string key)
    {
        var match = Regex.Match(plist, "<key>" + Regex.Escape(key) + @"</key>\s*<(string|date)>([^<]*)</\1>");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[2].Value) : null;
    }
}

/// <summary>
/// Files in the home folder at least <see cref="CleanupEnvironment.LargeFileSize"/> big and not changed for
/// <see cref="CleanupEnvironment.LargeFileAge"/>: each an item. Hidden folders, the system's (~/Library, AppData),
/// packages (apps, photo libraries, virtual machines), projects' build output and cloud placeholders are left out.
/// </summary>
public sealed class LargeFileRule(string id, string name, string description) : CleanupRule(id, CleanupCategory.LargeFiles, name, description)
{
    /// <summary>Folders read at most (a big home folder stays bounded: the size is then "at least").</summary>
    public const int MaxFolders = 300_000;

    /// <summary>Folders that are one thing to their program (macOS packages): never looked into.</summary>
    public static readonly IReadOnlyList<string> PackageExtensions =
    [
        ".app", ".bundle", ".framework", ".photoslibrary", ".musiclibrary", ".tvlibrary", ".imovielibrary", ".fcpbundle",
        ".logicx", ".band", ".lrdata", ".pvm", ".vmwarevm", ".utm", ".xcarchive", ".sparsebundle", ".photolibrary",
    ];

    // FILE_ATTRIBUTE_RECALL_ON_OPEN / RECALL_ON_DATA_ACCESS: a cloud file not on the disk
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    public override bool FindsFiles => true;

    public override Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        Task.Run(() => Measure(environment, cancellationToken), cancellationToken);

    protected override bool IsSafe(CleanupItem item, CleanupEnvironment environment) => CleanupSafety.IsSafe(item.Path, environment.Home, environment);

    /// <summary>A folder not looked into, by its name and depth below the home folder (1: right inside).</summary>
    internal static bool Skipped(string name, int depth, CleanupOs os) =>
        name.StartsWith('.')
        || PackageExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))
        || ProjectRule.Outputs.Any(o => string.Equals(o.Folder, name, StringComparison.OrdinalIgnoreCase))
        || (depth == 1 && name.Equals(os switch { CleanupOs.MacOS => "Library", CleanupOs.Windows => "AppData", _ => "snap" }, StringComparison.OrdinalIgnoreCase));

    private CleanupFinding Measure(CleanupEnvironment environment, CancellationToken ct)
    {
        var items = new List<CleanupItem>();
        var incomplete = false;
        var before = environment.Now.ToUniversalTime() - environment.LargeFileAge;
        var downloads = Path.Combine(environment.Home, "Downloads");
        if (!Directory.Exists(environment.Home))
        {
            return new CleanupFinding(this, items);
        }
        // the program's file index answers at once when it covers the home folder; its files are checked on the disk
        if (environment.IndexedLargeFiles?.Invoke(environment.Home, environment.LargeFileSize, before, (name, depth) => Skipped(name, depth, environment.Os), ct) is { } indexed)
        {
            foreach (var path in indexed)
            {
                if (Taken(new FileInfo(path), environment, before, downloads) is { } item)
                {
                    items.Add(item);
                }
            }
            return new CleanupFinding(this, items);
        }
        var pending = new Stack<(DirectoryInfo Folder, int Depth)>();
        pending.Push((new DirectoryInfo(environment.Home), 0));
        var folders = 0;
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (++folders > MaxFolders)
            {
                incomplete = true;
                break;
            }
            var (folder, depth) = pending.Pop();
            List<FileSystemInfo> entries;
            try
            {
                entries = [.. folder.EnumerateFileSystemInfos()];
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                incomplete = true;
                continue;
            }
            foreach (var entry in entries)
            {
                if (entry is DirectoryInfo sub)
                {
                    if (!sub.Attributes.HasFlag(FileAttributes.ReparsePoint) && !Skipped(sub.Name, depth + 1, environment.Os))
                    {
                        pending.Push((sub, depth + 1));
                    }
                    continue;
                }
                if (entry is FileInfo file && Taken(file, environment, before, downloads) is { } item)
                {
                    items.Add(item);
                }
            }
        }
        return new CleanupFinding(this, items) { Incomplete = incomplete };
    }

    /// <summary>A file as an item when it is large, old, on the disk (not only in the cloud) and not another rule's.</summary>
    private static CleanupItem? Taken(FileInfo file, CleanupEnvironment environment, DateTime before, string downloads)
    {
        try
        {
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Attributes.HasFlag(FileAttributes.Offline)
                || (file.Attributes & (RecallOnOpen | RecallOnDataAccess)) != 0
                || file.Length < environment.LargeFileSize || file.LastWriteTimeUtc > before
                // the installers' own rule takes these
                || (CleanupCatalog.IsInstaller(file.Name) && string.Equals(file.DirectoryName, downloads, StringComparison.OrdinalIgnoreCase))
                || !CleanupSafety.IsSafe(file.FullName, environment.Home, environment))
            {
                return null;
            }
            return new CleanupItem(file.FullName, false, file.Length, 1, file.LastWriteTime);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
