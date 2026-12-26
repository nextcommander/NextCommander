namespace NextCommander.Vfs.Local;

/// <summary>FileSystemWatcher wrapper that coalesces bursts of events into one callback.</summary>
internal sealed class DirectoryWatcher : IDisposable
{
    private static readonly TimeSpan s_debounce = TimeSpan.FromMilliseconds(250);
    private readonly FileSystemWatcher _watcher;
    private readonly Timer _timer;
    private readonly Action? _onChanged;
    private readonly Action<IReadOnlyCollection<string>?>? _onNames;
    private int _disposed;

    /// <summary>The most names told at once; more: the whole folder is read again.</summary>
    internal const int MaxNames = 500;

    private readonly object _gate = new();
    private HashSet<string>? _names = new(StringComparer.Ordinal);

    public DirectoryWatcher(string path, Action onChanged)
        : this(path)
    {
        _onChanged = onChanged;
    }

    public DirectoryWatcher(string path, Action<IReadOnlyCollection<string>?> onChanged)
        : this(path)
    {
        _onNames = onChanged;
    }

    private DirectoryWatcher(string path)
    {
        _timer = new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
        _watcher = new FileSystemWatcher(path)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                | NotifyFilters.LastWrite | NotifyFilters.Attributes,
            InternalBufferSize = 64 * 1024,
        };
        _watcher.Changed += OnEvent;
        _watcher.Created += OnEvent;
        _watcher.Deleted += OnEvent;
        _watcher.Renamed += OnEvent;
        _watcher.Error += (_, _) =>
        {
            lock (_gate)
            {
                _names = null; // events were lost: read it all
            }
            Schedule();
        };
        _watcher.EnableRaisingEvents = true;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _timer.Dispose();
    }

    private void OnEvent(object sender, FileSystemEventArgs e)
    {
        lock (_gate)
        {
            if (_names is { } names)
            {
                Note(names, e.Name);
                if (e is RenamedEventArgs renamed)
                {
                    Note(names, renamed.OldName);
                }
                if (_names is not null && _names.Count > MaxNames)
                {
                    _names = null;
                }
            }
        }
        Schedule();
    }

    private void Note(HashSet<string> names, string? name)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(['/', '\\']) >= 0)
        {
            _names = null; // no name, or one below the folder: read it all
            return;
        }
        names.Add(name);
    }

    /// <summary>
    /// The longest a change waits: in a folder written to all the time (a download, a log) the quiet 250 ms never came
    /// and the list was not refreshed at all.
    /// </summary>
    private const long MaxWaitMs = 2000;

    /// <summary>When the first change not yet reported came (Environment.TickCount64; 0 = none).</summary>
    private long _firstPending;

    private void Schedule()
    {
        if (Volatile.Read(ref _disposed) == 0)
        {
            try
            {
                var now = Environment.TickCount64;
                var first = Interlocked.CompareExchange(ref _firstPending, now, 0);
                var waited = first == 0 ? 0 : now - first;
                var due = waited >= MaxWaitMs ? TimeSpan.Zero
                    : TimeSpan.FromMilliseconds(Math.Min(s_debounce.TotalMilliseconds, MaxWaitMs - waited));
                _timer.Change(due, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
                // raced with Dispose
            }
        }
    }

    private void Fire()
    {
        Interlocked.Exchange(ref _firstPending, 0);
        IReadOnlyCollection<string>? names;
        lock (_gate)
        {
            names = _names;
            _names = new HashSet<string>(StringComparer.Ordinal);
        }
        if (Volatile.Read(ref _disposed) == 0)
        {
            _onChanged?.Invoke();
            _onNames?.Invoke(names);
        }
    }
}
