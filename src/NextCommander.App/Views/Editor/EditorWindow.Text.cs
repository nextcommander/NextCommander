using System.Globalization;
using AvaloniaEdit.Document;
using NextCommander.Core.Text;

namespace NextCommander.App.Views.Editor;

/// <summary>
/// The line and text commands (the logic in <see cref="LineOperations"/>). Line commands take the lines the selection
/// touches, or the caret's line; the Text menu's commands the selected lines, or the whole text when nothing is
/// selected. Each change is one undo step and leaves its lines selected.
/// </summary>
public sealed partial class EditorWindow
{
    private TextDocument Doc => Editor.Document;

    /// <summary>The first and last line (1-based) the selection touches (a selection ending at a line's start leaves that line out); the caret's line without one.</summary>
    private (int First, int Last) SelectedLineRange()
    {
        if (Editor.SelectionLength == 0)
        {
            var line = Editor.TextArea.Caret.Line;
            return (line, line);
        }
        var start = Doc.GetLineByOffset(Editor.SelectionStart).LineNumber;
        var endOffset = Editor.SelectionStart + Editor.SelectionLength;
        var endLine = Doc.GetLineByOffset(endOffset);
        var end = endLine.LineNumber;
        if (endLine.Offset == endOffset && end > start)
        {
            end--;
        }
        return (start, end);
    }

    private List<string> LinesOf(int first, int last) =>
        [.. Enumerable.Range(first, last - first + 1).Select(n => Doc.GetText(Doc.GetLineByNumber(n)))];

    /// <summary>The line break the document uses after <paramref name="line"/> (the file's own when it has none).</summary>
    private string DelimiterAt(int line)
    {
        var l = Doc.GetLineByNumber(line);
        return l.DelimiterLength > 0 ? Doc.GetText(l.EndOffset, l.DelimiterLength) : _newLine;
    }

    /// <summary>Lines <paramref name="first"/>..<paramref name="last"/> replaced by <paramref name="lines"/> (one undo step), then selected.</summary>
    private void ReplaceLines(int first, int last, IReadOnlyList<string> lines)
    {
        var start = Doc.GetLineByNumber(first).Offset;
        var end = Doc.GetLineByNumber(last).EndOffset;
        var text = string.Join(DelimiterAt(first), lines);
        if (Doc.GetText(start, end - start) == text)
        {
            return;
        }
        Doc.Replace(start, end - start, text);
        Editor.Select(start, text.Length);
    }

    private bool CanEdit()
    {
        if (Editor.IsReadOnly || Editor.Document is null)
        {
            return false;
        }
        return true;
    }

    /// <summary>A Text menu command on the selected lines, or on every line when nothing is selected.</summary>
    public void TransformLines(Func<IReadOnlyList<string>, IReadOnlyList<string>> transform)
    {
        if (!CanEdit())
        {
            return;
        }
        var (first, last) = Editor.SelectionLength == 0 ? (1, Doc.LineCount) : SelectedLineRange();
        ReplaceLines(first, last, transform(LinesOf(first, last)));
    }

    /// <summary>The letter case of the selection, or of the whole text when nothing is selected.</summary>
    public void ChangeCase(TextCase textCase)
    {
        if (!CanEdit())
        {
            return;
        }
        var (start, length) = Editor.SelectionLength > 0 ? (Editor.SelectionStart, Editor.SelectionLength) : (0, Doc.TextLength);
        var changed = LineOperations.ChangeCase(Doc.GetText(start, length), textCase);
        Doc.Replace(start, length, changed);
        Editor.Select(start, changed.Length);
    }

    public void DuplicateLines()
    {
        if (!CanEdit())
        {
            return;
        }
        var (first, last) = SelectedLineRange();
        var lines = LinesOf(first, last);
        var lastLine = Doc.GetLineByNumber(last);
        var delimiter = DelimiterAt(first);
        var copy = delimiter + string.Join(delimiter, lines);
        Doc.Insert(lastLine.EndOffset, copy);
        Editor.Select(lastLine.EndOffset + delimiter.Length, copy.Length - delimiter.Length);
    }

    public void DeleteLines()
    {
        if (!CanEdit())
        {
            return;
        }
        var (first, last) = SelectedLineRange();
        var start = Doc.GetLineByNumber(first);
        var end = Doc.GetLineByNumber(last);
        var from = start.Offset;
        var to = end.EndOffset + end.DelimiterLength;
        if (end.DelimiterLength == 0 && first > 1)
        {
            // the last line: take the break before it instead
            var above = Doc.GetLineByNumber(first - 1);
            from = above.EndOffset;
        }
        Doc.Remove(from, to - from);
        Editor.TextArea.ClearSelection();
    }

    /// <summary>The selected lines one line up (-1) or down (1), the selection moving with them.</summary>
    public void MoveLines(int direction)
    {
        if (!CanEdit())
        {
            return;
        }
        var (first, last) = SelectedLineRange();
        if ((direction < 0 && first == 1) || (direction > 0 && last == Doc.LineCount))
        {
            return;
        }
        var block = LinesOf(first, last);
        int from, to;
        List<string> lines;
        if (direction < 0)
        {
            (from, to) = (first - 1, last);
            lines = [.. block, LinesOf(first - 1, first - 1)[0]];
        }
        else
        {
            (from, to) = (first, last + 1);
            lines = [LinesOf(last + 1, last + 1)[0], .. block];
        }
        var start = Doc.GetLineByNumber(from).Offset;
        var end = Doc.GetLineByNumber(to).EndOffset;
        var delimiter = DelimiterAt(from);
        Doc.Replace(start, end - start, string.Join(delimiter, lines));
        var newFirst = first + direction;
        var selectStart = Doc.GetLineByNumber(newFirst).Offset;
        var selectEnd = Doc.GetLineByNumber(newFirst + block.Count - 1).EndOffset;
        Editor.Select(selectStart, selectEnd - selectStart);
    }

    /// <summary>Comments the selected lines out, or back in, the way the file's language writes comments.</summary>
    public void ToggleComment()
    {
        if (!CanEdit())
        {
            return;
        }
        if (CommentSyntax.For(_entry.Extension) is not { } syntax)
        {
            _ = ShowMessage("This kind of file has no comments the editor knows.");
            return;
        }
        var (first, last) = SelectedLineRange();
        ReplaceLines(first, last, LineOperations.ToggleComment(LinesOf(first, last), syntax));
    }

    public void IndentLines(bool outdent)
    {
        if (!CanEdit())
        {
            return;
        }
        var (first, last) = SelectedLineRange();
        var lines = LinesOf(first, last);
        var tabSize = _context.Settings.GetEditorTabSize();
        ReplaceLines(first, last, outdent ? LineOperations.Outdent(lines, tabSize) : LineOperations.Indent(lines, _context.Settings.EditorUseSpaces, tabSize));
    }

    /// <summary>Today's date and the time in the program's culture, in place of the selection.</summary>
    public void InsertDateTime()
    {
        if (!CanEdit())
        {
            return;
        }
        var text = DateTime.Now.ToString("g", CultureInfo.CurrentCulture);
        var at = Editor.SelectionLength > 0 ? Editor.SelectionStart : Editor.CaretOffset;
        Doc.Replace(at, Editor.SelectionLength, text);
        Editor.TextArea.ClearSelection();
        Editor.CaretOffset = at + text.Length;
    }
}
