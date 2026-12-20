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
}
