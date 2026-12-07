using System.Text.Json;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Pools;

/// <summary>
/// Selection pools (user's request, 5 December 2026): named lists of files and folders gathered from any places (local
/// folders, servers, archives), shown together in a panel (<c>pool:///name</c>) to be worked on at once. Kept in one
/// file of the settings folder (<c>pools.json</c>) by full path, in the order they were added; the program's own
/// moves and renames take the items along. A pool holds paths only: nothing is copied.
/// </summary>
public sealed class PoolStore
{
    /// <summary>The pool there always is (the user may rename it; a new one comes when every pool was deleted).</summary>
    public const string DefaultName = "Default Pool";

    /// <summary>The default pool's name before 6 December 2026: a stored pool of this name is read as <see cref="DefaultName"/>.</summary>
    internal const string OldDefaultName = "Pool";

    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };
    private static readonly StringComparer s_paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly List<(string Name, List<string> Items)> _pools = [];
    private readonly Lock _gate = new();

    public PoolStore(string? file)
    {
        File = file;
        if (file is not null && System.IO.File.Exists(file))
        {
            try
            {
                using var stream = System.IO.File.OpenRead(file);
                foreach (var pool in JsonSerializer.Deserialize<List<StoredPool>>(stream) ?? [])
                {
                    if (NameProblem(pool.Name) is null && Find(pool.Name) < 0)
                    {
                        _pools.Add((pool.Name.Trim(), [.. pool.Items.Distinct(s_paths)]));
                        if (pool.Last == true)
                        {
                            _last = pool.Name.Trim();
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // a damaged file: empty pools rather than no program
            }
            if (Find(DefaultName) < 0 && Find(OldDefaultName) is >= 0 and var old)
            {
                // the old default's name (user's request, 6 December 2026); written with the next change
                if (string.Equals(_last, _pools[old].Name, StringComparison.OrdinalIgnoreCase))
                {
                    _last = DefaultName;
                }
                _pools[old] = (DefaultName, _pools[old].Items);
            }
        }
        if (_pools.Count == 0)
        {
            _pools.Add((DefaultName, []));
        }
    }

    /// <summary>The store of the program (null until the settings are loaded; tests make their own).</summary>
    public static PoolStore? Current { get; set; }

    /// <summary>The file the pools are kept in (null: in memory only).</summary>
    public string? File { get; }

    /// <summary>A pool or its items changed.</summary>
    public event EventHandler? Changed;

    private sealed class StoredPool
    {
        public string Name { get; set; } = string.Empty;

        public List<string> Items { get; set; } = [];

        /// <summary>True on the pool used last (left out on the others; an older program ignores it).</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public bool? Last { get; set; }
    }

    private string? _last;

    /// <summary>
    /// The pool added to or made last (Add to pool offers it first, also after a restart: user's request, 5 December
    /// 2026), in its own spelling; null: none, or it was deleted. Setting an unknown name changes nothing.
    /// </summary>
    public string? Last
    {
        get
        {
            lock (_gate)
            {
                return _last is not null && Find(_last) is >= 0 and var i ? _pools[i].Name : null;
            }
        }
        set
        {
            lock (_gate)
            {
                if (value is null || Find(value) is not (>= 0 and var i) || string.Equals(_last, _pools[i].Name, StringComparison.Ordinal))
                {
                    return;
                }
                _last = _pools[i].Name;
            }
            Save();
        }
    }

    /// <summary>The pools' names in their order.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            lock (_gate)
            {
                return [.. _pools.Select(p => p.Name)];
            }
        }
    }

    public bool Exists(string name)
    {
        lock (_gate)
        {
            return Find(name) >= 0;
        }
    }

    /// <summary>The pool's own spelling of a name (case-insensitive match), or null.</summary>
    public string? NameOf(string name)
    {
        lock (_gate)
        {
            return Find(name) is >= 0 and var i ? _pools[i].Name : null;
        }
    }

    private int Find(string name) => _pools.FindIndex(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>What is wrong with a pool's name: it is a folder name in the panel (no "/" or "\").</summary>
    public static string? NameProblem(string? name) =>
        string.IsNullOrWhiteSpace(name) ? "The name is empty."
        : name.IndexOfAny(['/', '\\']) >= 0 ? "A pool's name cannot contain / or \\."
        : null;

    /// <summary>The items of a pool, in the order they were added (empty for an unknown pool).</summary>
    public IReadOnlyList<VfsPath> ItemsOf(string name)
    {
        lock (_gate)
        {
            if (Find(name) is not (>= 0 and var i))
            {
                return [];
            }
            var paths = new List<VfsPath>();
            foreach (var text in _pools[i].Items)
            {
                if (VfsPath.TryParse(text, out var path) && path is not null)
                {
                    paths.Add(path);
                }
            }
            return paths;
        }
    }

    public int CountOf(string name)
    {
        lock (_gate)
        {
            return Find(name) is >= 0 and var i ? _pools[i].Items.Count : 0;
        }
    }

    /// <summary>Adds items to a pool (made when it does not exist); returns how many were new.</summary>
    public int Add(string name, IEnumerable<VfsPath> paths)
    {
        int added;
        lock (_gate)
        {
            var i = Find(name);
            if (i < 0)
            {
                _pools.Add((name.Trim(), []));
                i = _pools.Count - 1;
            }
            var items = _pools[i].Items;
            var known = items.ToHashSet(s_paths);
            added = 0;
            foreach (var path in paths)
            {
                if (known.Add(path.ToString()))
                {
                    items.Add(path.ToString());
                    added++;
                }
            }
        }
        Save();
        return added;
    }

    /// <summary>Takes items out of a pool (the files stay where they are); returns how many were in it.</summary>
    public int Remove(string name, IEnumerable<VfsPath> paths)
    {
        int removed;
        lock (_gate)
        {
            if (Find(name) is not (>= 0 and var i))
            {
                return 0;
            }
            var gone = paths.Select(p => p.ToString()).ToHashSet(s_paths);
            removed = _pools[i].Items.RemoveAll(gone.Contains);
        }
        if (removed > 0)
        {
            Save();
        }
        return removed;
    }

    /// <summary>Empties a pool.</summary>
    public void Clear(string name)
    {
        lock (_gate)
        {
            if (Find(name) is >= 0 and var i)
            {
                _pools[i].Items.Clear();
            }
        }
        Save();
    }

    /// <summary>A new, empty pool; false when the name is taken or not allowed.</summary>
    public bool Create(string name)
    {
        lock (_gate)
        {
            if (NameProblem(name) is not null || Find(name) >= 0)
            {
                return false;
            }
            _pools.Add((name.Trim(), []));
        }
        Save();
        return true;
    }

    /// <summary>Renames a pool; false when it does not exist or the new name is taken or not allowed.</summary>
    public bool Rename(string name, string newName)
    {
        lock (_gate)
        {
            var i = Find(name);
            var other = Find(newName);
            if (i < 0 || NameProblem(newName) is not null || (other >= 0 && other != i))
            {
                return false;
            }
            if (string.Equals(_last, _pools[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                _last = newName.Trim(); // the last used pool stays so under its new name
            }
            _pools[i] = (newName.Trim(), _pools[i].Items);
        }
        Save();
        return true;
    }

    /// <summary>Deletes a pool (its files stay where they are); the last one gone, an empty default pool takes its place.</summary>
    public bool Delete(string name)
    {
        lock (_gate)
        {
            if (Find(name) is not (>= 0 and var i))
            {
                return false;
            }
            if (string.Equals(_last, _pools[i].Name, StringComparison.OrdinalIgnoreCase))
            {
                _last = null;
            }
            _pools.RemoveAt(i);
            if (_pools.Count == 0)
            {
                _pools.Add((DefaultName, []));
            }
        }
        Save();
        return true;
    }

    /// <summary>A file or folder was moved or renamed by the program: it (and everything inside a folder) stays in its pools under the new path.</summary>
    public void Moved(VfsPath from, VfsPath to)
    {
        var source = from.ToString().TrimEnd('/', '\\');
        var target = to.ToString().TrimEnd('/', '\\');
        var comparison = s_paths.Equals(StringComparer.Ordinal) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var changed = false;
        lock (_gate)
        {
            foreach (var (_, items) in _pools)
            {
                for (var i = 0; i < items.Count; i++)
                {
                    var item = items[i];
                    if (s_paths.Equals(item.TrimEnd('/', '\\'), source))
                    {
                        items[i] = target;
                        changed = true;
                    }
                    else if (item.Length > source.Length && item.StartsWith(source, comparison) && item[source.Length] is '/' or '\\')
                    {
                        items[i] = target + item[source.Length..];
                        changed = true;
                    }
                }
            }
        }
        if (changed)
        {
            Save();
        }
    }

    private void Save()
    {
        if (File is { } file)
        {
            lock (_gate)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    var temp = file + ".tmp";
                    System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(_pools.Select(p => new StoredPool
                    {
                        Name = p.Name,
                        Items = p.Items,
                        Last = string.Equals(p.Name, _last, StringComparison.OrdinalIgnoreCase) ? true : null,
                    }).ToList(), s_json));
                    System.IO.File.Move(temp, file, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // kept in memory; written with the next change
                }
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
