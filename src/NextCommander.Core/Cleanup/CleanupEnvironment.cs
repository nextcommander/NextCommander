using System.Diagnostics;

namespace NextCommander.Core.Cleanup;

/// <summary>The systems the disk cleanup knows.</summary>
public enum CleanupOs
{
    Windows,
    Linux,
    MacOS,
}

/// <summary>
/// Where the disk cleanup looks: the folders of this computer and user, the program's own folders, and what it asks the
/// system (a running program, the trash). Tests build one over a temp folder.
/// </summary>
public sealed record CleanupEnvironment
{
    public required CleanupOs Os { get; init; }

    public required string Home { get; init; }

    /// <summary>The user's temp folder (%TEMP%, $TMPDIR).</summary>
    public required string Temp { get; init; }

    /// <summary>The program's private temp folder when it is not inside <see cref="Temp"/> (Linux: ~/.cache/NextCommander/tmp); empty: none.</summary>
    public string OwnTemp { get; init; } = string.Empty;

    /// <summary>Windows: %LOCALAPPDATA%; elsewhere empty.</summary>
    public string LocalAppData { get; init; } = string.Empty;

    /// <summary>Linux: $XDG_CACHE_HOME or ~/.cache; elsewhere empty.</summary>
    public string CacheHome { get; init; } = string.Empty;

    /// <summary>The program's settings folder (thumbs, tiles, logs inside); null: not known.</summary>
    public string? SettingsFolder { get; init; }

    /// <summary>The settings folder of the program's earlier name, left after it was copied (null: none).</summary>
    public string? LegacySettingsFolder { get; init; }

    /// <summary>Folders never deleted nor deleted around (home, documents, pictures ... and drive roots).</summary>
    public IReadOnlyList<string> Protected { get; init; } = [];

    /// <summary>Whether a program runs (a process name).</summary>
    public Func<string, bool> IsRunning { get; init; } = RunningNow;

    /// <summary>The size and item count of the trash; null: the trash is not offered.</summary>
    public Func<(long Size, long Items)>? TrashContents { get; init; }

    public DateTime Now { get; init; } = DateTime.Now;

    /// <summary>Windows: the Windows folder (C:\Windows); elsewhere empty.</summary>
    public string WindowsFolder { get; init; } = string.Empty;

    /// <summary>Windows: the root of the system drive (C:\); elsewhere empty.</summary>
    public string SystemDrive { get; init; } = string.Empty;

    /// <summary>Windows: %ProgramData%; elsewhere empty.</summary>
    public string ProgramData { get; init; } = string.Empty;

    /// <summary>The root of the system's own folders ("/" on Linux and macOS; tests put it in a temp folder).</summary>
    public string SystemRoot { get; init; } = "/";

    /// <summary>Runs a program of the system (tests: a fake one).</summary>
    public Ai.ProgramRunner Run { get; init; } = CleanupPrograms.RunAsync;

    /// <summary>The full path of a program of the system (null: not installed).</summary>
    public Func<string, string?> FindProgram { get; init; } = CleanupPrograms.Find;

    /// <summary>The folders searched for projects' build output; empty: <see cref="CleanupCatalog.DefaultProjectFolders"/>.</summary>
    public IReadOnlyList<string> ProjectFolders { get; init; } = [];

    /// <summary>A project's build output is offered when nothing of the project changed for this long.</summary>
    public TimeSpan ProjectAge { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Installers in Downloads older than this are offered.</summary>
    public TimeSpan DownloadAge { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Large files: at least this many bytes ...</summary>
    public long LargeFileSize { get; init; } = 500L * 1024 * 1024;

    /// <summary>... not changed for this long.</summary>
    public TimeSpan LargeFileAge { get; init; } = TimeSpan.FromDays(180);

    /// <summary>
    /// The program's file index asked for large files (root, size, changed before (UTC), folders to skip by name and
    /// depth); null or a null answer: the folders are walked.
    /// </summary>
    public Func<string, long, DateTime, Func<string, int, bool>, CancellationToken, IReadOnlyList<string>?>? IndexedLargeFiles { get; init; }

    /// <summary>Windows: %APPDATA%; elsewhere empty.</summary>
    public string RoamingAppData { get; init; } = string.Empty;

    /// <summary>A path below <see cref="SystemRoot"/> ("var/log").</summary>
    public string System(string relative) => Path.Combine(SystemRoot, relative);

    /// <summary>This computer and user.</summary>
    public static CleanupEnvironment Current(string? settingsFolder, string? legacySettingsFolder, Func<(long Size, long Items)>? trash)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var os = OperatingSystem.IsWindows() ? CleanupOs.Windows : OperatingSystem.IsMacOS() ? CleanupOs.MacOS : CleanupOs.Linux;
        var cacheHome = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        return new CleanupEnvironment
        {
            Os = os,
            Home = home,
            Temp = Path.GetTempPath(),
            OwnTemp = os == CleanupOs.Linux ? NextCommander.Core.Config.PrivateTemp.Root : string.Empty,
            LocalAppData = os == CleanupOs.Windows ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : string.Empty,
            CacheHome = os == CleanupOs.Linux ? (string.IsNullOrEmpty(cacheHome) ? Path.Combine(home, ".cache") : cacheHome) : string.Empty,
            SettingsFolder = settingsFolder,
            LegacySettingsFolder = legacySettingsFolder,
            Protected = ProtectedFolders(home),
            TrashContents = trash,
            WindowsFolder = os == CleanupOs.Windows ? Environment.GetFolderPath(Environment.SpecialFolder.Windows) : string.Empty,
            SystemDrive = os == CleanupOs.Windows ? Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? "C:\\" : string.Empty,
            ProgramData = os == CleanupOs.Windows ? Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData) : string.Empty,
            IndexedLargeFiles = (root, size, before, skip, ct) => Search.FileIndexes.Local?.LargeFiles(root, size, before, skip, ct),
            RoamingAppData = os == CleanupOs.Windows ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : string.Empty,
        };
    }

    /// <summary>The user's own folders and the drive roots.</summary>
    public static IReadOnlyList<string> ProtectedFolders(string home)
    {
        var folders = new List<string> { home, Path.Combine(home, "Downloads") };
        foreach (var folder in new[]
        {
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.System,
        })
        {
            var path = Environment.GetFolderPath(folder);
            if (path.Length > 0)
            {
                folders.Add(path);
            }
        }
        try
        {
            folders.AddRange(DriveInfo.GetDrives().Select(d => d.RootDirectory.FullName));
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        return folders;
    }

    private static bool RunningNow(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
        {
            process.Dispose();
        }
        return processes.Length > 0;
    }
}
