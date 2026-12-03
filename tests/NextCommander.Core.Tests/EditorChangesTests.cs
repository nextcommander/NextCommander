using NextCommander.Core.Ai;
using NextCommander.Core.Compare;

namespace NextCommander.Core.Tests;

/// <summary>The F4 editor's change markers against the saved text and its AI requests.</summary>
public sealed class EditorChangesTests
{
    [Fact]
    public void Added_changed_and_deleted_lines_are_marked_on_the_edited_text()
    {
        string[] saved = ["a", "b", "c", "d", "e"];
        string[] current = ["a", "B", "c", "new", "e"];
        var changes = LineChanges.Of(saved, current);
        Assert.Equal(LineChange.Changed, changes.Of(2));
        Assert.Equal(LineChange.Changed, changes.Of(4));
        Assert.Null(changes.Of(1));
        Assert.Equal([2, 4], changes.Starts);

        var added = LineChanges.Of(saved, ["a", "b", "x", "y", "c", "d", "e"]);
        Assert.Equal(LineChange.Added, added.Of(3));
        Assert.Equal(LineChange.Added, added.Of(4));
        Assert.Equal(1, added.Count);

        var deleted = LineChanges.Of(saved, ["a", "d", "e"]);
        Assert.Equal(LineChange.DeletedAbove, deleted.Of(2));
        var atEnd = LineChanges.Of(saved, ["a", "b", "c"]);
        Assert.Equal(LineChange.DeletedAbove, atEnd.Of(3));

        Assert.Same(LineChanges.None, LineChanges.Of(saved, saved));
        Assert.Equal(4, changes.Next(2));
        Assert.Equal(2, changes.Next(4)); // round to the first
        Assert.Equal(4, changes.Previous(2)); // round to the last
        Assert.Null(LineChanges.None.Next(1));
    }

    [Fact]
    public void Editor_requests_carry_the_text_and_the_answer_is_read_with_the_files_line_ends()
    {
        var explain = AiTasks.ExplainText("a.cs", "C#", "int x = 1;", isSelection: true, "Turkish");
        Assert.Contains("The part the user selected", explain.User, StringComparison.Ordinal);
        Assert.Contains("int x = 1;", explain.User, StringComparison.Ordinal);
        Assert.Contains("Turkish", explain.System, StringComparison.Ordinal);
        Assert.Null(explain.Schema);

        var rewrite = AiTasks.EditText("notes.txt", "Plain text", new string('x', AiTasks.EditorTextChars + 50), false,
            EditorAiAction.Rewrite, "make it shorter", "English");
        Assert.Contains("make it shorter", rewrite.System, StringComparison.Ordinal);
        Assert.Contains("only the first", rewrite.User, StringComparison.Ordinal);
        Assert.NotNull(rewrite.Schema);
        Assert.Contains("into German", AiTasks.EditText("a", "b", "c", true, EditorAiAction.Translate, null, "German").System, StringComparison.Ordinal);

        var (text, note) = AiTasks.ReadEditedText("""{ "text": "one\ntwo\r\nthree", "note": " Shorter. " }""", "\r\n");
        Assert.Equal("one\r\ntwo\r\nthree", text);
        Assert.Equal("Shorter.", note);
        Assert.Throws<AiException>(() => AiTasks.ReadEditedText("""{ "text": "", "note": "" }""", "\n"));
    }
}
