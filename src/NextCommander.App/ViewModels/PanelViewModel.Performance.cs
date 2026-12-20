using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.Core.Tags;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>What a big folder must not do again on every rebuild (a sort, a filter, a mark, a group).</summary>
public sealed partial class PanelViewModel
{
    /// <summary>The tags of the listed entries, read once per listing (Finder's / KDE's tags are a system call per file).</summary>
    private Dictionary<VfsEntry, IReadOnlyList<string>>? _entryTags;

    /// <summary>What <see cref="_entryTags"/> was read for: the listing, the store and its version.</summary>
    private (List<VfsEntry> Entries, TagStore Store, int Version)? _entryTagsFor;

    /// <summary>
    /// <see cref="TagStore.TagsOf"/> of a listed entry, kept while the listing and the store's tags stay (a refresh lists
    /// new entries; a change the program makes raises <see cref="TagStore.Version"/>).
    /// </summary>
    private IReadOnlyList<string> TagsOfEntry(TagStore store, VfsEntry entry)
    {
        var version = store.Version;
        if (_entryTags is null || _entryTagsFor is not { } kept || !ReferenceEquals(kept.Entries, _entries)
            || !ReferenceEquals(kept.Store, store) || kept.Version != version)
        {
            _entryTags = new Dictionary<VfsEntry, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);
            _entryTagsFor = (_entries, store, version);
        }
        if (!_entryTags.TryGetValue(entry, out var tags))
        {
            tags = store.TagsOf(entry.Path);
            _entryTags[entry] = tags.Count == 0 ? [] : tags;
        }
        return tags;
    }

    /// <summary>The tags of an entry when this listing read them already, else null (nothing is read here).</summary>
    private IReadOnlyList<string>? CachedTagsOf(TagStore store, VfsEntry entry) =>
        _entryTags is not null && _entryTagsFor is { } kept && ReferenceEquals(kept.Entries, _entries) && ReferenceEquals(kept.Store, store)
        && kept.Version == store.Version && _entryTags.TryGetValue(entry, out var tags) ? tags : null;

    /// <summary>
    /// The tags the last background read found in the latest folders (name → tags, tagged entries only): a new listing
    /// colors its rows with them until the tags are read again, so a tagged row does not show its type's color for a
    /// moment (20 December 2026).
    /// </summary>
    private readonly Dictionary<VfsPath, Dictionary<string, IReadOnlyList<string>>> _lastTags = [];

    private readonly List<VfsPath> _lastTagOrder = [];

    private const int LastTagFolders = 8;

    /// <summary>What the last read found for an entry of the folder shown (none: no tags); null when it was never read.</summary>
    private IReadOnlyList<string>? LastTagsOf(VfsEntry entry) =>
        CurrentPath is { } folder && _lastTags.TryGetValue(folder, out var last)
            ? last.TryGetValue(entry.Name, out var tags) ? tags : []
            : null;

    /// <summary>Set by <see cref="BuildColorizer"/> when the tags live in the files and the rows were colored without them.</summary>
    private bool _tagColorsPending;

    private Dictionary<string, IBrush> _tagLabels = new(StringComparer.OrdinalIgnoreCase);

    private Func<VfsEntry, IBrush?> _tagTypeColorizer = _ => null;

    private CancellationTokenSource? _tagColorsCts;

    /// <summary>The running background read of the tags (tests wait for it).</summary>
    public Task TagColorsTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// The tags of the rows read in the background when they live in the files (Finder's, KDE's: a system call per file,
    /// 1.5 s for 100,000 files on the UI thread before, 20 December 2026), then each row's color set from them.
    /// </summary>
    private void StartTagColors(IReadOnlyList<FileItemViewModel> items)
    {
        _tagColorsCts?.Cancel();
        if (!_tagColorsPending || Tags is not { } store)
        {
            return;
        }
        _tagColorsPending = false;
        var rows = items.Where(i => i.Entry is not null && !i.IsParent && !i.IsGroupHeader).ToList();
        if (rows.Count == 0)
        {
            return;
        }
        var entries = _entries;
        var version = store.Version;
        var labels = _tagLabels;
        var byType = _tagTypeColorizer;
        var known = rows.Select(r => CachedTagsOf(store, r.Entry!)).ToList();
        var cts = new CancellationTokenSource();
        _tagColorsCts = cts;
        TagColorsTask = Task.Run(async () =>
        {
            var read = new IReadOnlyList<string>[rows.Count];
            for (var i = 0; i < rows.Count; i++)
            {
                if (cts.IsCancellationRequested)
                {
                    return;
                }
                read[i] = known[i] ?? store.TagsOf(rows[i].Entry!.Path);
            }
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (cts.IsCancellationRequested || !ReferenceEquals(entries, _entries) || store.Version != version)
                {
                    return;
                }
                if (_entryTags is null || _entryTagsFor is not { } kept || !ReferenceEquals(kept.Entries, entries)
                    || !ReferenceEquals(kept.Store, store) || kept.Version != version)
                {
                    _entryTags = new Dictionary<VfsEntry, IReadOnlyList<string>>(ReferenceEqualityComparer.Instance);
                    _entryTagsFor = (entries, store, version);
                }
                var last = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
                for (var i = 0; i < rows.Count; i++)
                {
                    var tags = read[i].Count == 0 ? [] : read[i];
                    _entryTags[rows[i].Entry!] = tags;
                    rows[i].RuleBrush = TagBrush(tags, labels) ?? byType(rows[i].Entry!);
                    if (tags.Count > 0)
                    {
                        last[rows[i].Entry!.Name] = tags;
                    }
                }
                if (CurrentPath is { } folder)
                {
                    _lastTagOrder.Remove(folder);
                    _lastTagOrder.Add(folder);
                    _lastTags[folder] = last;
                    while (_lastTagOrder.Count > LastTagFolders)
                    {
                        _lastTags.Remove(_lastTagOrder[0]);
                        _lastTagOrder.RemoveAt(0);
                    }
                }
            });
        });
    }
}
