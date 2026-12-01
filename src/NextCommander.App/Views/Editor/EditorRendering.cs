using Avalonia;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Rendering;
using NextCommander.Core.Compare;

namespace NextCommander.App.Views.Editor;

/// <summary>Folds of { } blocks spanning lines; strings and comments are skipped so their braces do not count.</summary>
public static class BraceFolding
{
    public static IEnumerable<NewFolding> Find(TextDocument document)
    {
        var text = document.Text;
        var open = new Stack<int>();
        var folds = new List<NewFolding>();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '"' or '\'' or '`')
            {
                i = SkipString(text, i, c);
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                var end = text.IndexOf('\n', i);
                i = end < 0 ? text.Length : end;
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end > 0 && document.GetLineByOffset(i).LineNumber != document.GetLineByOffset(end).LineNumber)
                {
                    folds.Add(new NewFolding(i, end + 2) { Name = "/* ... */" });
                }
                i = end < 0 ? text.Length : end + 1;
                continue;
            }
            if (c is '{' or '[')
            {
                open.Push(i);
            }
            else if (c is '}' or ']' && open.Count > 0)
            {
                var start = open.Pop();
                if (document.GetLineByOffset(start).LineNumber != document.GetLineByOffset(i).LineNumber)
                {
                    folds.Add(new NewFolding(start, i + 1) { Name = text[start] == '{' ? "{...}" : "[...]" });
                }
            }
        }
        return folds.OrderBy(f => f.StartOffset);
    }

    /// <summary>The index of a string's closing quote (escapes skipped; a plain string ends at its line).</summary>
    private static int SkipString(string text, int start, char quote)
    {
        for (var i = start + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\')
            {
                i++;
            }
            else if (c == quote || (c == '\n' && quote != '`'))
            {
                return i;
            }
        }
        return text.Length;
    }
}

/// <summary>The bracket next to the caret and its partner, marked with a light box.</summary>
public sealed class BracketHighlighter : IBackgroundRenderer
{
    private const int MaxScan = 200_000;
    private static readonly IBrush s_fill = new SolidColorBrush(Color.FromArgb(0x50, 0x80, 0x80, 0x80));
    private readonly TextArea _area;

    public BracketHighlighter(TextArea area)
    {
        _area = area;
        area.Caret.PositionChanged += (_, _) => area.TextView.InvalidateLayer(Layer);
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (textView.Document is not { } document || Match(document, _area.Caret.Offset) is not var (a, b))
        {
            return;
        }
        var builder = new BackgroundGeometryBuilder { CornerRadius = 1, AlignToWholePixels = true };
        builder.AddSegment(textView, new TextSegment { StartOffset = a, Length = 1 });
        builder.AddSegment(textView, new TextSegment { StartOffset = b, Length = 1 });
        if (builder.CreateGeometry() is { } geometry)
        {
            drawingContext.DrawGeometry(s_fill, null, geometry);
        }
    }

    /// <summary>The offsets of the bracket just before (or else at) the caret and its partner; null when there is none.</summary>
    public static (int, int)? Match(TextDocument document, int caret)
    {
        foreach (var at in new[] { caret - 1, caret })
        {
            if (at < 0 || at >= document.TextLength)
            {
                continue;
            }
            var c = document.GetCharAt(at);
            var (partner, step) = c switch
            {
                '(' => (')', 1),
                '[' => (']', 1),
                '{' => ('}', 1),
                ')' => ('(', -1),
                ']' => ('[', -1),
                '}' => ('{', -1),
                _ => ('\0', 0),
            };
            if (step == 0)
            {
                continue;
            }
            var depth = 0;
            for (int i = at, scanned = 0; i >= 0 && i < document.TextLength && scanned < MaxScan; i += step, scanned++)
            {
                var x = document.GetCharAt(i);
                if (x == c)
                {
                    depth++;
                }
                else if (x == partner && --depth == 0)
                {
                    return (at, i);
                }
            }
            return null;
        }
        return null;
    }
}

/// <summary>
/// A narrow margin left of the text: lines added (green) or changed (orange) since the last save, and a red tick where
/// lines were deleted.
/// </summary>
public sealed class ChangeMargin : AbstractMargin
{
    private static readonly IBrush s_added = new SolidColorBrush(Color.FromRgb(0x2E, 0xA0, 0x43));
    private static readonly IBrush s_changed = new SolidColorBrush(Color.FromRgb(0xE0, 0x8A, 0x1E));
    private static readonly IBrush s_deleted = new SolidColorBrush(Color.FromRgb(0xD0, 0x3A, 0x3A));

    private LineChanges _changes = LineChanges.None;

    public LineChanges Changes
    {
        get => _changes;
        set
        {
            _changes = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) => new(5, 0);

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null)
        {
            oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        }
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null)
        {
            newTextView.VisualLinesChanged += OnVisualLinesChanged;
        }
        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (TextView is not { VisualLinesValid: true } view || _changes.Count == 0)
        {
            return;
        }
        foreach (var line in view.VisualLines)
        {
            var number = line.FirstDocumentLine.LineNumber;
            if (_changes.Of(number) is not { } change)
            {
                continue;
            }
            var top = line.VisualTop - view.VerticalOffset;
            var rect = change == LineChange.DeletedAbove
                ? new Rect(0, top - 1.5, 5, 3)
                : new Rect(1, top, 3, line.Height);
            context.FillRectangle(change switch
            {
                LineChange.Added => s_added,
                LineChange.Changed => s_changed,
                _ => s_deleted,
            }, rect);
        }
    }
}
