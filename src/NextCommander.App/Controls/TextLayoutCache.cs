using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace NextCommander.App.Controls;

/// <summary>
/// The text layouts a control drew in its last frame, kept for the next one: a <see cref="FormattedText"/> made in
/// <c>Render</c> lays its text out again at every frame (the terminal, the compare margins, the hex view and the
/// treemap did that for every line or cell; memory audit, 4 December 2026). <see cref="NextFrame"/> at the start of a
/// frame disposes what the frame before did not use.
/// </summary>
internal sealed class TextLayoutCache : IDisposable
{
    private readonly record struct Key(string Text, Typeface Typeface, double Size, object Brush, double MaxWidth, bool Trim);

    private sealed class Slot(TextLayout layout)
    {
        public TextLayout Layout { get; } = layout;

        public bool Seen { get; set; }
    }

    private readonly Dictionary<Key, Slot> _slots = [];
    private readonly List<Key> _gone = [];

    /// <summary>
    /// A new frame begins: the layouts the last frame did not use are disposed (one call at the start of
    /// <c>Render</c>, whatever way it returns).
    /// </summary>
    public void NextFrame()
    {
        foreach (var (key, slot) in _slots)
        {
            if (!slot.Seen)
            {
                _gone.Add(key);
            }
            slot.Seen = false;
        }
        foreach (var key in _gone)
        {
            _slots[key].Layout.Dispose();
            _slots.Remove(key);
        }
        _gone.Clear();
    }

    /// <summary>One line of text (trimmed with an ellipsis at <paramref name="maxWidth"/> when <paramref name="trim"/>).</summary>
    public TextLayout Get(string text, Typeface typeface, double size, IBrush brush, double maxWidth = double.PositiveInfinity, bool trim = false)
    {
        // a solid brush by its color: the controls make a new brush of the same color for every frame
        var key = new Key(text, typeface, size, brush is ISolidColorBrush solid ? (solid.Color, solid.Opacity) : brush, maxWidth, trim);
        if (!_slots.TryGetValue(key, out var slot))
        {
            slot = new Slot(new TextLayout(text, typeface, size, brush, TextAlignment.Left, TextWrapping.NoWrap,
                trim ? TextTrimming.CharacterEllipsis : TextTrimming.None, null, FlowDirection.LeftToRight, maxWidth, double.PositiveInfinity,
                double.NaN, 0, 1, null, null));
            _slots[key] = slot;
        }
        slot.Seen = true;
        return slot.Layout;
    }

    public void Dispose()
    {
        foreach (var slot in _slots.Values)
        {
            slot.Layout.Dispose();
        }
        _slots.Clear();
    }
}
