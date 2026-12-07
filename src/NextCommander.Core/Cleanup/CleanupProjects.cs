namespace NextCommander.Core.Cleanup;

/// <summary>
/// The build output of projects not changed for a while (user's request, 7 December 2026): node_modules beside a
/// package.json, bin / obj beside a .csproj, target beside a Cargo.toml or pom.xml, build / .gradle of Gradle ... found
/// in the project folders (<see cref="CleanupEnvironment.ProjectFolders"/>); each output folder is an item, the project
/// itself stays.
/// </summary>
public sealed class ProjectRule(string id, string name, string description) : CleanupRule(id, CleanupCategory.Developer, name, description)
{
    /// <summary>An output folder and what beside it makes it a project's (a file name, or "*.ext").</summary>
    public sealed record Output(string Folder, string[] Markers, string? Inside = null);

    // a Python project's files (the virtual environment beside them, its pyvenv.cfg inside); before Outputs, which uses it
    private static readonly string[] s_python = ["pyproject.toml", "requirements.txt", "setup.py", "setup.cfg", "Pipfile"];

    public static readonly IReadOnlyList<Output> Outputs =
    [
        new("node_modules", ["package.json"]),
        new(".next", ["package.json"]),
        new("bin", ["*.csproj", "*.fsproj", "*.vbproj"]),
        new("obj", ["*.csproj", "*.fsproj", "*.vbproj"]),
        new("target", ["Cargo.toml", "pom.xml"]),
        new("build", ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts", "pubspec.yaml"]),
        new(".gradle", ["build.gradle", "build.gradle.kts", "settings.gradle", "settings.gradle.kts"]),
        new(".venv", s_python, "pyvenv.cfg"),
        new("venv", s_python, "pyvenv.cfg"),
        new("__pycache__", ["*.py"]),
        new("Pods", ["Podfile"]),
    ];

    /// <summary>How deep below a project folder projects are looked for.</summary>
    public const int MaxDepth = 6;

    /// <summary>Folders read at most while looking (a project folder of a whole disk stays bounded).</summary>
    public const int MaxFolders = 50_000;

    /// <summary>Entries read at most for a project's last change; a bigger project counts as changed.</summary>
    public const int MaxAgeEntries = 20_000;

    private static readonly HashSet<string> s_outputNames = new(Outputs.Select(o => o.Folder), StringComparer.OrdinalIgnoreCase);

    public override bool FindsFiles => true;

    public override Task<CleanupFinding> MeasureAsync(CleanupEnvironment environment, CancellationToken cancellationToken) =>
        Task.Run(() => Measure(environment, cancellationToken), cancellationToken);

    protected override bool IsSafe(CleanupItem item, CleanupEnvironment environment) =>
        s_outputNames.Contains(Path.GetFileName(item.Path)) && Roots(environment).Any(root => CleanupSafety.IsSafe(item.Path, root, environment));

    /// <summary>The project folders of the environment, or the usual ones.</summary>
    public static IReadOnlyList<string> Roots(CleanupEnvironment environment) =>
        environment.ProjectFolders.Count > 0 ? environment.ProjectFolders : CleanupCatalog.DefaultProjectFolders(environment.Home);

    /// <summary>The output folders of a project folder (the markers beside them found).</summary>
    public static IEnumerable<string> OutputsOf(DirectoryInfo project, IReadOnlyCollection<string> entryNames)
    {
        foreach (var output in Outputs)
        {
            if (entryNames.Contains(output.Folder) && output.Markers.Any(m => m.StartsWith('*')
                ? entryNames.Any(n => n.EndsWith(m[1..], StringComparison.OrdinalIgnoreCase))
                : entryNames.Contains(m))
                && (output.Inside is null || File.Exists(Path.Combine(project.FullName, output.Folder, output.Inside))))
            {
                yield return Path.Combine(project.FullName, output.Folder);
            }
        }
    }

    private CleanupFinding Measure(CleanupEnvironment environment, CancellationToken ct)
    {
        var items = new List<CleanupItem>();
        var incomplete = false;
        var limit = environment.Now.ToUniversalTime() - environment.ProjectAge;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = 0;
        foreach (var root in Roots(environment))
        {
            if (!Directory.Exists(root))
            {
                continue;
            }
            var pending = new Stack<(DirectoryInfo Folder, int Depth)>();
            pending.Push((new DirectoryInfo(root), 0));
            while (pending.Count > 0 && folders < MaxFolders)
            {
                ct.ThrowIfCancellationRequested();
                var (folder, depth) = pending.Pop();
                folders++;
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
                var names = new HashSet<string>(entries.Select(e => e.Name), environment.Os == CleanupOs.Linux ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
                var outputs = OutputsOf(folder, names).ToList();
                if (outputs.Count > 0 && LastChange(folder, ct) < limit)
                {
                    foreach (var output in outputs.Select(o => new DirectoryInfo(o)))
                    {
                        if (output.Attributes.HasFlag(FileAttributes.ReparsePoint) || !seen.Add(output.FullName) || !CleanupSafety.IsSafe(output.FullName, root, environment))
                        {
                            continue;
                        }
                        var (size, files, newest, unreadable) = CleanupPaths.Measure(output, ct);
                        incomplete |= unreadable;
                        items.Add(new CleanupItem(output.FullName, true, size, files, newest.ToLocalTime()));
                    }
                }
                if (depth >= MaxDepth)
                {
                    continue;
                }
                foreach (var sub in entries.OfType<DirectoryInfo>())
                {
                    // output folders, hidden ones (.git) and links are not looked into
                    if (!sub.Attributes.HasFlag(FileAttributes.ReparsePoint) && !sub.Name.StartsWith('.') && !s_outputNames.Contains(sub.Name))
                    {
                        pending.Push((sub, depth + 1));
                    }
                }
            }
            incomplete |= folders >= MaxFolders;
        }
        return new CleanupFinding(this, items) { Incomplete = incomplete };
    }

    /// <summary>
    /// When a file of the project last changed, its output and hidden folders left out; a project too big to read
    /// counts as changed now.
    /// </summary>
    public static DateTime LastChange(DirectoryInfo project, CancellationToken ct)
    {
        var newest = DateTime.MinValue;
        var read = 0;
        var pending = new Stack<DirectoryInfo>();
        pending.Push(project);
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var folder = pending.Pop();
            IEnumerable<FileSystemInfo> entries;
            try
            {
                entries = [.. folder.EnumerateFileSystemInfos()];
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                continue;
            }
            foreach (var entry in entries)
            {
                if (++read > MaxAgeEntries)
                {
                    return DateTime.MaxValue;
                }
                if (entry is DirectoryInfo sub)
                {
                    if (!sub.Attributes.HasFlag(FileAttributes.ReparsePoint) && !sub.Name.StartsWith('.') && !s_outputNames.Contains(sub.Name))
                    {
                        pending.Push(sub);
                    }
                }
                else if (entry.LastWriteTimeUtc > newest)
                {
                    newest = entry.LastWriteTimeUtc;
                }
            }
        }
        return newest;
    }
}
