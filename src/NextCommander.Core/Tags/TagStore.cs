using System.Text.Json;
using NextCommander.Core.Columns;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tags;

/// <summary>A tag files can have: its name and its color label (#RRGGBB).</summary>
public sealed class TagDefinition
{
    public string Name { get; set; } = string.Empty;

    public string Color { get; set; } = "#808080";

    /// <summary>The tags of a new installation: colors with their names, as the user's own labels to rename.</summary>
    public static List<TagDefinition> Defaults() =>
    [
        new() { Name = "Red", Color = "#E53935" },
        new() { Name = "Orange", Color = "#FB8C00" },
        new() { Name = "Yellow", Color = "#FDD835" },
        new() { Name = "Green", Color = "#43A047" },
        new() { Name = "Blue", Color = "#1E88E5" },
        new() { Name = "Purple", Color = "#8E24AA" },
        new() { Name = "Gray", Color = "#757575" },
    ];
}

/// <summary>
/// Where the tags of some files live outside the program (user's request, 19 December 2026: Finder's tags on macOS): the
/// files' own tags, read and written there, so another program sees the same ones.
/// </summary>
public interface IFileTagSource
{
    /// <summary>The tags of this path live in the source (a local file on macOS).</summary>
    bool Handles(VfsPath path);

    /// <summary>The tags of the path, in their order.</summary>
    IReadOnlyList<string> Read(VfsPath path);

    /// <summary>Sets the tags of the path; whether it could.</summary>
    bool Write(VfsPath path, IReadOnlyList<string> tags);

    /// <summary>The paths that have the tag (Spotlight's index on macOS).</summary>
    IReadOnlyList<VfsPath> PathsWith(string tag);

    /// <summary>The tags of one handled file onto another as they are (colors too).</summary>
    void Copy(VfsPath from, VfsPath to);
}

/// <summary>
/// The tags of files and folders (user's request, 23 November 2026), kept in one file of the settings folder
/// (<c>tags.json</c>) by the full path, so they work the same on every system and every place (local, servers,
/// archives). The program's own copy, move and rename take them along; a file moved by another program loses them.
/// With a <see cref="Source"/> (macOS: Finder's tags, 19 December 2026) the files it handles keep their tags themselves:
/// they go along with any copy or move, and Finder shows the same ones.
/// </summary>
public sealed class TagStore
{
    private static readonly JsonSerializerOptions s_json = new() { WriteIndented = true };
    private static readonly StringComparer s_paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<string, List<string>> _tags = new(s_paths);
    private readonly Lock _gate = new();

    public TagStore(string? file)
    {
        File = file;
        if (file is not null && System.IO.File.Exists(file))
        {
            try
            {
                using var stream = System.IO.File.OpenRead(file);
                foreach (var (path, tags) in JsonSerializer.Deserialize<Dictionary<string, List<string>>>(stream) ?? [])
                {
                    if (tags.Count > 0)
                    {
                        _tags[path] = tags;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // a damaged file: no tags rather than no program
            }
        }
    }

    /// <summary>The store of the program (null until the settings are loaded; tests make their own).</summary>
    public static TagStore? Current { get; set; }

    /// <summary>The file the tags are kept in (null: in memory only).</summary>
    public string? File { get; }

    /// <summary>Tags were added, removed or moved.</summary>
    public event EventHandler? Changed;

    private int _version;

    /// <summary>Grows with every change the program makes (a list keeps the tags it read while this stays).</summary>
    public int Version => Volatile.Read(ref _version);

    /// <summary>Where the tags of the files it handles live (Finder's on macOS); null: all in tags.json.</summary>
    public IFileTagSource? Source { get; set; }

    private bool Outside(VfsPath path) => Source?.Handles(path) == true;

    /// <summary>
    /// The tags tags.json holds for files the <see cref="Source"/> handles go to their files (added to the ones they have)
    /// and out of tags.json; files that are not there now keep theirs here. Returns how many files got tags.
    /// </summary>
    public int HandOver()
    {
        if (Source is not { } source)
        {
            return 0;
        }
        List<(string Key, VfsPath Path, List<string> Tags)> moving;
        lock (_gate)
        {
            moving = [.. _tags.Select(t => (t.Key, Path: KeyPath(t.Key), t.Value)).Where(t => t.Path is { } p && source.Handles(p)).Select(t => (t.Key, t.Path!, t.Value))];
        }
        var moved = 0;
        foreach (var (key, path, tags) in moving)
        {
            if (!System.IO.File.Exists(path.Path) && !Directory.Exists(path.Path))
            {
                continue;
            }
            var current = source.Read(path).ToList();
            current.AddRange(tags.Where(t => !current.Contains(t, StringComparer.OrdinalIgnoreCase)));
            if (source.Write(path, current))
            {
                lock (_gate)
                {
                    _tags.Remove(key);
                }
                moved++;
            }
        }
        if (moved > 0)
        {
            Save();
        }
        return moved;
    }

    private static VfsPath? KeyPath(string key)
    {
        try
        {
            return VfsPath.Parse(key);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string Key(VfsPath path) => path.ToString().TrimEnd('/', '\\') is { Length: > 0 } key ? key : path.ToString();

    /// <summary>The tags of a file or folder, in the order given.</summary>
    public IReadOnlyList<string> TagsOf(VfsPath path)
    {
        if (Outside(path))
        {
            return Source!.Read(path);
        }
        lock (_gate)
        {
            return _tags.TryGetValue(Key(path), out var tags) ? [.. tags] : [];
        }
    }

    /// <summary>Whether anything has tags (a panel needs no lookups otherwise).</summary>
    public bool IsEmpty
    {
        get
        {
            if (Source is not null)
            {
                return false; // any file may have tags of its own
            }
            lock (_gate)
            {
                return _tags.Count == 0;
            }
        }
    }

    /// <summary>
    /// The tag on every one of <paramref name="paths"/>, or off every one when they all have it already (a toggle for a
    /// selection). Returns whether it was added.
    /// </summary>
    public bool Toggle(IReadOnlyCollection<VfsPath> paths, string tag)
    {
        var add = !paths.All(p => TagsOf(p).Contains(tag, StringComparer.OrdinalIgnoreCase));
        foreach (var path in paths.Where(Outside))
        {
            var tags = Source!.Read(path).ToList();
            if (add)
            {
                if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                {
                    tags.Add(tag);
                }
            }
            else
            {
                tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
            }
            Source.Write(path, tags);
        }
        lock (_gate)
        {
            foreach (var path in paths.Where(p => !Outside(p)))
            {
                var key = Key(path);
                if (add)
                {
                    if (!_tags.TryGetValue(key, out var tags))
                    {
                        _tags[key] = tags = [];
                    }
                    if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    {
                        tags.Add(tag);
                    }
                }
                else if (_tags.TryGetValue(key, out var tags))
                {
                    tags.RemoveAll(t => string.Equals(t, tag, StringComparison.OrdinalIgnoreCase));
                    if (tags.Count == 0)
                    {
                        _tags.Remove(key);
                    }
                }
            }
        }
        Save();
        return add;
    }

    /// <summary>Removes every tag of <paramref name="paths"/>.</summary>
    public void Clear(IEnumerable<VfsPath> paths)
    {
        lock (_gate)
        {
            foreach (var path in paths)
            {
                if (Outside(path))
                {
                    Source!.Write(path, []);
                }
                _tags.Remove(Key(path));
            }
        }
        Save();
    }

    /// <summary>
    /// A copy of one file or folder was written (before a move deletes its source): the tags the <see cref="Source"/>
    /// keeps in the file go to the copy, which a copy of the contents does not carry; to tags.json when the copy is
    /// somewhere the source does not handle (a server, an archive).
    /// </summary>
    public void FileCopied(VfsPath from, VfsPath to)
    {
        if (Source is not { } source || !source.Handles(from))
        {
            return;
        }
        if (source.Handles(to))
        {
            source.Copy(from, to);
            Interlocked.Increment(ref _version);
            return;
        }
        if (source.Read(from) is { Count: > 0 } tags)
        {
            lock (_gate)
            {
                _tags[Key(to)] = [.. tags];
            }
            Save();
        }
    }

    /// <summary>A file or folder was moved or renamed: its tags (and those of everything inside a folder) go with it.</summary>
    public void Moved(VfsPath from, VfsPath to) => Carry(from, to, keep: false);

    /// <summary>A file or folder was copied: the copy (and everything inside) gets the same tags.</summary>
    public void Copied(VfsPath from, VfsPath to) => Carry(from, to, keep: true);

    private void Carry(VfsPath from, VfsPath to, bool keep)
    {
        var source = Key(from);
        var target = Key(to);
        var changed = false;
        var toSource = new List<(VfsPath Path, List<string> Tags)>();
        lock (_gate)
        {
            foreach (var (path, tags) in _tags.ToList())
            {
                string? moved = null;
                if (s_paths.Equals(path, source))
                {
                    moved = target;
                }
                else if (path.Length > source.Length && path.StartsWith(source, s_paths.Equals(StringComparer.Ordinal) ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)
                    && path[source.Length] is '/' or '\\')
                {
                    moved = target + path[source.Length..];
                }
                if (moved is null)
                {
                    continue;
                }
                if (!keep)
                {
                    _tags.Remove(path);
                }
                if (KeyPath(moved) is { } movedPath && Outside(movedPath))
                {
                    toSource.Add((movedPath, [.. tags])); // into the file itself (outside the lock)
                }
                else
                {
                    _tags[moved] = [.. tags];
                }
                changed = true;
            }
        }
        foreach (var (path, tags) in toSource)
        {
            var current = Source!.Read(path).ToList();
            current.AddRange(tags.Where(t => !current.Contains(t, StringComparer.OrdinalIgnoreCase)));
            Source.Write(path, current);
        }
        if (changed)
        {
            Save();
        }
    }

    /// <summary>
    /// A tag was renamed in the settings: the files keep it under its new name. The <see cref="Source"/>'s files are
    /// found by its search (Spotlight, which leaves out what it does not index) and among <paramref name="alsoLookAt"/>
    /// (the files the panels show).
    /// </summary>
    public void RenameTag(string oldName, string newName, IEnumerable<VfsPath>? alsoLookAt = null)
    {
        if (Source is { } source)
        {
            var candidates = source.PathsWith(oldName).Concat((alsoLookAt ?? []).Where(source.Handles)).DistinctBy(p => p.ToString(), s_paths);
            foreach (var path in candidates.Where(p => source.Read(p).Contains(oldName, StringComparer.OrdinalIgnoreCase)))
            {
                source.Write(path, [.. source.Read(path).Select(t => string.Equals(t, oldName, StringComparison.OrdinalIgnoreCase) ? newName : t)]);
            }
        }
        lock (_gate)
        {
            foreach (var tags in _tags.Values)
            {
                for (var i = 0; i < tags.Count; i++)
                {
                    if (string.Equals(tags[i], oldName, StringComparison.OrdinalIgnoreCase))
                    {
                        tags[i] = newName;
                    }
                }
            }
        }
        Save();
    }

    /// <summary>The paths that have <paramref name="tag"/> (for a search by tag).</summary>
    public IReadOnlyList<string> PathsWith(string tag)
    {
        List<string> paths;
        lock (_gate)
        {
            paths = [.. _tags.Where(t => t.Value.Contains(tag, StringComparer.OrdinalIgnoreCase)).Select(t => t.Key)];
        }
        if (Source is { } source)
        {
            paths.AddRange(source.PathsWith(tag).Select(p => p.ToString()).Where(p => !paths.Contains(p, s_paths)));
        }
        return paths;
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
                    System.IO.File.WriteAllText(temp, JsonSerializer.Serialize(_tags, s_json));
                    System.IO.File.Move(temp, file, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // kept in memory; written with the next change
                }
            }
        }
        Interlocked.Increment(ref _version);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>The "Tags" column of custom column sets: the tags of a file, separated by commas.</summary>
public sealed class TagColumns : IColumnProvider
{
    public string Id => "tags";

    public string DisplayName => "Tags";

    public IReadOnlyList<ColumnField> Fields { get; } = [new("tags.names", "Tags")];

    public bool Supports(VfsEntry entry) => TagStore.Current is { IsEmpty: false };

    public Task<IReadOnlyDictionary<string, object?>> GetValuesAsync(VfsEntry entry, IReadOnlyCollection<string> fieldIds, ProviderRegistry registry,
        CancellationToken cancellationToken)
    {
        var tags = TagStore.Current?.TagsOf(entry.Path) ?? [];
        return Task.FromResult<IReadOnlyDictionary<string, object?>>(new Dictionary<string, object?> { ["tags.names"] = tags.Count == 0 ? null : string.Join(", ", tags) });
    }
}
