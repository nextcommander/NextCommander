using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Controls;

/// <summary>
/// The items a list drawn by the program (brief, thumbnails) showed in its last frame: only they are watched for changes
/// (a folder of 20,000 entries no longer gets 20,000 handlers at every listing, and an item scrolled away no longer
/// redraws the view), and their text layouts are kept until the text, its look or its width changes. A
/// <see cref="TextLayout"/>, not a <see cref="FormattedText"/>: that one lays its lines out again at every draw, which
/// took 3.5 of the 4 ms a brief view of 39 names needed for a frame.
/// </summary>
internal sealed class RenderedItems(Action changed)
{
    private readonly record struct TextKey(string Text, IBrush Brush, Typeface Typeface, double Size, double Width, TextAlignment Alignment);

    private sealed class Entry
    {
        public bool Seen;

        public (TextKey Key, TextLayout Text)?[] Slots = new (TextKey Key, TextLayout Text)?[2];

        public void Dispose()
        {
            foreach (var slot in Slots)
            {
                slot?.Text.Dispose();
            }
        }
    }

    private readonly Dictionary<FileItemViewModel, Entry> _items = new(ReferenceEqualityComparer.Instance);

    private readonly List<FileItemViewModel> _gone = [];

    /// <summary>Starts a frame: what is not drawn until <see cref="EndFrame"/> stops being watched.</summary>
    public void BeginFrame()
    {
        foreach (var entry in _items.Values)
        {
            entry.Seen = false;
        }
    }

    public void EndFrame()
    {
        foreach (var (item, entry) in _items)
        {
            if (!entry.Seen)
            {
                _gone.Add(item);
            }
        }
        foreach (var item in _gone)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
            _items[item].Dispose();
            _items.Remove(item);
        }
        _gone.Clear();
    }

    /// <summary>Stops watching every item (another list, the view left the window).</summary>
    public void Clear()
    {
        foreach (var (item, entry) in _items)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
            entry.Dispose();
        }
        _items.Clear();
    }

    /// <summary>
    /// The layout of an item's text, made again only when something in it changed; <paramref name="second"/> picks the
    /// item's other text (a caption).
    /// </summary>
    public TextLayout Text(FileItemViewModel item, string text, Typeface typeface, double size, IBrush brush, double width,
        TextAlignment alignment = TextAlignment.Left, bool second = false) =>
        Text(item, second ? 1 : 0, text, typeface, size, brush, width, alignment);

    /// <summary>The layout in a numbered slot of the item: a column of the detail list has one each.</summary>
    public TextLayout Text(FileItemViewModel item, int slot, string text, Typeface typeface, double size, IBrush brush, double width,
        TextAlignment alignment = TextAlignment.Left)
    {
        var entry = Watch(item);
        var key = new TextKey(text, brush, typeface, size, width, alignment);
        if (slot >= entry.Slots.Length)
        {
            Array.Resize(ref entry.Slots, slot + 1);
        }
        var kept = entry.Slots[slot];
        if (kept is { } k && k.Key == key)
        {
            return k.Text;
        }
        kept?.Text.Dispose();
        var layout = new TextLayout(text, typeface, size, brush, alignment, TextWrapping.NoWrap, TextTrimming.CharacterEllipsis, null,
            FlowDirection.LeftToRight, width, double.PositiveInfinity, double.NaN, 0, 1, null, null);
        entry.Slots[slot] = (key, layout);
        return layout;
    }

    /// <summary>Whether the text last drawn in a slot of the item did not fit and was cut short with an ellipsis.</summary>
    public bool IsTrimmed(FileItemViewModel item, int slot) =>
        _items.TryGetValue(item, out var entry) && slot < entry.Slots.Length && entry.Slots[slot] is { } kept
            && kept.Text.TextLines.Any(l => l.HasCollapsed);

    /// <summary>Marks an item as drawn in this frame.</summary>
    public void Drawn(FileItemViewModel item) => Watch(item);

    internal int WatchedCount => _items.Count;

    private Entry Watch(FileItemViewModel item)
    {
        if (!_items.TryGetValue(item, out var entry))
        {
            entry = new Entry();
            _items.Add(item, entry);
            item.PropertyChanged += OnItemPropertyChanged;
        }
        entry.Seen = true;
        return entry;
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => changed();
}
