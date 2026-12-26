namespace NextCommander.Core.Search;

public sealed partial class LocalFileIndex
{
    /// <summary>Folder totals kept at most (about 40 bytes each); beyond them a walk keeps its totals only while it needs them.</summary>
    internal const int MaxKeptTotals = 262_144;

    /// <summary>Raised by every change of the nodes (under the write lock): the kept totals belong to one generation.</summary>
    private long _generation;

    /// <summary>The total size of the files under a folder node, for <see cref="_totalsGeneration"/>. Guarded by itself.</summary>
    private readonly Dictionary<int, long> _totals = [];

    private long _totalsGeneration = -1;

    /// <summary>Changes the index's generation, then leaves the write lock (every writer goes through it).</summary>
    private void ExitWriteLock()
    {
        _generation++;
        _lock.ExitWriteLock();
    }

    /// <summary>Changes with every change of the index (a value worked out from it is stale once this differs).</summary>
    public long Generation => Interlocked.Read(ref _generation);

    /// <summary>Total size of the files under a folder from the index (null: not indexed or not ready).</summary>
    public long? FolderSize(string folder) => FolderSizes([folder])[0];

    /// <summary>
    /// The total size of the files under each folder from the index, null for one it does not cover (or while it is not
    /// ready). One read lock for the whole list; every folder's total is worked out once per generation of the index and
    /// kept (up to <see cref="MaxKeptTotals"/>), so the rows of a folder with thousands of subfolders cost one walk of its
    /// subtree together, and asking again costs a look-up.
    /// </summary>
    public long?[] FolderSizes(IReadOnlyList<string> folders, CancellationToken cancellationToken = default)
    {
        var result = new long?[folders.Count];
        if (!IsReady || folders.Count == 0)
        {
            return result;
        }
        _lock.EnterReadLock();
        try
        {
            lock (_totals)
            {
                ForgetOldTotalsLocked();
                for (var i = 0; i < folders.Count; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var node = FindDirectoryLocked(folders[i]);
                    if (node >= 0 && _nodes.IsListed(node))
                    {
                        result[i] = TotalLocked(node, cancellationToken);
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

    /// <summary>
    /// The totals of a folder's subfolders by name (the index's case rule), or null when the index does not cover the
    /// folder or has not read it. A subfolder the index has not read is left out. One look-up of the folder, then its
    /// children: a folder of thousands of subfolders is not looked up name by name from the root.
    /// </summary>
    public IReadOnlyDictionary<string, long>? SubfolderSizes(string folder, CancellationToken cancellationToken = default)
    {
        if (!IsReady)
        {
            return null;
        }
        _lock.EnterReadLock();
        try
        {
            var node = FindDirectoryLocked(folder);
            if (node < 0 || !_nodes.IsListed(node))
            {
                return null;
            }
            var result = new Dictionary<string, long>(StringComparer.FromComparison(_comparison));
            lock (_totals)
            {
                ForgetOldTotalsLocked();
                for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (_nodes.IsDirectory(child) && !_nodes.IsRemoved(child) && _nodes.IsListed(child))
                    {
                        result[_nodes.Name(child)] = TotalLocked(child, cancellationToken);
                    }
                }
            }
            return result;
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    /// <summary>The kept totals of an earlier generation are dropped (read lock and <see cref="_totals"/> held).</summary>
    private void ForgetOldTotalsLocked()
    {
        if (_totalsGeneration != _generation)
        {
            _totals.Clear();
            _totals.TrimExcess();
            _totalsGeneration = _generation;
        }
    }

    /// <summary>Folder totals kept (tests).</summary>
    internal int KeptTotals
    {
        get
        {
            lock (_totals)
            {
                return _totals.Count;
            }
        }
    }

    /// <summary>
    /// A folder's total (read lock and <see cref="_totals"/> held): its subfolders first (post-order, no recursion), each
    /// total kept for the generation while there is room; past it a walk keeps a subfolder's total only until its parent
    /// has added it up.
    /// </summary>
    private long TotalLocked(int top, CancellationToken cancellationToken)
    {
        if (_totals.TryGetValue(top, out var known))
        {
            return known;
        }
        var walk = new Dictionary<int, long>();
        var stack = new Stack<(int Node, bool Children)>();
        stack.Push((top, false));
        var seen = 0;
        while (stack.Count > 0)
        {
            var (node, children) = stack.Pop();
            if ((++seen & 0xFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            if (!children)
            {
                if (_totals.ContainsKey(node) || walk.ContainsKey(node))
                {
                    continue;
                }
                stack.Push((node, true));
                for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
                {
                    if (_nodes.IsDirectory(child) && !_nodes.IsRemoved(child) && !_totals.ContainsKey(child))
                    {
                        stack.Push((child, false));
                    }
                }
                continue;
            }
            long sum = 0;
            for (var child = _nodes.FirstChild(node); child >= 0; child = _nodes.NextSibling(child))
            {
                if (_nodes.IsRemoved(child))
                {
                    continue;
                }
                if (!_nodes.IsDirectory(child))
                {
                    sum += _nodes.Size(child);
                }
                else if (_totals.TryGetValue(child, out var kept))
                {
                    sum += kept;
                }
                else if (walk.Remove(child, out var walked))
                {
                    sum += walked;
                }
            }
            if (_totals.Count < MaxKeptTotals)
            {
                _totals[node] = sum;
            }
            else
            {
                walk[node] = sum;
            }
        }
        return _totals.TryGetValue(top, out var total) ? total : walk.GetValueOrDefault(top);
    }
}
