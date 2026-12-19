using System.Globalization;

namespace NextCommander.Platform.Linux;

internal sealed class LinuxPlatformService : PlatformServiceBase, IPlatformService
{
    private static readonly string[] s_mountPrefixes = ["/media/", "/run/media/", "/mnt/"];
    private static readonly string[] s_terminals = ["x-terminal-emulator", "gnome-terminal", "konsole", "xfce4-terminal", "kitty", "alacritty", "xterm"];

    public override bool IsAvailable => true;

    /// <summary>
    /// Phones and cameras through libmtp (desktops without gvfs, e.g. KDE); a device gvfs has mounted already is left
    /// out (its folder is a drive, and libmtp could not open it).
    /// </summary>
    private readonly Mtp.LibMtp.LibMtpDeviceSource _portableDevices = new(Mtp.LibMtp.NativeLibMtp.Instance, new Mtp.LibMtp.SysfsUsbDevices(),
        serial => serial is not null && GvfsDevices().Any(d => d.Folder.Contains(serial, StringComparison.OrdinalIgnoreCase)));

    public override Mtp.IMtpDeviceSource PortableDevices => _portableDevices;

    /// <summary>FreeDesktop.org Trash specification (home trash), falling back to <c>gio trash</c>.</summary>
    public override Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrEmpty(dataHome))
        {
            dataHome = Path.Combine(HomeDirectory, ".local", "share");
        }
        var trash = Path.Combine(dataHome, "Trash");
        var filesDir = Path.Combine(trash, "files");
        var infoDir = Path.Combine(trash, "info");
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(infoDir);

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(nativePath));
        var candidate = name;
        for (var i = 2; ; i++)
        {
            var infoPath = Path.Combine(infoDir, candidate + ".trashinfo");
            try
            {
                using (var stream = new FileStream(infoPath, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream))
                {
                    writer.Write("[Trash Info]\nPath=");
                    writer.Write(EscapePath(Path.GetFullPath(nativePath)));
                    writer.Write("\nDeletionDate=");
                    writer.Write(DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                    writer.Write('\n');
                }
            }
            catch (IOException) when (File.Exists(infoPath))
            {
                candidate = $"{name}.{i}";
                continue;
            }

            var target = Path.Combine(filesDir, candidate);
            try
            {
                if (Directory.Exists(nativePath) && new DirectoryInfo(nativePath).LinkTarget is null)
                {
                    Directory.Move(nativePath, target);
                }
                else
                {
                    File.Move(nativePath, target);
                }
                return;
            }
            catch (IOException)
            {
                File.Delete(infoPath);
                // Different file system (e.g. USB stick): let GIO pick the volume's .Trash-UID folder.
                if (FindOnPath("gio") is { } gio)
                {
                    using var process = System.Diagnostics.Process.Start(gio, ["trash", nativePath]);
                    process.WaitForExit();
                    if (process.ExitCode == 0)
                    {
                        return;
                    }
                }
                throw;
            }
        }
    }, cancellationToken);

    protected override IReadOnlyList<DriveItem> GetSystemDrives()
    {
        var result = new List<DriveItem>
        {
            new("~", HomeDirectory, null, 0, 0, DriveKind.Home, true),
        };
        var disks = LinuxDisks.Read();
        // the same folder can be mounted more than once (e.g. /run/user, bind mounts, WSL): the last mount is the one seen there
        var mounted = new Dictionary<string, DriveInfo>(StringComparer.Ordinal);
        foreach (var d in DriveInfo.GetDrives())
        {
            mounted[d.RootDirectory.FullName] = d;
        }
        if (mounted.TryGetValue("/", out var root))
        {
            result.Add(ToDriveItem(root, "/"));
        }
        if (disks is not null)
        {
            // every partition (also a second disk not mounted yet), as the desktop's file manager lists them
            foreach (var disk in disks)
            {
                if (disk.MountPoint is { } mount)
                {
                    var item = mounted.TryGetValue(mount, out var info) ? ToDriveItem(info, disk.Name) : new DriveItem(disk.Name, mount, null, disk.Size, 0, DriveKind.Fixed, true);
                    result.Add(item with { Kind = disk.Removable ? DriveKind.Removable : DriveKind.Fixed });
                }
                else
                {
                    result.Add(new DriveItem(disk.Name, string.Empty, null, disk.Size, 0, disk.Removable ? DriveKind.Removable : DriveKind.Fixed, false)
                    {
                        Device = disk.Device,
                        IsLocked = disk.Locked,
                    });
                }
            }
        }
        // without lsblk the labels come from /dev/disk/by-label (the mount folder's name otherwise)
        var labels = disks is null ? LinuxDisks.LabelsByMount() : new Dictionary<string, string>();
        foreach (var d in mounted.Values)
        {
            var path = d.RootDirectory.FullName;
            // network shares; without lsblk also the mounts under /media, /run/media and /mnt
            if (path != "/" && (LinuxDisks.IsNetworkShare(path, FormatOf(d)) || disks is null && s_mountPrefixes.Any(p => path.StartsWith(p, StringComparison.Ordinal)))
                && !result.Any(r => r.RootPath == path))
            {
                result.Add(ToDriveItem(d, labels.TryGetValue(path, out var label) ? label : Path.GetFileName(path)));
            }
        }
        foreach (var (name, folder) in GvfsDevices())
        {
            result.Add(new DriveItem(name, folder, null, 0, 0, DriveKind.Phone, true));
        }
        result.AddRange(LibMtpDrives(_portableDevices));
        return result;
    }

    /// <summary>gvfs (GNOME) mounts phones and cameras as folders: <c>$XDG_RUNTIME_DIR/gvfs/mtp:host=…</c>, <c>gphoto2:host=…</c>.</summary>
    private static string? GvfsFolder()
    {
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        return string.IsNullOrEmpty(runtime) ? null : Path.Combine(runtime, "gvfs");
    }

    /// <summary>The names gvfs shows for its device folders (asked once per folder: starting gio takes a moment).</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> s_gvfsNames = new(StringComparer.Ordinal);

    /// <summary>
    /// The name the desktop shows for a gvfs phone / camera folder (gio's display name, e.g. the phone's own name);
    /// null when gio is not there or gives only the folder's name.
    /// </summary>
    private static string? GvfsDisplayName(string folder) => s_gvfsNames.GetOrAdd(folder, static path =>
    {
        if (FindOnPath("gio") is not { } gio)
        {
            return null;
        }
        try
        {
            var start = new System.Diagnostics.ProcessStartInfo(gio, ["info", "-a", "standard::display-name", path])
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            using var process = System.Diagnostics.Process.Start(start);
            if (process is null)
            {
                return null;
            }
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(3000) || !output.Wait(1000))
            {
                return null;
            }
            return Mtp.MtpDeviceNames.FromGioInfo(output.Result, Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null;
        }
    });

    private static IEnumerable<(string Name, string Folder)> GvfsDevices()
    {
        if (GvfsFolder() is not { } gvfs)
        {
            return [];
        }
        try
        {
            return Directory.EnumerateDirectories(gvfs)
                .Select(folder => (Name: Mtp.MtpDeviceNames.FromGvfsFolder(Path.GetFileName(folder)), Folder: folder))
                .Where(d => d.Name is not null)
                .Select(d => (GvfsDisplayName(d.Folder) ?? d.Name!, d.Folder))
                .OrderBy(d => d.Item1, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }



    /// <summary>
    /// The mount table and the block devices: a USB disk that is not mounted (yet) appears in /sys/block, its partitions
    /// are listed as drives to mount.
    /// </summary>
    protected override string DriveSignature()
    {
        var mounts = MountSignature(File.ReadAllText("/proc/self/mounts"));
        var blocks = Directory.Exists("/sys/block") ? string.Join('|', Directory.GetFileSystemEntries("/sys/block")
            .Where(b => !IsVirtualBlock(Path.GetFileName(b))).Order(StringComparer.Ordinal)) : string.Empty;
        var phones = GvfsFolder() is { } gvfs && Directory.Exists(gvfs) ? string.Join('|', Directory.GetDirectories(gvfs).Order(StringComparer.Ordinal)) : string.Empty;
        // the MTP devices by name (libmtp searches only when the USB devices changed)
        var mtp = string.Join('|', _portableDevices.GetDevices().Select(d => d.Name));
        return mounts + "\n" + blocks + "\n" + phones + "\n" + mtp;
    }

    /// <summary>File systems of the kernel and of containers / snaps: never a drive of the list.</summary>
    private static readonly HashSet<string> s_pseudoFileSystems = new(StringComparer.Ordinal)
    {
        "proc", "sysfs", "cgroup", "cgroup2", "overlay", "squashfs", "nsfs", "devpts", "mqueue", "tracefs", "debugfs",
        "securityfs", "pstore", "bpf", "fusectl", "configfs", "hugetlbfs", "binfmt_misc", "efivarfs", "rpc_pipefs", "tmpfs",
        "devtmpfs", "ramfs", "autofs", "fuse.lxcfs", "fuse.snapfuse", "fuse.portal",
    };

    /// <summary>Where containers and snaps mount their own file systems (also bind mounts of a real disk).</summary>
    private static readonly string[] s_containerMountPrefixes =
        ["/proc/", "/sys/", "/var/lib/docker/", "/run/docker/", "/var/lib/containers/", "/run/containers/", "/snap/", "/var/snap/",
         "/run/snapd/", "/run/netns/", "/var/lib/kubelet/", "/run/k3s/", "/var/lib/lxd/"];

    /// <summary>
    /// The mount table without what a container or a snap mounts: Docker and snaps change it all the time and every
    /// change read the whole drive list again (memory audit, 4 December 2026). Lines are "device folder type options ...".
    /// </summary>
    internal static string MountSignature(string mounts)
    {
        var kept = new System.Text.StringBuilder();
        foreach (var line in mounts.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(' ');
            if (fields.Length < 3 || s_pseudoFileSystems.Contains(fields[2])
                || s_containerMountPrefixes.Any(p => (fields[1] + "/").StartsWith(p, StringComparison.Ordinal)))
            {
                continue;
            }
            kept.Append(fields[0]).Append(' ').Append(fields[1]).Append(' ').Append(fields[2]).Append('\n'); // not the options
        }
        return kept.ToString();
    }

    /// <summary>Loop devices (snaps, images), RAM disks and zram: no drive to list.</summary>
    internal static bool IsVirtualBlock(string name) =>
        name.StartsWith("loop", StringComparison.Ordinal) || name.StartsWith("ram", StringComparison.Ordinal) || name.StartsWith("zram", StringComparison.Ordinal);

    /// <summary>The file system type of a mount ("nfs4", "cifs", "autofs" ...); empty when it cannot be read.</summary>
    private static string FormatOf(DriveInfo drive)
    {
        try
        {
            return drive.DriveFormat;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    public override async Task<string> MountAsync(DriveItem drive, CancellationToken cancellationToken) =>
        drive.NeedsMount ? await LinuxDisks.MountAsync(drive.Device!, cancellationToken).ConfigureAwait(false) : drive.RootPath;

    public override void OpenWithDefaultApp(string path) => Start("xdg-open", path);

    public override IReadOnlyList<NextCommander.Platform.OpenWith.OpenWithApp> AppsToOpen(IReadOnlyList<string> paths) =>
        paths.Count == 0 ? [] : DesktopApps.Current.AppsFor(paths);

    /// <summary>The app's .desktop file's Exec line; a program file the user picked is started with the paths.</summary>
    public override void OpenWith(NextCommander.Platform.OpenWith.OpenWithApp app, IReadOnlyList<string> paths)
    {
        if (app.Id.EndsWith(".desktop", StringComparison.Ordinal))
        {
            DesktopApps.Open(app.Id, paths);
        }
        else
        {
            base.OpenWith(app, paths);
        }
    }

    public override void RunCommandLine(string commandLine, string workingDirectory, bool keepTerminalOpen)
    {
        if (keepTerminalOpen && FindTerminal() is { } terminal)
        {
            var shell = Environment.GetEnvironmentVariable("SHELL") ?? "/bin/sh";
            StartIn(workingDirectory, terminal, "-e", shell, "-c", commandLine + "; exec " + shell);
            return;
        }
        StartIn(workingDirectory, "/bin/sh", "-c", commandLine);
    }

    /// <summary>PulseAudio / PipeWire (paplay), else ALSA (aplay).</summary>
    public bool PlaySound(string file)
    {
        if (!File.Exists(file))
        {
            return false;
        }
        foreach (var player in new[] { "paplay", "pw-play", "aplay" })
        {
            try
            {
                Start(player, file);
                return true;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // not installed: the next one
            }
        }
        return false;
    }

    public override void OpenTerminal(string directory)
    {
        var terminal = FindTerminal() ?? throw new InvalidOperationException("No terminal emulator found.");
        StartIn(directory, terminal);
    }

    public override void RevealInSystemFileManager(string path) =>
        Start("xdg-open", Path.GetDirectoryName(path) ?? path);

    private static string? FindTerminal()
    {
        var env = Environment.GetEnvironmentVariable("TERMINAL");
        if (!string.IsNullOrEmpty(env) && FindOnPath(env) is { } t)
        {
            return t;
        }
        return s_terminals.Select(FindOnPath).FirstOrDefault(p => p is not null);
    }
}
