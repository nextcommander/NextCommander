using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Search;

/// <summary>
/// NextCommander's own file index (no Everything / plocate / Spotlight needed): the names, sizes and times of every file
/// and folder under the chosen roots, kept in memory and in a file of the settings folder.
/// <list type="bullet">
/// <item>The first build walks the roots in the background (below normal priority).</item>
/// <item>Later starts load the file and re-read only the folders whose modification time changed (a folder's time changes
/// when an entry is added, removed or renamed in it).</item>
/// <item>While running, file system watchers report changes; the folders concerned are read again a moment later. Where a
/// watcher cannot be used (Linux inotify limit) the roots are refreshed every few minutes instead.</item>
/// <item>Optionally (<see cref="UseChangeJournal"/>, Windows) a start reads the NTFS change journal from where the last run
/// left it instead of comparing folder times: only the folders it names are read again, and changes inside files (which
/// leave the folder's time as it was) are caught too. When the journal cannot tell (recreated, wrapped, not NTFS) the
/// folder times are compared as before.</item>
/// <item>Optionally (<see cref="FullCheckInterval"/>) every folder is read again now and then, whatever its time says.</item>
/// </list>
/// Queries match names against simple wildcards; the searcher checks every other criterion on the real file.
/// </summary>
public sealed partial class LocalFileIndex : IFileIndex, IDisposable
{
    private const string FileMagic = "NCIDX2";

    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    /// <summary>Every node; removed ones keep their slot until the index is saved and loaded again.</summary>
    private NodeStore _nodes = new();
    /// <summary>Root path → node; other folders are found by walking down their names.</summary>
    private readonly Dictionary<string, int> _rootNodes;
    private readonly string? _file;
    private readonly Func<string, bool> _excluded;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly HashSet<string> _pending;
    /// <summary>Files whose contents changed (size, time): only their own node is updated, not their folder read again.</summary>
    private readonly HashSet<string> _changedFiles;
    /// <summary>When each root was last checked whole after a watcher overflow (Environment.TickCount64).</summary>
    private readonly Dictionary<string, long> _overflowChecked = [];
    /// <summary>When the first change not yet flushed came (Environment.TickCount64; 0 = none).</summary>
    private long _firstPending;
    private readonly object _pendingLock = new();
    private readonly StringComparison _comparison;
    private CancellationTokenSource? _cts;
    private Timer? _flushTimer;
    private Timer? _periodicTimer;
    private Timer? _saveTimer;
    private Timer? _fullCheckTimer;
    /// <summary>Journal places up to which every change is surely in the index (written to the state file).</summary>
    private Dictionary<string, UsnJournal.Position> _journalSafe = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Journal places of the last save; safe once the watchers had time to report what came before.</summary>
    private (Dictionary<string, UsnJournal.Position> Places, DateTime Time)? _journalCandidate;
    private readonly object _stateLock = new();
    private int _dead;
    private int _busy;
    private bool _dirty;
    private volatile bool _disposed;
    /// <summary>Cancelled when closing: the timers' reads stop at once instead of holding up the exit.</summary>
    private readonly CancellationTokenSource _closing = new();

    /// <summary>
    /// How long the exit may read the folders reported in the last moments. What is left is read by the next start
    /// (user's report, 30 November 2026: a new folder tree read in full on exit kept the process alive for minutes after
    /// its window closed, and the next start waited for it as for a running instance).
    /// </summary>
    internal static TimeSpan ExitFlushLimit { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Something changed since the last save (tests).</summary>
    internal bool IsDirty => _dirty;

    /// <summary>Removed entries still in the store (tests).</summary>
    internal int Dead => _dead;

    /// <summary>Folders reported and not read yet (tests).</summary>
    internal int PendingCount
    {
        get
        {
            lock (_pendingLock)
            {
                return _pending.Count + _changedFiles.Count;
            }
        }
    }

    /// <param name="roots">Folders to index (whole drives or the home folder).</param>
    /// <param name="file">Where the index is kept between runs (null: memory only).</param>
    /// <param name="excluded">Folder names ("node_modules") or path prefixes ("C:\Windows\WinSxS") left out.</param>
    public LocalFileIndex(IEnumerable<string> roots, string? file, IEnumerable<string>? excluded = null)
    {
        _comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
        _rootNodes = new Dictionary<string, int>(comparer);
        _pending = new HashSet<string>(comparer);
        _changedFiles = new HashSet<string>(comparer);
        Roots = roots.Select(Normalize).Where(r => r.Length > 0).Distinct(comparer).ToList();
        _file = file;
        var rules = (excluded ?? []).Concat(DefaultExclusions()).Select(e => e.Trim()).Where(e => e.Length > 0).ToList();
        var names = new HashSet<string>(rules.Where(r => r.IndexOfAny(['/', '\\']) < 0), comparer);
        var prefixes = rules.Where(r => r.IndexOfAny(['/', '\\']) >= 0).Select(Normalize).ToList();
        // the index's own folder: saving the index would otherwise be a change of the index, saved again and again
        if (System.IO.Path.GetDirectoryName(file) is { Length: > 0 } own)
        {
            prefixes.Add(Normalize(System.IO.Path.GetFullPath(own)));
        }
        _excluded = path =>
        {
            var name = System.IO.Path.GetFileName(path);
            return names.Contains(name) || prefixes.Any(p => path.Equals(p, _comparison) || path.StartsWith(p + System.IO.Path.DirectorySeparatorChar, _comparison));
        };
    }

    public IReadOnlyList<string> Roots { get; }

    public string Name => "NextCommander index";

    /// <summary>Usable for queries: loaded or built at least once.</summary>
    public bool IsAvailable => IsReady;

    public bool IsReady { get; private set; }

    /// <summary>A build or refresh is running.</summary>
    public bool IsBusy => Volatile.Read(ref _busy) > 0;

    public long Files { get; private set; }

    public long Folders { get; private set; }

    public DateTime? LastUpdated { get; private set; }

    /// <summary>What the index is doing ("Taranıyor: C:\..." / "Hazır" ...), for the settings page.</summary>
    public string Status { get; private set; } = "Not started";

    /// <summary>Status or counts changed (any thread).</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// False: no file system watchers and no periodic refresh, only the changes reported through <see cref="Touched"/> /
    /// <see cref="ContentChanged"/> (tests whose own file writes must not be reported behind their back).
    /// </summary>
    internal bool UsesWatchers { get; init; } = true;

    /// <summary>How often the roots are refreshed when a watcher cannot be used.</summary>
    public TimeSpan PeriodicRefresh { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Delay between a change report and reading the folder again.</summary>
    public TimeSpan WatchDelay { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest a change waits under constant changes (each one moved the flush later: it never came).</summary>
    public TimeSpan MaxWatchDelay { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>The least time between two whole checks of a root after watcher overflows.</summary>
    public TimeSpan OverflowInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>At start, learn the changes from the NTFS change journal (Windows) instead of the folder times.</summary>
    public bool UseChangeJournal { get; set; }

    /// <summary>How often every folder is read again whatever its time says (zero: never).</summary>
    public TimeSpan FullCheckInterval { get; set; }

    /// <summary>When every folder was last read (the first build, a rebuild or a full check).</summary>
    public DateTime? LastFullCheck { get; private set; }

    /// <summary>How the last start brought the index up to date: "journal", "times" or "full" per root (tests, status).</summary>
    public IReadOnlyDictionary<string, string> StartMethods => _startMethods;

    private readonly Dictionary<string, string> _startMethods = new(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> DefaultExclusions()
    {
        yield return "$Recycle.Bin";
        yield return "System Volume Information";
        yield return "$WinREAgent";
        if (!OperatingSystem.IsWindows())
        {
            yield return "/proc";
            yield return "/sys";
            yield return "/dev";
            yield return "/run";
            yield return "/snap";
            yield return ".Trash";
            yield return ".Trashes";
        }
    }

    private static string Normalize(string path)
    {
        try
        {
            var full = System.IO.Path.GetFullPath(path.Trim());
            var root = System.IO.Path.GetPathRoot(full);
            return string.Equals(full, root, StringComparison.Ordinal) ? full : System.IO.Path.TrimEndingDirectorySeparator(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return string.Empty;
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------- start, build, refresh

    /// <summary>Loads the saved index, brings it up to date in the background and starts watching the roots.</summary>
    public Task StartAsync()
    {
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        return Task.Factory.StartNew(() => Run(rebuild: false, cts.Token), cts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Drops the index and builds it again from the disks.</summary>
    public Task RebuildAsync()
    {
        _cts?.Cancel();
        var cts = new CancellationTokenSource();
        _cts = cts;
        return Task.Factory.StartNew(() => Run(rebuild: true, cts.Token), cts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private void Run(bool rebuild, CancellationToken ct)
    {
        var previous = Thread.CurrentThread.Priority;
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        Interlocked.Increment(ref _busy);
        try
        {
            var saved = LoadState();
            if (rebuild)
            {
                Clear();
            }
            else if (_nodes.Count == 0 && _file is not null && File.Exists(_file))
            {
                SetStatus("Loading...");
                Load(_file);
            }
            var fresh = _nodes.Count == 0;
            IsReady = IsReady || !fresh;
            StartWatching();
            // the journal's place before anything is read: what changes after it is reported by the watchers
            var start = CaptureJournal();
            _startMethods.Clear();
            var full = !fresh && FullCheckDue();
            var replayed = fresh || full || rebuild ? [] : ReplayJournal(saved, ct);
            foreach (var root in Roots)
            {
                ct.ThrowIfCancellationRequested();
                if (replayed.Contains(root))
                {
                    _startMethods[root] = "journal";
                    continue;
                }
                _startMethods[root] = full || fresh ? "full" : "times";
                Refresh(root, ct, full);
            }
            Flush(ct); // the folders the journal named
            ct.ThrowIfCancellationRequested();
            if (fresh || full)
            {
                LastFullCheck = DateTime.UtcNow;
            }
            lock (_stateLock)
            {
                _journalSafe = start;
                _journalCandidate = null;
            }
            IsReady = true;
            LastUpdated = DateTime.Now;
            Save();
            SetStatus("Ready");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Stopped");
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
            Thread.CurrentThread.Priority = previous;
        }
    }

    private void Clear()
    {
        _lock.EnterWriteLock();
        try
        {
            _nodes.Clear();
            _rootNodes.Clear();
            _dead = 0;
            Files = Folders = 0;
            IsReady = false;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Brings a root up to date: folders whose modification time changed (or that are new) are read again; with
    /// <paramref name="full"/> every folder (sizes and times of files that changed inside an unchanged folder).
    /// </summary>
    private void Refresh(string root, CancellationToken ct, bool full = false)
    {
        if (!Directory.Exists(root))
        {
            return;
        }
        int rootNode;
        _lock.EnterWriteLock();
        try
        {
            if (!_rootNodes.TryGetValue(root, out rootNode))
            {
                rootNode = AddNode(-1, root, 0, 0, isDirectory: true);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
        var stack = new Stack<(int Node, string Path)>();
        stack.Push((rootNode, root));
        var visited = 0;
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (node, path) = stack.Pop();
            if (++visited % 500 == 0)
            {
                SetStatus(full ? $"Checking: {path}" : $"Scanning: {path}");
            }
            long modified;
            try
            {
                modified = Directory.GetLastWriteTimeUtc(path).Ticks;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            bool stale;
            _lock.EnterReadLock();
            try
            {
                stale = full || _nodes.Modified(node) != modified || !_nodes.IsListed(node);
            }
            finally
            {
                _lock.ExitReadLock();
            }
            if (stale)
            {
                ReadDirectory(node, path, modified);
            }
            _lock.EnterReadLock();
            try
            {
                for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
                {
                    if (_nodes.IsDirectory(child) && !_nodes.IsRemoved(child))
                    {
                        stack.Push((child, System.IO.Path.Combine(path, _nodes.Name(child))));
                    }
                }
            }
            finally
            {
                _lock.ExitReadLock();
            }
        }
    }

    /// <summary>Reads one folder (not its subfolders) and updates its entries: new ones added, gone ones removed, sizes and times.</summary>
    private void ReadDirectory(int node, string path, long modified)
    {
        var entries = new List<(string Name, long Size, long Modified, bool IsDirectory)>();
        var readable = true;
        try
        {
            foreach (var info in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                AttributesToSkip = 0,
                ReturnSpecialDirectories = false,
            }))
            {
                var full = info.FullName;
                if (info is DirectoryInfo dir)
                {
                    // links to folders are listed but not entered (no loops); excluded folders are left out
                    if (_excluded(full))
                    {
                        continue;
                    }
                    var isLink = (dir.Attributes & FileAttributes.ReparsePoint) != 0;
                    entries.Add((dir.Name, 0, isLink ? 0 : -1, !isLink));
                }
                else if (info is FileInfo file)
                {
                    long size;
                    try
                    {
                        size = file.Length;
                    }
                    catch (IOException)
                    {
                        size = 0;
                    }
                    entries.Add((file.Name, size, file.LastWriteTimeUtc.Ticks, false));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            readable = false;
        }
        _lock.EnterWriteLock();
        try
        {
            if (node >= _nodes.Count || _nodes.IsRemoved(node))
            {
                return;
            }
            // the index is saved only when something in it changed: a folder read again as it was is no change (before,
            // every read marked it, so the whole index was written every 5 minutes; memory audit, 4 December 2026)
            var changed = _nodes.Modified(node) != modified || !_nodes.IsListed(node);
            _nodes.SetModified(node, modified);
            if (!readable)
            {
                _nodes.MarkListed(node); // the children it had stay
                _dirty |= changed;
                return;
            }
            var byName = new Dictionary<string, int>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
            {
                byName[_nodes.Name(child)] = child;
            }
            var keep = new List<int>(entries.Count);
            foreach (var (name, size, time, isDirectory) in entries)
            {
                if (byName.Remove(name, out var existing) && _nodes.IsDirectory(existing) == isDirectory)
                {
                    if (!isDirectory && (_nodes.Size(existing) != size || _nodes.Modified(existing) != time))
                    {
                        _nodes.SetFile(existing, size, time);
                        changed = true;
                    }
                    keep.Add(existing);
                }
                else
                {
                    if (byName.Remove(name, out var replaced))
                    {
                        RemoveSubtree(replaced); // a file became a folder or the other way round
                    }
                    // a new folder gets time -1: the walk reads it
                    keep.Add(AddNode(node, name, size, isDirectory ? -1 : time, isDirectory));
                    changed = true;
                }
            }
            foreach (var gone in byName.Values)
            {
                RemoveSubtree(gone);
                changed = true;
            }
            _nodes.SetChildren(node, keep);
            _dirty |= changed;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private int AddNode(int parent, string name, long size, long modified, bool isDirectory)
    {
        var index = _nodes.Add(parent, name, size, modified, isDirectory);
        if (isDirectory)
        {
            if (parent < 0)
            {
                _rootNodes[name] = index;
            }
            else
            {
                Folders++;
            }
        }
        else
        {
            Files++;
        }
        return index;
    }

    private void RemoveSubtree(int index)
    {
        // paths are carried down: the names of removed parents are gone once they are marked
        var stack = new Stack<(int Index, string Path)>();
        stack.Push((index, PathOfLocked(index)));
        while (stack.Count > 0)
        {
            var (i, path) = stack.Pop();
            if (_nodes.IsRemoved(i))
            {
                continue;
            }
            if (_nodes.IsDirectory(i))
            {
                if (_nodes.Parent(i) < 0)
                {
                    _rootNodes.Remove(path);
                }
                for (var child = _nodes.FirstChild(i); child >= 0; child = _nodes.NextSibling(child))
                {
                    stack.Push((child, System.IO.Path.Combine(path, _nodes.Name(child))));
                }
                Folders--;
            }
            else
            {
                Files--;
            }
            _nodes.Remove(i);
            _dead++;
        }
    }

    /// <summary>The node of a folder (lock held): from its root down, name by name; -1 when it is not indexed.</summary>
    private int FindDirectoryLocked(string path)
    {
        var full = Normalize(path);
        foreach (var (root, rootNode) in _rootNodes)
        {
            if (full.Equals(root, _comparison))
            {
                return rootNode;
            }
            var prefix = root.EndsWith(System.IO.Path.DirectorySeparatorChar) ? root : root + System.IO.Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, _comparison))
            {
                continue;
            }
            var node = rootNode;
            foreach (var part in full[prefix.Length..].Split(System.IO.Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var next = -1;
                for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
                {
                    if (_nodes.IsDirectory(child) && !_nodes.IsRemoved(child) && _nodes.NameEquals(child, part, _comparison))
                    {
                        next = child;
                        break;
                    }
                }
                if (next < 0)
                {
                    return -1;
                }
                node = next;
            }
            return node;
        }
        return -1;
    }

    /// <summary>Full path of a node (lock held).</summary>
    private string PathOfLocked(int index)
    {
        var parts = new List<string>();
        for (var i = index; i >= 0; i = _nodes.Parent(i))
        {
            parts.Add(_nodes.Name(i));
        }
        parts.Reverse();
        return parts.Count == 1 ? parts[0] : System.IO.Path.Combine([.. parts]);
    }

    // ---------------------------------------------------------------- watching

    private void StartWatching()
    {
        StopWatching();
        var failed = false;
        foreach (var root in Roots.Where(r => UsesWatchers && Directory.Exists(r)))
        {
            try
            {
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                    InternalBufferSize = 64 * 1024,
                };
                watcher.Created += (_, e) => Touched(e.FullPath);
                watcher.Deleted += (_, e) => Touched(e.FullPath);
                watcher.Changed += (_, e) => ContentChanged(e.FullPath);
                watcher.Renamed += (_, e) =>
                {
                    Touched(e.OldFullPath);
                    Touched(e.FullPath);
                };
                watcher.Error += (_, _) => Overflowed(root);
                watcher.EnableRaisingEvents = true;
                _watchers.Add(watcher);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                failed = true; // e.g. the inotify watch limit on Linux
            }
        }
        _periodicTimer?.Dispose();
        _periodicTimer = UsesWatchers && (failed || _watchers.Count == 0) ? new Timer(_ => Guarded(RefreshAllQuietly), null, PeriodicRefresh, PeriodicRefresh) : null;
        _flushTimer ??= new Timer(_ => Guarded(() => Flush(_closing.Token)), null, Timeout.Infinite, Timeout.Infinite);
        _saveTimer ??= new Timer(_ => Guarded(SaveIfDirty), null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        // a long-running window does the full checks too; asked every hour (or as often as the interval, if shorter)
        var every = FullCheckInterval > TimeSpan.Zero && FullCheckInterval < TimeSpan.FromHours(1) ? FullCheckInterval : TimeSpan.FromHours(1);
        _fullCheckTimer?.Dispose();
        _fullCheckTimer = FullCheckInterval > TimeSpan.Zero ? new Timer(_ => Guarded(FullCheckIfDue), null, every, every) : null;
    }

    private bool FullCheckDue() =>
        FullCheckInterval > TimeSpan.Zero && (LastFullCheck is not { } last || DateTime.UtcNow - last >= FullCheckInterval);

    private void FullCheckIfDue()
    {
        if (IsBusy || !IsReady || !FullCheckDue())
        {
            return;
        }
        Interlocked.Increment(ref _busy);
        try
        {
            foreach (var root in Roots)
            {
                Refresh(root, CancellationToken.None, full: true);
            }
            LastFullCheck = DateTime.UtcNow;
            LastUpdated = DateTime.Now;
            _dirty = true;
            SetStatus("Ready");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
        }
    }

    // ---------------------------------------------------------------- change journal and state file

    private sealed class State
    {
        public DateTime? LastFullCheck { get; set; }

        public Dictionary<string, long[]> Journals { get; set; } = [];
    }

    private string? StateFile => _file is null ? null : _file + ".state";

    /// <summary>Reads the state file: when the last full check was, where the journals were left.</summary>
    private Dictionary<string, UsnJournal.Position> LoadState()
    {
        var places = new Dictionary<string, UsnJournal.Position>(StringComparer.OrdinalIgnoreCase);
        if (StateFile is not { } file || !File.Exists(file))
        {
            return places;
        }
        try
        {
            var state = System.Text.Json.JsonSerializer.Deserialize<State>(File.ReadAllText(file));
            LastFullCheck ??= state?.LastFullCheck;
            foreach (var (volume, place) in state?.Journals ?? [])
            {
                if (place is [var id, var usn])
                {
                    places[volume] = new UsnJournal.Position(id, usn);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            // no state: the folder times are compared
        }
        return places;
    }

    private void WriteState()
    {
        if (StateFile is not { } file)
        {
            return;
        }
        try
        {
            State state;
            lock (_stateLock)
            {
                state = new State { LastFullCheck = LastFullCheck, Journals = _journalSafe.ToDictionary(p => p.Key, p => new[] { p.Value.JournalId, p.Value.Usn }) };
            }
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(state));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Where the journals of the roots' volumes are now (empty when not used).</summary>
    private Dictionary<string, UsnJournal.Position> CaptureJournal()
    {
        var places = new Dictionary<string, UsnJournal.Position>(StringComparer.OrdinalIgnoreCase);
        if (!UseChangeJournal || !OperatingSystem.IsWindows())
        {
            return places;
        }
        foreach (var volume in Roots.Select(UsnJournal.VolumeOf).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (UsnJournal.Current(volume) is { } place)
            {
                places[volume] = place;
            }
        }
        return places;
    }

    /// <summary>
    /// Marks the folders the journal names as changed since the last run (read by the next <see cref="Flush"/>);
    /// returns the roots it could answer for.
    /// </summary>
    private HashSet<string> ReplayJournal(Dictionary<string, UsnJournal.Position> saved, CancellationToken ct)
    {
        var answered = new HashSet<string>(_rootNodes.Comparer);
        if (!UseChangeJournal || !OperatingSystem.IsWindows())
        {
            return answered;
        }
        foreach (var group in Roots.GroupBy(r => UsnJournal.VolumeOf(r) ?? string.Empty, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Key.Length == 0 || !saved.TryGetValue(group.Key, out var since))
            {
                continue;
            }
            var roots = group.Where(r => _rootNodes.ContainsKey(r) && Directory.Exists(r)).ToList();
            if (roots.Count == 0)
            {
                continue;
            }
            SetStatus($"Reading the change journal: {group.Key}");
            if (UsnJournal.ChangedFolders(group.Key, since, ct: ct) is not { } changes)
            {
                continue; // recreated, wrapped or unreadable: the folder times are compared
            }
            lock (_pendingLock)
            {
                foreach (var folder in changes.Folders.Where(Covers))
                {
                    _pending.Add(folder);
                }
            }
            answered.UnionWith(roots);
        }
        return answered;
    }

    /// <summary>The places captured at the last save become safe once the watchers had time to report what came before.</summary>
    private void PromoteJournal()
    {
        lock (_stateLock)
        {
            if (_journalCandidate is { } candidate && DateTime.UtcNow - candidate.Time >= TimeSpan.FromSeconds(10))
            {
                foreach (var (volume, place) in candidate.Places)
                {
                    _journalSafe[volume] = place;
                }
                _journalCandidate = null;
            }
        }
    }

    /// <summary>A timer's work: nothing once disposed, and no exception escapes to the thread pool.</summary>
    private void Guarded(Action action)
    {
        if (_disposed)
        {
            return;
        }
        try
        {
            action();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // disposed meanwhile, or a folder went away: the next change or refresh catches up
        }
    }

    private void StopWatching()
    {
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }
        _watchers.Clear();
    }

    /// <summary>A path changed: its folder (and, for a folder, the folder itself) is read again shortly.</summary>
    internal void Touched(string path)
    {
        if (_disposed || _excluded(path))
        {
            return;
        }
        lock (_pendingLock)
        {
            if (System.IO.Path.GetDirectoryName(path) is { } parent)
            {
                _pending.Add(parent);
            }
            _pending.Add(path);
        }
        Schedule();
    }

    /// <summary>
    /// A path's contents changed (the watcher's Changed): a file's own size and time are read again, not its whole
    /// folder (memory audit, 4 December 2026: a log written all the time listed its folder every second).
    /// </summary>
    internal void ContentChanged(string path)
    {
        if (_disposed || _excluded(path))
        {
            return;
        }
        lock (_pendingLock)
        {
            _changedFiles.Add(path);
        }
        Schedule();
    }

    internal void Overflowed(string root)
    {
        lock (_pendingLock)
        {
            _pending.Add("*" + root); // too many changes at once: the whole root is checked
        }
        Schedule();
    }

    /// <summary>A flush after <see cref="WatchDelay"/> of quiet, but at most <see cref="MaxWatchDelay"/> after the first change.</summary>
    private void Schedule()
    {
        var now = Environment.TickCount64;
        var first = Interlocked.CompareExchange(ref _firstPending, now, 0);
        var waited = first == 0 ? 0 : now - first;
        var delay = Math.Max(0, Math.Min(WatchDelay.TotalMilliseconds, MaxWatchDelay.TotalMilliseconds - waited));
        try
        {
            _flushTimer?.Change(TimeSpan.FromMilliseconds(delay), Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // a report that came in while closing
        }
    }

    /// <summary>Reads the reported folders again (new subfolders completely).</summary>
    public void Flush() => Flush(CancellationToken.None);

    /// <summary>
    /// <see cref="Flush()"/> that stops when <paramref name="ct"/> is cancelled; the folders not read yet stay reported
    /// (true: every reported folder was read).
    /// </summary>
    internal bool Flush(CancellationToken ct)
    {
        List<string> paths;
        List<string> files;
        var deferred = new List<string>();
        var deferFor = long.MaxValue;
        Interlocked.Exchange(ref _firstPending, 0);
        lock (_pendingLock)
        {
            paths = [];
            var now = Environment.TickCount64;
            foreach (var path in _pending)
            {
                // overflows again and again (a build, an unpacked archive): the whole root once a minute, not each time
                if (path.StartsWith('*') && _overflowChecked.TryGetValue(path, out var last)
                    && now - last < (long)OverflowInterval.TotalMilliseconds)
                {
                    deferred.Add(path);
                    deferFor = Math.Min(deferFor, last + (long)OverflowInterval.TotalMilliseconds - now);
                    continue;
                }
                if (path.StartsWith('*'))
                {
                    _overflowChecked[path] = now;
                }
                paths.Add(path);
            }
            _pending.Clear();
            _pending.UnionWith(deferred);
            // a file whose folder is read anyway needs nothing of its own
            var reading = new HashSet<string>(paths, _pending.Comparer);
            files = [.. _changedFiles.Where(f => !reading.Contains(f)
                && (System.IO.Path.GetDirectoryName(f) is not { } parent || !reading.Contains(parent)))];
            _changedFiles.Clear();
        }
        if (deferred.Count > 0)
        {
            try
            {
                // the deferred root at its time (a change reported meanwhile flushes sooner and defers it again)
                _flushTimer?.Change(TimeSpan.FromMilliseconds(Math.Max(deferFor, 0)), Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // closing
            }
        }
        if ((paths.Count == 0 && files.Count == 0) || _nodes.Count == 0)
        {
            return deferred.Count == 0;
        }
        foreach (var file in files)
        {
            if (!UpdateFile(file))
            {
                paths.Add(file); // not a known file (a folder, or new): as a reported path
                if (System.IO.Path.GetDirectoryName(file) is { } parent)
                {
                    paths.Add(parent);
                }
            }
        }
        if (paths.Count == 0)
        {
            LastUpdated = DateTime.Now;
            Changed?.Invoke(this, EventArgs.Empty);
            return deferred.Count == 0;
        }
        Interlocked.Increment(ref _busy);
        var done = 0;
        try
        {
            for (; done < paths.Count; done++)
            {
                ct.ThrowIfCancellationRequested();
                var path = paths[done];
                if (path.StartsWith('*'))
                {
                    Refresh(path[1..], ct);
                    continue;
                }
                int node;
                _lock.EnterReadLock();
                try
                {
                    node = FindDirectoryLocked(path);
                    if (node < 0)
                    {
                        continue; // a file, or a folder whose parent was read (and added it)
                    }
                }
                finally
                {
                    _lock.ExitReadLock();
                }
                if (Directory.Exists(path))
                {
                    ReadDirectory(node, path, Directory.GetLastWriteTimeUtc(path).Ticks);
                    RefreshNewFolders(node, path, ct);
                }
            }
            LastUpdated = DateTime.Now;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (OperationCanceledException)
        {
            // the rest (the one being read too) stays reported: the next flush or start reads it; folders left half
            // read keep their "never read" time, which a start's time comparison reads
            lock (_pendingLock)
            {
                _pending.UnionWith(paths.Skip(done));
            }
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the folder went away meanwhile: its parent's report removes it
            return true;
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
        }
    }

    /// <summary>A known file's size and time read again; false when the path is no indexed file (or is gone).</summary>
    private bool UpdateFile(string path)
    {
        if (System.IO.Path.GetDirectoryName(path) is not { } parent)
        {
            return false;
        }
        var name = System.IO.Path.GetFileName(path);
        int node = -1;
        _lock.EnterReadLock();
        try
        {
            var folder = FindDirectoryLocked(parent);
            if (folder < 0)
            {
                return true; // not in the index (excluded, or not read yet): nothing to update
            }
            for (var child = _nodes.FirstChild(folder); child >= 0; child = _nodes.NextSibling(child))
            {
                if (!_nodes.IsRemoved(child) && _nodes.NameEquals(child, name, _comparison))
                {
                    node = _nodes.IsDirectory(child) ? -1 : child;
                    break;
                }
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
        if (node < 0)
        {
            return false;
        }
        long size;
        long modified;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return false;
            }
            size = info.Length;
            modified = info.LastWriteTimeUtc.Ticks;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true; // being written: the next change reads it
        }
        _lock.EnterWriteLock();
        try
        {
            if (node < _nodes.Count && !_nodes.IsRemoved(node) && (_nodes.Size(node) != size || _nodes.Modified(node) != modified))
            {
                _nodes.SetFile(node, size, modified);
                _dirty = true;
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
        return true;
    }

    /// <summary>Folders under a node never read yet (time -1: added by a change report) are read with all their subfolders.</summary>
    private void RefreshNewFolders(int node, string path, CancellationToken ct)
    {
        List<(int Node, string Path)> fresh;
        _lock.EnterReadLock();
        try
        {
            fresh = [];
            for (var c = _nodes.FirstChild(node); c >= 0; c = _nodes.NextSibling(c))
            {
                if (_nodes.IsDirectory(c) && _nodes.Modified(c) == -1 && !_nodes.IsRemoved(c))
                {
                    fresh.Add((c, System.IO.Path.Combine(path, _nodes.Name(c))));
                }
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
        foreach (var (child, childPath) in fresh)
        {
            var stack = new Stack<(int, string)>();
            stack.Push((child, childPath));
            while (stack.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (n, p) = stack.Pop();
                try
                {
                    ReadDirectory(n, p, Directory.GetLastWriteTimeUtc(p).Ticks);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }
                _lock.EnterReadLock();
                try
                {
                    for (var c = _nodes.FirstChild(n); c >= 0; c = _nodes.NextSibling(c))
                    {
                        if (_nodes.IsDirectory(c) && !_nodes.IsRemoved(c))
                        {
                            stack.Push((c, System.IO.Path.Combine(p, _nodes.Name(c))));
                        }
                    }
                }
                finally
                {
                    _lock.ExitReadLock();
                }
            }
        }
    }

    private void RefreshAllQuietly()
    {
        if (IsBusy)
        {
            return;
        }
        Interlocked.Increment(ref _busy);
        try
        {
            foreach (var root in Roots)
            {
                Refresh(root, _closing.Token);
            }
            LastUpdated = DateTime.Now;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // closing
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            Interlocked.Decrement(ref _busy);
        }
    }

    // ---------------------------------------------------------------- queries

    /// <summary>Whether <paramref name="path"/> is under one of the roots.</summary>
    public bool Covers(string path)
    {
        var p = Normalize(path);
        return Roots.Any(r => p.Equals(r, _comparison) || p.StartsWith(r.EndsWith(System.IO.Path.DirectorySeparatorChar) ? r : r + System.IO.Path.DirectorySeparatorChar, _comparison));
    }

    /// <summary>A simple wildcard ("*.txt", "a?c*") as a whole-name, any-case regex.</summary>
    public static Regex PatternRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>A name test on a span (the index's names are decoded into a buffer, not made into strings).</summary>
    private delegate bool SpanMatcher(ReadOnlySpan<char> name);

    private static bool AnyMatch(List<SpanMatcher> matchers, ReadOnlySpan<char> name)
    {
        foreach (var matcher in matchers)
        {
            if (matcher(name))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// A name test for a simple wildcard, any case: "*.pdf" ends with, "rapor*" starts with, "*rapor*" contains, "a*b*c"
    /// the parts in order; a pattern with "?" uses <see cref="PatternRegex"/>.
    /// </summary>
    public static Func<string, bool> NameMatcher(string pattern)
    {
        var matcher = SpanNameMatcher(pattern);
        return name => matcher(name);
    }

    private static SpanMatcher SpanNameMatcher(string pattern)
    {
        if (pattern.Contains('?', StringComparison.Ordinal))
        {
            var regex = PatternRegex(pattern);
            return regex.IsMatch;
        }
        var parts = pattern.Split('*');
        if (parts.Length == 1)
        {
            return name => name.Equals(pattern, StringComparison.OrdinalIgnoreCase);
        }
        var first = parts[0];
        var last = parts[^1];
        var middle = parts[1..^1].Where(p => p.Length > 0).ToArray();
        return name =>
        {
            if (name.Length < first.Length + last.Length
                || !name.StartsWith(first, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(last, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            var at = first.Length;
            var end = name.Length - last.Length;
            foreach (var part in middle)
            {
                var found = name[at..end].IndexOf(part, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    return false;
                }
                at += found + part.Length;
            }
            return true;
        };
    }

    /// <summary>The paths under <paramref name="root"/> whose names match one of the patterns (all with none).</summary>
    public IReadOnlyList<string> Query(string root, IReadOnlyList<string> patterns, CancellationToken cancellationToken = default)
    {
        if (!IsReady || !Covers(root))
        {
            throw new IOException($"{Name}: {root} is not in the index.");
        }
        var matchers = patterns.Select(SpanNameMatcher).ToList();
        var result = new List<string>();
        var buffer = new char[NodeStore.MaxNameBytes];
        _lock.EnterReadLock();
        try
        {
            // the folder's entry, and a match's parents walked up to it: a path is made only for the matches under the
            // folder (before, for every match of the whole index; memory audit, 4 December 2026)
            var top = FindDirectoryLocked(root);
            if (top < 0)
            {
                return result;
            }
            for (var i = 0; i < _nodes.Count; i++)
            {
                if ((i & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                if (i == top || _nodes.IsRemoved(i) || _nodes.Parent(i) < 0
                    || (matchers.Count > 0 && !AnyMatch(matchers, buffer.AsSpan(0, _nodes.Name(i, buffer)))))
                {
                    continue;
                }
                var above = _nodes.Parent(i);
                while (above >= 0 && above != top)
                {
                    above = _nodes.Parent(above);
                }
                if (above == top)
                {
                    result.Add(PathOfLocked(i));
                }
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
        return result;
    }

    /// <summary>A quick open match: the full path, a folder or not, its score (more: better).</summary>
    public readonly record struct FuzzyResult(string Path, bool IsDirectory, int Score);

    /// <summary>
    /// Quick open (user's request, 19 December 2026): the <paramref name="max"/> best paths of the whole index for the
    /// query (<see cref="FuzzyMatch"/>), the best first; empty while the index is not ready.
    /// </summary>
    public IReadOnlyList<FuzzyResult> FindFuzzy(string text, int max, CancellationToken cancellationToken = default)
    {
        var query = FuzzyMatch.Parse(text);
        if (!IsReady || query.Name.Length == 0 || max <= 0)
        {
            return [];
        }
        var best = new PriorityQueue<(int Index, int Score), (int Score, int Index)>();
        var buffer = new char[NodeStore.MaxNameBytes];
        _lock.EnterReadLock();
        try
        {
            for (var i = 0; i < _nodes.Count; i++)
            {
                if ((i & 0xFFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                if (_nodes.IsRemoved(i) || _nodes.Parent(i) < 0)
                {
                    continue;
                }
                if (FuzzyMatch.Score(query.Name, buffer.AsSpan(0, _nodes.Name(i, buffer))) is not { } score)
                {
                    continue;
                }
                if (query.Folders.Count > 0 && !FuzzyMatch.FoldersMatch(query.Folders, PathOfLocked(_nodes.Parent(i))))
                {
                    continue;
                }
                if (best.Count < max)
                {
                    best.Enqueue((i, score), (score, -i));
                }
                else if (best.TryPeek(out _, out var lowest) && score > lowest.Score)
                {
                    best.EnqueueDequeue((i, score), (score, -i));
                }
            }
            var result = new List<FuzzyResult>(best.Count);
            while (best.TryDequeue(out var item, out _))
            {
                result.Add(new FuzzyResult(PathOfLocked(item.Index), _nodes.IsDirectory(item.Index), item.Score));
            }
            result.Reverse();
            return result;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public async IAsyncEnumerable<string> QueryAsync(string root, IReadOnlyList<string> patterns, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var paths = await Task.Run(() => Query(root, patterns, cancellationToken), cancellationToken).ConfigureAwait(false);
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return path;
        }
    }

    /// <summary>
    /// The files under <paramref name="root"/> at least <paramref name="minSize"/> big and last changed before
    /// <paramref name="beforeUtc"/>, the folders <paramref name="skipFolder"/> takes (name, depth below the root: 1 =
    /// right inside) not looked into; null: the root is not in the index or a folder under it was never read.
    /// </summary>
    public IReadOnlyList<string>? LargeFiles(string root, long minSize, DateTime beforeUtc, Func<string, int, bool> skipFolder, CancellationToken cancellationToken = default)
    {
        if (!IsReady || !Covers(root))
        {
            return null;
        }
        var before = beforeUtc.Ticks;
        var result = new List<string>();
        var buffer = new char[NodeStore.MaxNameBytes];
        _lock.EnterReadLock();
        try
        {
            var top = FindDirectoryLocked(root);
            if (top < 0 || !_nodes.IsListed(top))
            {
                return null;
            }
            var stack = new Stack<(int Node, int Depth)>();
            stack.Push((top, 0));
            var seen = 0;
            while (stack.Count > 0)
            {
                var (folder, depth) = stack.Pop();
                if ((++seen & 0x3FF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                if (!_nodes.IsListed(folder))
                {
                    return null; // not read yet: the disk is asked instead
                }
                for (var child = _nodes.FirstChild(folder); child >= 0; child = _nodes.NextSibling(child))
                {
                    if (_nodes.IsRemoved(child))
                    {
                        continue;
                    }
                    if (_nodes.IsDirectory(child))
                    {
                        if (!skipFolder(new string(buffer.AsSpan(0, _nodes.Name(child, buffer))), depth + 1))
                        {
                            stack.Push((child, depth + 1));
                        }
                    }
                    else if (_nodes.Size(child) >= minSize && _nodes.Modified(child) is >= 0 and var modified && modified < before)
                    {
                        result.Add(PathOfLocked(child));
                    }
                }
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }
        return result;
    }

    /// <summary>Total size of the files under a folder from the index (null: not indexed or not ready).</summary>
    public long? FolderSize(string folder)
    {
        if (!IsReady)
        {
            return null;
        }
        _lock.EnterReadLock();
        try
        {
            var start = FindDirectoryLocked(folder);
            if (start < 0 || !_nodes.IsListed(start))
            {
                return null;
            }
            long total = 0;
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                for (var child = _nodes.FirstChild(stack.Pop()); child >= 0; child = _nodes.NextSibling(child))
                {
                    if (_nodes.IsDirectory(child))
                    {
                        stack.Push(child);
                    }
                    else
                    {
                        total += _nodes.Size(child);
                    }
                }
            }
            return total;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    // ---------------------------------------------------------------- saving

    private void SaveIfDirty()
    {
        if (_dirty && !IsBusy)
        {
            Save();
            Compact();
        }
    }

    /// <summary>Removed entries kept before the store is made again without them.</summary>
    internal const int CompactMinimum = 100_000;

    /// <summary>
    /// Makes the store again without its removed entries when they are many (memory audit, 4 December 2026: they were
    /// only counted, so a folder of build output made and deleted again and again grew the index for the whole
    /// session). Only while no scan runs: a scan keeps entry numbers between its locks, and they change here.
    /// </summary>
    internal bool Compact(int minimum = CompactMinimum)
    {
        if (_dead < minimum || _dead < _nodes.Count / 4)
        {
            return false;
        }
        _lock.EnterWriteLock();
        try
        {
            if (Volatile.Read(ref _busy) > 0)
            {
                return false; // a scan that starts after this check waits for the lock before it reads an entry number
            }
            var old = _nodes;
            var store = new NodeStore();
            var map = new int[old.Count];
            for (var i = 0; i < old.Count; i++)
            {
                // a parent always comes before its children (it is added first), so it is mapped already
                var parent = old.Parent(i);
                if (old.IsRemoved(i) || (parent >= 0 && map[parent] < 0))
                {
                    map[i] = -1;
                    continue;
                }
                map[i] = store.Add(parent < 0 ? -1 : map[parent], old.NameBytes(i), old.Size(i), old.Modified(i), old.IsDirectory(i));
                if (old.IsListed(i))
                {
                    store.MarkListed(map[i]);
                }
            }
            // the children in their order
            for (var i = 0; i < old.Count; i++)
            {
                if (map[i] < 0 || !old.IsDirectory(i))
                {
                    continue;
                }
                var last = -1;
                for (var child = old.FirstChild(i); child >= 0; child = old.NextSibling(child))
                {
                    if (map[child] >= 0)
                    {
                        store.Append(map[i], map[child], last);
                        last = map[child];
                    }
                }
            }
            foreach (var root in _rootNodes.Keys.ToList())
            {
                if (map[_rootNodes[root]] is var node and >= 0)
                {
                    _rootNodes[root] = node;
                }
                else
                {
                    _rootNodes.Remove(root);
                }
            }
            _nodes = store;
            _dead = 0;
            return true;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>Writes the index (removed entries left out) to its file, replacing the old one at once.</summary>
    public void Save()
    {
        if (_file is null)
        {
            return;
        }
        PromoteJournal();
        var candidate = CaptureJournal();
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            _lock.EnterReadLock();
            try
            {
                using var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
                using var writer = new BinaryWriter(stream, Encoding.UTF8);
                writer.Write(FileMagic);
                writer.Write(Roots.Count);
                foreach (var root in Roots)
                {
                    writer.Write(root);
                }
                var map = new int[_nodes.Count];
                var live = 0;
                for (var i = 0; i < _nodes.Count; i++)
                {
                    map[i] = _nodes.IsRemoved(i) ? -1 : live++;
                }
                writer.Write(live);
                for (var i = 0; i < _nodes.Count; i++)
                {
                    if (_nodes.IsRemoved(i))
                    {
                        continue;
                    }
                    var parent = _nodes.Parent(i);
                    writer.Write(parent < 0 ? -1 : map[parent]);
                    writer.Write(_nodes.IsDirectory(i));
                    writer.Write(_nodes.Size(i));
                    writer.Write(_nodes.Modified(i));
                    // as BinaryWriter.Write(string) writes a name: its UTF-8 length, then the bytes
                    var name = _nodes.NameBytes(i);
                    writer.Write7BitEncodedInt(name.Length);
                    writer.Write(name);
                }
            }
            finally
            {
                _lock.ExitReadLock();
            }
            File.Move(temporary, _file, overwrite: true);
            _dirty = false;
            lock (_stateLock)
            {
                _journalCandidate = (candidate, DateTime.UtcNow);
            }
            WriteState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // kept in memory; the next save tries again
        }
    }

    private void Load(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var reader = new BinaryReader(stream, Encoding.UTF8);
            if (reader.ReadString() != FileMagic)
            {
                return;
            }
            var rootCount = reader.ReadInt32();
            for (var r = 0; r < rootCount; r++)
            {
                reader.ReadString(); // the roots of the file; the chosen ones decide (see below)
            }
            var count = reader.ReadInt32();
            if (count < 0)
            {
                throw new IOException("Damaged index file.");
            }
            // read straight into a new store: the names go from the file into the pages without becoming strings;
            // the roots no longer chosen are left out with everything under them (a parent always comes before its
            // children), so the store holds no removed node
            var loaded = new NodeStore();
            var map = new int[count];
            var lastChild = new List<int>();
            var name = new byte[NodeStore.MaxNameBytes];
            var comparer = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
            var roots = new Dictionary<string, int>(comparer);
            long files = 0, folders = 0;
            for (var i = 0; i < count; i++)
            {
                var parent = reader.ReadInt32();
                var isDirectory = reader.ReadBoolean();
                var size = reader.ReadInt64();
                var modified = reader.ReadInt64();
                var length = reader.Read7BitEncodedInt();
                if (length < 0 || length > name.Length || parent >= i)
                {
                    throw new IOException("Damaged index file.");
                }
                reader.BaseStream.ReadExactly(name, 0, length);
                var bytes = name.AsSpan(0, length);
                map[i] = -1;
                if (parent < 0)
                {
                    var root = Encoding.UTF8.GetString(bytes);
                    if (!Roots.Contains(root, comparer) || roots.ContainsKey(root))
                    {
                        continue;
                    }
                    map[i] = loaded.Add(-1, bytes, size, modified, isDirectory);
                    roots[root] = map[i];
                }
                else if (map[parent] is var mapped and >= 0)
                {
                    map[i] = loaded.Add(mapped, bytes, size, modified, isDirectory);
                    loaded.Append(mapped, map[i], lastChild[mapped]);
                    lastChild[mapped] = map[i];
                }
                else
                {
                    continue;
                }
                lastChild.Add(-1);
                if (isDirectory)
                {
                    loaded.MarkListed(map[i]); // as every folder had a (maybe empty) list of children before
                    if (parent >= 0)
                    {
                        folders++;
                    }
                }
                else
                {
                    files++;
                }
            }
            _lock.EnterWriteLock();
            try
            {
                _nodes = loaded;
                _rootNodes.Clear();
                foreach (var (root, node) in roots)
                {
                    _rootNodes[root] = node;
                }
                Files = files;
                Folders = folders;
                _dead = 0;
            }
            finally
            {
                _lock.ExitWriteLock();
            }
            LastUpdated = File.GetLastWriteTime(file);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or UnauthorizedAccessException or ArgumentException)
        {
            Clear(); // a damaged file: built again
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _cts?.Cancel();
        _closing.Cancel(); // a timer's read in progress stops
        StopWatching();
        _flushTimer?.Dispose();
        _periodicTimer?.Dispose();
        _saveTimer?.Dispose();
        _fullCheckTimer?.Dispose();
        // let a running read of a folder finish before the lock goes away
        var until = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref _busy) > 0 && DateTime.UtcNow < until)
        {
            Thread.Sleep(20);
        }
        if (Volatile.Read(ref _busy) == 0)
        {
            // changes reported in the last moments, for a short while at most; when they do not all fit, the journal's
            // safe place stays where it was so the next start reads them from there
            using var limit = new CancellationTokenSource(ExitFlushLimit);
            if (Flush(limit.Token))
            {
                PromoteJournal();
            }
            else
            {
                lock (_stateLock)
                {
                    _journalCandidate = null; // Save would promote it
                }
            }
            if (_dirty)
            {
                Save();
            }
            else
            {
                WriteState();
            }
        }
        if (Volatile.Read(ref _busy) == 0)
        {
            _lock.Dispose();
        }
    }
}
