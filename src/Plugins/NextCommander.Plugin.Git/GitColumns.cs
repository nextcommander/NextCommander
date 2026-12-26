using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using NextCommander.Core.Columns;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;
using NextCommander.Core.Collections;

namespace NextCommander.Plugin.Git;

/// <summary>
/// Git columns for files of a repository on this computer: the state (modified, added, untracked, ignored ...), and
/// the last commit that changed the file or folder (its subject, author, date and hash). One "git status" per
/// repository every few seconds, and one "git log" per folder and commit of HEAD feed every row of a folder.
/// </summary>
public sealed partial class GitColumns : IColumnProvider
{
    public const string StatusField = "git.status";
    public const string SubjectField = "git.subject";
    public const string AuthorField = "git.author";
    public const string DateField = "git.date";
    public const string HashField = "git.hash";

    /// <summary>How many commits one folder's "git log" reads for its rows; older files are looked up one by one.</summary>
    internal const int LogDepth = 2000;

    /// <summary>How long a repository's status and HEAD are used before they are read again (the plugin's settings).</summary>
    internal static TimeSpan Fresh { get; set; } = TimeSpan.FromSeconds(3);

    private readonly GitTool? _fixedTool;
    private readonly bool _installed;
    private readonly ConcurrentDictionary<string, string?> _repositories = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<(DateTime At, Status Status)>>> _status = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<(DateTime At, string Hash)>>> _heads = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<Dictionary<string, Commit>>>> _logs = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<Commit?>>> _single = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The plugin loader's constructor: the installed git, as the plugin's settings name it now.</summary>
    public GitColumns()
    {
        _installed = true;
        GitActions.RepositoryChanged += Forget;
    }

    public GitColumns(GitTool? tool)
    {
        _fixedTool = tool;
        GitActions.RepositoryChanged += Forget;
    }

    /// <summary>A stage, commit or switch changed the repository: its status, HEAD and logs are read again.</summary>
    private void Forget(string repository)
    {
        _status.TryRemove(repository, out _);
        _heads.TryRemove(repository, out _);
        foreach (var key in _logs.Keys.Where(k => k.StartsWith(repository, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _logs.TryRemove(key, out _);
        }
        foreach (var key in _single.Keys.Where(k => k.StartsWith(repository, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _single.TryRemove(key, out _);
        }
    }

    private GitTool? CurrentTool => _installed ? GitTool.Installed : _fixedTool;

    public string Id => "git";

    public string DisplayName => "Git";

    public IReadOnlyList<ColumnField> Fields { get; } =
    [
        new(StatusField, "Git status"),
        new(SubjectField, "Last commit"),
        new(AuthorField, "Commit author"),
        new(DateField, "Commit date", ColumnKind.Date),
        new(HashField, "Commit"),
    ];

    public bool Supports(VfsEntry entry) => CurrentTool is not null && entry.Path.IsLocal;

    /// <summary>The last commit that touched a path.</summary>
    internal sealed record Commit(string Hash, string Author, DateTime Time, string Subject);

    /// <summary>The changed paths of a repository (relative, with /), the ignored folders and the untracked ones.</summary>
    internal sealed record Status(Dictionary<string, string> Files, List<string> IgnoredFolders, List<string> UntrackedFolders)
    {
        /// <summary>The folders as sets, and every folder with a change below it: a row's state by a few lookups, not a
        /// scan of every changed path (memory audit, 4 December 2026).</summary>
        public HashSet<string> Ignored { get; } = new(IgnoredFolders, StringComparer.Ordinal);

        /// <summary>The branch line of the status (null: read without --branch).</summary>
        public BranchInfo? Branch { get; init; }

        /// <summary>Whether anything not ignored differs from the last commit (new files included).</summary>
        public bool IsDirty => UntrackedFolders.Count > 0 || Files.Values.Any(c => c != "!!");

        public HashSet<string> Untracked { get; } = new(UntrackedFolders, StringComparer.Ordinal);

        public HashSet<string> ChangedFolders { get; } = FoldersAbove(
            Files.Where(f => f.Value != "!!").Select(f => f.Key).Concat(UntrackedFolders));

        private static HashSet<string> FoldersAbove(IEnumerable<string> paths)
        {
            var folders = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
                {
                    if (!folders.Add(path[..slash]))
                    {
                        break; // its folders above are in already
                    }
                }
            }
            return folders;
        }

        /// <summary>Whether the path or a folder above it is in <paramref name="folders"/>.</summary>
        public static bool InOrUnder(HashSet<string> folders, string relative)
        {
            if (folders.Count == 0)
            {
                return false;
            }
            for (var end = relative.Length; end > 0; end = relative.LastIndexOf('/', end - 1))
            {
                if (folders.Contains(relative[..end]))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public async Task<IReadOnlyDictionary<string, object?>> GetValuesAsync(VfsEntry entry, IReadOnlyCollection<string> fieldIds, ProviderRegistry registry,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, object?>();
        if (CurrentTool is null || entry.Path.Path is not { Length: > 0 } full || Path.GetDirectoryName(full) is not { } folder || RepositoryOf(folder) is not { } repository)
        {
            return values;
        }
        var relative = Path.GetRelativePath(repository, full).Replace('\\', '/');
        if (relative == ".git" || relative.StartsWith(".git/", StringComparison.Ordinal))
        {
            return values;
        }
        try
        {
            if (fieldIds.Contains(StatusField))
            {
                var status = await StatusAsync(repository, cancellationToken).ConfigureAwait(false);
                values[StatusField] = StateOf(status, relative, entry.IsDirectory) is { } state ? Localizer.T(state) : null;
            }
            if (fieldIds.Any(f => f is SubjectField or AuthorField or DateField or HashField))
            {
                var commit = await LastCommitAsync(repository, relative, cancellationToken).ConfigureAwait(false);
                if (commit is not null)
                {
                    values[SubjectField] = commit.Subject;
                    values[AuthorField] = commit.Author;
                    values[DateField] = commit.Time;
                    values[HashField] = commit.Hash;
                }
            }
        }
        catch (IOException)
        {
            // not a working repository (a bare one, a broken one): no values
        }
        return values;
    }

    private string? RepositoryOf(string folder)
    {
        _repositories.Bound(5000);
        return _repositories.GetOrAdd(folder, GitTool.RepositoryOf);
    }

    // ---------------------------------------------------------------- status

    private async Task<Status> StatusAsync(string repository, CancellationToken cancellationToken)
    {
        // a status read since this call began is used whatever its age: a run longer than Fresh (a big repository)
        // would otherwise be thrown away and run again for ever
        var asked = DateTime.UtcNow;
        while (true)
        {
            var lazy = _status.GetOrAdd(repository, r => new Lazy<Task<(DateTime, Status)>>(() => ReadStatusAsync(r)));
            (DateTime At, Status Status) read;
            try
            {
                read = await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                _status.TryRemove(new KeyValuePair<string, Lazy<Task<(DateTime, Status)>>>(repository, lazy)); // asked again next time
                throw;
            }
            var (at, status) = read;
            var age = DateTime.UtcNow - at;
            if (at >= asked || age < Fresh || (age < QuietFresh && Quiet(repository, at)))
            {
                return status;
            }
            _status.TryRemove(new KeyValuePair<string, Lazy<Task<(DateTime, Status)>>>(repository, lazy)); // stale: read again
        }
    }

    /// <summary>How long a status is used while nothing in the repository changed (a watcher tells).</summary>
    internal static TimeSpan QuietFresh { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Per repository: its watcher and when it last saw a change (UTC ticks).</summary>
    private readonly ConcurrentDictionary<string, (FileSystemWatcher? Watcher, StrongBox<long> Changed)> _watched = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether nothing changed in the repository since <paramref name="since"/>: then its status is used again
    /// instead of running "git status" every 3 s while a panel shows it (memory audit, 4 December 2026). Only while the
    /// repository can be watched (<see cref="CanWatch"/>); else false (the 3 s stay).
    /// </summary>
    private bool Quiet(string repository, DateTime since)
    {
        if (!CanWatch(repository))
        {
            return false;
        }
        var (watcher, changed) = Watch(repository);
        return watcher is not null && Volatile.Read(ref changed.Value) < since.Ticks;
    }

    /// <summary>
    /// The most folders of a repository watched on Linux: there each folder takes an inotify watch of the user's limit
    /// (often 8,192 for every program together), so a big repository is not watched (20 December 2026: Linux had none).
    /// </summary>
    internal const int MaxWatchedFoldersOnLinux = 1500;

    private readonly ConcurrentDictionary<string, bool> _watchable = new(StringComparer.Ordinal);

    /// <summary>Whether the repository's tree is watched: always on Windows and macOS (one handle), small ones on Linux.</summary>
    private bool CanWatch(string repository) =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        || (OperatingSystem.IsLinux() && _watchable.GetOrAdd(repository, r => FolderCountBelow(r, MaxWatchedFoldersOnLinux)));

    /// <summary>Whether the tree under <paramref name="root"/> (.git's folders too: the watcher takes them) has fewer than <paramref name="limit"/> folders.</summary>
    internal static bool FolderCountBelow(string root, int limit)
    {
        var count = 0;
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            IEnumerable<string> children;
            try
            {
                children = Directory.EnumerateDirectories(pending.Pop());
                foreach (var child in children)
                {
                    if (++count >= limit)
                    {
                        return false;
                    }
                    if (!new DirectoryInfo(child).Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        pending.Push(child);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // an unreadable folder is not watched either
            }
        }
        return true;
    }

    /// <summary>The repository's watcher (made at the first call) and when it last saw a change of the files.</summary>
    private (FileSystemWatcher? Watcher, StrongBox<long> Changed) Watch(string repository) =>
        _watched.GetOrAdd(repository, r =>
        {
            var box = new StrongBox<long>(DateTime.UtcNow.Ticks);
            try
            {
                var w = new FileSystemWatcher(r)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                };
                void Seen(string path)
                {
                    // git's own work in .git (status refreshes the index, takes locks) is no change of the files; HEAD,
                    // refs and the index written by a commit, a switch or a stage elsewhere are
                    var inside = Path.GetRelativePath(r, path).Replace('\\', '/');
                    if (inside.StartsWith(".git/", StringComparison.Ordinal)
                        && (inside.EndsWith(".lock", StringComparison.Ordinal) || inside.StartsWith(".git/objects/", StringComparison.Ordinal)
                            || (inside == ".git/index" && Volatile.Read(ref _readingStatus) > 0)))
                    {
                        return;
                    }
                    Volatile.Write(ref box.Value, DateTime.UtcNow.Ticks);
                    ChangeSeen(r);
                }
                w.Changed += (_, e) => Seen(e.FullPath);
                w.Created += (_, e) => Seen(e.FullPath);
                w.Deleted += (_, e) => Seen(e.FullPath);
                w.Renamed += (_, e) => Seen(e.FullPath);
                w.Error += (_, _) => Volatile.Write(ref box.Value, DateTime.MaxValue.Ticks); // overflow: never quiet again
                w.EnableRaisingEvents = true;
                return (w, box);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                return (null, new StrongBox<long>(DateTime.MaxValue.Ticks));
            }
        });

    /// <summary>Status reads running now (their index refresh is not a change).</summary>
    private int _readingStatus;

    private async Task<(DateTime, Status)> ReadStatusAsync(string repository)
    {
        Interlocked.Increment(ref _readingStatus);
        try
        {
            return await ReadStatusCoreAsync(repository).ConfigureAwait(false);
        }
        finally
        {
            // the index written at the end of the run comes a moment later
            _ = Task.Delay(500).ContinueWith(_ => Interlocked.Decrement(ref _readingStatus), TaskScheduler.Default);
        }
    }

    private async Task<(DateTime, Status)> ReadStatusCoreAsync(string repository)
    {
        var at = DateTime.UtcNow; // before the run: a change while it runs makes it stale
        var text = await CurrentTool!.RunAsync(repository, ["status", "--porcelain=v1", "-z", "--branch", "--untracked-files=normal", "--ignored=matching"], CancellationToken.None).ConfigureAwait(false);
        return (at, ParseStatus(text));
    }

    /// <summary>"XY path\0" records (a rename or copy is followed by its old path).</summary>
    internal static Status ParseStatus(string text)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        var ignored = new List<string>();
        var untracked = new List<string>();
        BranchInfo? branch = null;
        var records = text.Split('\0');
        for (var i = 0; i < records.Length; i++)
        {
            var record = records[i];
            if (record.Length < 4)
            {
                continue;
            }
            var code = record[..2];
            var path = record[3..];
            if (code == "##")
            {
                branch = ParseBranch(path); // --branch: the first record
                continue;
            }
            if (code[0] is 'R' or 'C')
            {
                i++; // the old path
            }
            if (code == "!!" && path.EndsWith('/'))
            {
                ignored.Add(path.TrimEnd('/'));
                continue;
            }
            if (code == "??" && path.EndsWith('/'))
            {
                // --untracked-files=normal: one record for a folder instead of one per file inside (20,000 records read
                // every 3 s in a repository with a big untracked folder); its ignored files are still listed one by one
                untracked.Add(path.TrimEnd('/'));
                continue;
            }
            files[path] = code;
        }
        return new Status(files, ignored, untracked) { Branch = branch };
    }

    /// <summary>A file's state, or a folder's: ignored, or changes inside it. Null: unchanged.</summary>
    internal static string? StateOf(Status status, string relative, bool directory)
    {
        if (Status.InOrUnder(status.Ignored, relative))
        {
            return "Ignored";
        }
        var inUntracked = Status.InOrUnder(status.Untracked, relative);
        if (!directory)
        {
            return status.Files.TryGetValue(relative, out var code) ? Describe(code) : inUntracked ? "Untracked" : null;
        }
        return inUntracked || status.ChangedFolders.Contains(relative) ? "Changes inside" : null;
    }

    internal static string Describe(string code) => code switch
    {
        "??" => "Untracked",
        "!!" => "Ignored",
        "DD" or "AU" or "UD" or "UA" or "DU" or "AA" or "UU" => "Conflict",
        _ => (code[0] != ' ' ? code[0] : code[1]) switch
        {
            // "Changed", not "Modified": that is the date column of the application too (one text, one translation)
            'M' => code[0] != ' ' && code[1] == ' ' ? "Changed (staged)" : "Changed",
            'A' => "Added",
            'D' => "Deleted",
            'R' => "Renamed",
            'C' => "Copied",
            'T' => "Type changed",
            _ => "Changed",
        },
    };

    // ---------------------------------------------------------------- last commit

    private async Task<string> HeadAsync(string repository, CancellationToken cancellationToken)
    {
        var asked = DateTime.UtcNow; // as for the status: a read since this call began is used
        while (true)
        {
            var lazy = _heads.GetOrAdd(repository, r => new Lazy<Task<(DateTime, string)>>(async () =>
            {
                var at = DateTime.UtcNow;
                return (at, (await CurrentTool!.RunAsync(r, ["rev-parse", "HEAD"], CancellationToken.None).ConfigureAwait(false)).Trim());
            }));
            (DateTime At, string Hash) read;
            try
            {
                read = await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (IOException)
            {
                _heads.TryRemove(new KeyValuePair<string, Lazy<Task<(DateTime, string)>>>(repository, lazy));
                throw;
            }
            var (at, hash) = read;
            var age = DateTime.UtcNow - at;
            if (at >= asked || age < Fresh || (age < QuietFresh && Quiet(repository, at)))
            {
                return hash;
            }
            _heads.TryRemove(new KeyValuePair<string, Lazy<Task<(DateTime, string)>>>(repository, lazy));
        }
    }

    /// <summary>The last commit that changed a path: from its folder's log (one per folder and HEAD), else looked up alone.</summary>
    private async Task<Commit?> LastCommitAsync(string repository, string relative, CancellationToken cancellationToken)
    {
        var head = await HeadAsync(repository, cancellationToken).ConfigureAwait(false);
        var slash = relative.LastIndexOf('/');
        var folder = slash < 0 ? string.Empty : relative[..slash];
        var name = slash < 0 ? relative : relative[(slash + 1)..];
        _logs.Bound(500);
        var log = _logs.GetOrAdd(repository + "\n" + head + "\n" + folder, _ => new Lazy<Task<Dictionary<string, Commit>>>(() => FolderLogAsync(repository, folder)));
        var children = await log.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
        if (children.TryGetValue(name, out var commit))
        {
            return commit;
        }
        // older than the folder's log reaches (or never committed: null)
        _single.Bound(5000);
        var single = _single.GetOrAdd(repository + "\n" + head + "\n" + relative, _ => new Lazy<Task<Commit?>>(async () =>
        {
            var text = await CurrentTool!.RunAsync(repository, ["log", "-1", "--format=%h%x1f%an%x1f%ct%x1f%s", "--", relative], CancellationToken.None).ConfigureAwait(false);
            return ParseHeader(text.Trim());
        }));
        return await single.Value.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>One "git log --name-only" of a folder: the newest commit of each of its children (files and subfolders).</summary>
    private async Task<Dictionary<string, Commit>> FolderLogAsync(string repository, string folder)
    {
        var text = await CurrentTool!.RunAsync(repository,
            ["log", "-n", LogDepth.ToString(CultureInfo.InvariantCulture), "--name-only", "--format=%x1e%h%x1f%an%x1f%ct%x1f%s", "--", folder.Length == 0 ? "." : folder],
            CancellationToken.None).ConfigureAwait(false);
        return ParseFolderLog(text, folder);
    }

    internal static Dictionary<string, Commit> ParseFolderLog(string text, string folder)
    {
        var children = new Dictionary<string, Commit>(StringComparer.Ordinal);
        var prefix = folder.Length == 0 ? string.Empty : folder + "/";
        foreach (var record in text.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
        {
            var lines = record.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0 || ParseHeader(lines[0]) is not { } commit)
            {
                continue;
            }
            foreach (var path in lines.Skip(1))
            {
                if (!path.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }
                var rest = path[prefix.Length..];
                var child = rest.Split('/', 2)[0];
                children.TryAdd(child, commit); // the log is newest first
            }
        }
        return children;
    }

    private static Commit? ParseHeader(string line) =>
        line.Split('\x1f') is [var hash, var author, var seconds, var subject]
        && long.TryParse(seconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s)
            ? new Commit(hash, author, DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime, subject)
            : null;
}
