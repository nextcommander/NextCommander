using System.Globalization;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// Similar pictures put together (user's request, 20 December 2026): the bursts see only neighbors, so S orders the
/// gallery with every picture followed by the ones that look like it (<see cref="PictureBursts.GatherAlike"/>); the
/// groups, G and the strip then work on that order. S again puts the pictures back in the panel's order. While pictures
/// are still being measured the order is made again when they all are.
/// </summary>
public sealed partial class GalleryView
{
    // the order before grouping (null: not grouped)
    private List<VfsEntry>? _ownOrder;

    /// <summary>Whether similar pictures are put together.</summary>
    public bool GroupsAlike => _ownOrder is not null;

    /// <summary>The hash a picture takes part in groups with (null: not measured, unreadable or too flat to compare).</summary>
    private ulong? GroupHash(VfsEntry entry) =>
        _quality.TryGetValue(CacheKey(entry), out var q) && q.Fingerprint.IsReadable && q.Sharpness.IsJudged ? q.Fingerprint.Hash : null;

    /// <summary>S: similar pictures put together, or back in their own order.</summary>
    public void ToggleGroupAlike()
    {
        if (_ownOrder is not null)
        {
            RestoreOwnOrder();
            Note("The pictures are in their own order again.");
            return;
        }
        _ownOrder = [.. _items];
        GatherAlike();
        if (!_analysis.IsCompleted)
        {
            Note(string.Format(CultureInfo.CurrentCulture, "Still measuring the pictures: {0} of {1}. Similar ones are put together when all are measured.",
                _measured, _toMeasure));
            Working = GatherWhenMeasuredAsync();
        }
        else
        {
            NoteGroups();
        }
    }

    private async Task GatherWhenMeasuredAsync()
    {
        await _analysis.ConfigureAwait(true);
        if (_closed || _ownOrder is null)
        {
            return;
        }
        GatherAlike();
        NoteGroups();
    }

    private void GatherAlike()
    {
        var current = Current;
        var order = PictureBursts.GatherAlike([.. _items.Select(GroupHash)]);
        var gathered = order.Select(i => _items[i]).ToList();
        _items.Clear();
        _items.AddRange(gathered);
        Show(current is null ? 0 : Math.Max(0, _items.IndexOf(current)));
    }

    private void RestoreOwnOrder()
    {
        if (_ownOrder is not { } own)
        {
            return;
        }
        _ownOrder = null;
        var current = Current;
        var rank = new Dictionary<VfsEntry, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < own.Count; i++)
        {
            rank[own[i]] = i;
        }
        // items that came back meanwhile (an undo) go to the end, in the order they are in now
        var ordered = _items.Select((e, i) => (Entry: e, Rank: rank.TryGetValue(e, out var r) ? r : own.Count + i))
            .OrderBy(x => x.Rank).Select(x => x.Entry).ToList();
        _items.Clear();
        _items.AddRange(ordered);
        Show(current is null ? 0 : Math.Max(0, _items.IndexOf(current)));
    }

    private void NoteGroups()
    {
        RecomputeRuns();
        Note(_runs.Count == 0
            ? "There are no similar pictures here."
            : string.Format(CultureInfo.CurrentCulture, "{0} groups of similar pictures are put together ({1} pictures). S: back to their own order.",
                _runs.Count, _runs.Sum(r => r.Count)));
    }
}
