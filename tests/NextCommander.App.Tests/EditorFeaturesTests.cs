using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.ViewModels;
using NextCommander.App.Views.Editor;
using NextCommander.Core.Ai;
using NextCommander.Core.Compare;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The richer F4 editor (user's request, 1 December 2026): line and text commands, view options kept, save as, read only, backups, change markers, content tools, AI.</summary>
public sealed class EditorFeaturesTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly List<string> _messages = [];

    public void Dispose() => _fx.Dispose();

    private static VfsEntry Entry(string path) =>
        new LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(path), CancellationToken.None).GetAwaiter().GetResult()!;

    private async Task<EditorWindow> OpenAsync(MainWindowViewModel vm, string path, string text)
    {
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var editor = _fx.Track(new EditorWindow(Entry(path), vm.Tools));
        editor.ShowMessage = m =>
        {
            _messages.Add(m);
            return Task.CompletedTask;
        };
        editor.AskSaveOnClose = () => Task.FromResult(SaveChoice.Discard);
        editor.Show();
        await WaitUntilAsync(() => editor.Loading is { IsCompleted: true });
        await SettleAsync(3);
        return editor;
    }

    private static void SelectLines(EditorWindow editor, int first, int last)
    {
        var doc = editor.Editor.Document;
        var start = doc.GetLineByNumber(first).Offset;
        editor.Editor.Select(start, doc.GetLineByNumber(last).EndOffset - start);
    }

    [AvaloniaFact]
    public async Task Line_commands_change_the_lines_and_undo_in_one_step()
    {
        var (_, vm) = await _fx.OpenAsync();
        var editor = await OpenAsync(vm, _fx.L("lines.cs"), "c10\r\nc2\r\nc1\r\nc2");
        Assert.Equal("\r\n", editor.NewLine);

        editor.TransformLines(l => LineOperations.Sort(l)); // nothing selected: every line
        Assert.Equal("c1\r\nc2\r\nc2\r\nc10", editor.Editor.Text);
        editor.Editor.Undo();
        Assert.Equal("c10\r\nc2\r\nc1\r\nc2", editor.Editor.Text);

        SelectLines(editor, 2, 4);
        editor.TransformLines(l => LineOperations.Unique(l));
        Assert.Equal("c10\r\nc2\r\nc1", editor.Editor.Text);

        editor.GoToLine(1);
        Press(editor, Key.D, RawInputModifiers.Control); // duplicate
        Assert.Equal("c10\r\nc10\r\nc2\r\nc1", editor.Editor.Text);
        editor.GoToLine(4);
        Press(editor, Key.Up, RawInputModifiers.Alt); // move up
        Assert.Equal("c10\r\nc10\r\nc1\r\nc2", editor.Editor.Text);
        Assert.Equal(3, editor.Editor.TextArea.Caret.Line);
        editor.DeleteLines();
        Assert.Equal("c10\r\nc10\r\nc2", editor.Editor.Text);

        SelectLines(editor, 1, 2);
        editor.ToggleComment();
        Assert.Equal("// c10\r\n// c10\r\nc2", editor.Editor.Text);
        editor.ToggleComment();
        Assert.Equal("c10\r\nc10\r\nc2", editor.Editor.Text);

        vm.Settings.EditorUseSpaces = true;
        vm.Settings.EditorTabSize = 2;
        editor.GoToLine(3);
        editor.IndentLines(outdent: false);
        Assert.Equal("c10\r\nc10\r\n  c2", editor.Editor.Text);

        editor.Editor.Select(0, 3);
        editor.ChangeCase(TextCase.Upper);
        Assert.StartsWith("C10\r\n", editor.Editor.Text, StringComparison.Ordinal);
        Assert.True(editor.IsModified);
    }

    [AvaloniaFact]
    public async Task View_options_are_kept_for_the_next_files()
    {
        var (_, vm) = await _fx.OpenAsync();
        var path = _fx.L("view.json");
        var editor = await OpenAsync(vm, path, "{\n  \"a\": [\n    1\n  ]\n}");
        Assert.True(editor.FoldingCount >= 2); // { } and [ ] over several lines
        editor.SetWordWrap(true);
        editor.SetShowWhitespace(true);
        editor.SetLineNumbers(false);
        editor.Zoom(2);
        var size = editor.Editor.FontSize;
        editor.SetFolding(false);
        Assert.Equal(0, editor.FoldingCount);

        var next = await OpenAsync(vm, _fx.L("next.txt"), "x");
        Assert.True(next.Editor.WordWrap);
        Assert.False(next.Editor.ShowLineNumbers);
        Assert.True(next.Editor.Options.ShowSpaces);
        Assert.Equal(size, next.Editor.FontSize);
        next.SetLanguage("C#");
        Assert.Equal("C#", next.Editor.SyntaxHighlighting?.Name);
        next.SetLanguage(null);
        Assert.Null(next.Editor.SyntaxHighlighting);
    }

    [AvaloniaFact]
    public async Task Save_as_read_only_and_backups()
    {
        var (_, vm) = await _fx.OpenAsync();
        var path = _fx.L("ro.txt");
        File.WriteAllText(path, "old");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var editor = _fx.Track(new EditorWindow(Entry(path), vm.Tools));
            editor.ShowMessage = m =>
            {
                _messages.Add(m);
                return Task.CompletedTask;
            };
            editor.AskSaveOnClose = () => Task.FromResult(SaveChoice.Discard);
            editor.Show();
            await WaitUntilAsync(() => editor.Loading is { IsCompleted: true });
            Assert.True(editor.Editor.IsReadOnly);
            editor.ToggleReadOnly(); // stays read only: said
            Assert.True(editor.Editor.IsReadOnly);
            Assert.Contains("read only", _messages.Last(), StringComparison.Ordinal);

            // Save asks for another name: a name in the same folder
            editor.Confirm = (_, _, _, _) => Task.FromResult(true);
            editor.AskText = (_, _, _) => Task.FromResult<string?>("copy.txt");
            editor.Editor.IsReadOnly = false;
            editor.Editor.Document.Text = "new";
            Assert.True(await editor.SaveAsync());
            Assert.Equal("new", File.ReadAllText(_fx.L("copy.txt")));
            Assert.Equal("old", File.ReadAllText(path));
            Assert.Equal("copy.txt", editor.Entry.Name);
            Assert.False(editor.Editor.IsReadOnly);

            // backups: the old contents as name.bak
            vm.Settings.EditorBackupOnSave = true;
            editor.Editor.Document.Text = "newer";
            Assert.True(await editor.SaveAsync());
            Assert.Equal("new", File.ReadAllText(_fx.L("copy.txt.bak")));
            Assert.Equal("newer", File.ReadAllText(_fx.L("copy.txt")));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [AvaloniaFact]
    public async Task A_large_file_is_offered_in_the_Lister()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.EditorLargeFileMB = 1;
        var path = _fx.L("big.log");
        File.WriteAllBytes(path, new byte[(1024 * 1024) + 10]);
        var editor = _fx.Track(new EditorWindow(Entry(path), vm.Tools));
        editor.Confirm = (_, _, _, _) => Task.FromResult(false); // Show in the Lister
        editor.Show();
        await WaitUntilAsync(() => editor.Loading is { IsCompleted: true });
        await SettleAsync(2);
        Assert.Equal("big.log", _fx.Dialogs.LastLister?.Files.Single().Name);
        Assert.False(editor.IsVisible);
    }

    [AvaloniaFact]
    public async Task Changes_are_marked_and_compared_with_the_saved_file()
    {
        var (_, vm) = await _fx.OpenAsync();
        var path = _fx.L("changes.txt");
        var editor = await OpenAsync(vm, path, "a\nb\nc\nd");
        Assert.Equal(0, editor.Changes.Count);
        var doc = editor.Editor.Document;
        doc.Replace(doc.GetLineByNumber(2).Offset, 1, "B");
        doc.Insert(doc.TextLength, "\ne");
        editor.RefreshChanges();
        Assert.Equal(LineChange.Changed, editor.Changes.Of(2));
        Assert.Equal(LineChange.Added, editor.Changes.Of(5));
        editor.GoToLine(1);
        editor.GoToChange(next: true);
        Assert.Equal(2, editor.Editor.TextArea.Caret.Line);
        editor.GoToChange(next: true);
        Assert.Equal(5, editor.Editor.TextArea.Caret.Line);

        editor.CompareWithSaved();
        await WaitUntilAsync(() => _fx.Dialogs.LastCompare is not null);
        var (left, right) = _fx.Dialogs.LastCompare!.Value;
        Assert.Equal(path, left.Path.Path);
        Assert.Equal("a\nB\nc\nd\ne", File.ReadAllText(right.Path.Path));

        Assert.True(await editor.SaveAsync());
        Assert.Equal(0, editor.Changes.Count); // saved: nothing marked
        // typing: the marks come after the pause, computed on a worker (memory audit, 4 December 2026)
        doc.Insert(0, "new first line\n");
        await WaitUntilAsync(() => editor.Changes.Of(1) == LineChange.Added, 5000);
    }

    [AvaloniaFact]
    public async Task The_editor_draws_folds_brackets_and_change_marks()
    {
        var (_, vm) = await _fx.OpenAsync();
        var editor = await OpenAsync(vm, _fx.L("Sample.cs"),
            "namespace Demo;\n\npublic sealed class Sample\n{\n    public int Add(int a, int b)\n    {\n        return a + b;\n    }\n\n    // a comment { not a fold }\n    public string Name => \"{x}\";\n}\n");
        Assert.True(editor.FoldingCount >= 2); // the class and the method, not the braces in the comment or the string
        var doc = editor.Editor.Document;
        doc.Replace(doc.GetLineByNumber(7).Offset + 15, 5, "a * b");
        doc.Insert(doc.GetLineByNumber(9).Offset, "    public int Twice(int a) => Add(a, a);\n");
        editor.RefreshChanges();
        Assert.Equal(LineChange.Changed, editor.Changes.Of(7));
        Assert.Equal(LineChange.Added, editor.Changes.Of(9));
        editor.Editor.CaretOffset = doc.GetLineByNumber(4).Offset + 1; // after the class's "{"
        Assert.Equal((doc.GetLineByNumber(4).Offset, doc.GetLineByNumber(13).Offset), BracketHighlighter.Match(doc, editor.Editor.CaretOffset));
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            editor.SetShowWhitespace(true);
            await SettleAsync(4);
            editor.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "editor-richer.png"));
        }
    }

    [AvaloniaFact]
    public async Task Content_tools_format_and_refuse_bad_text()
    {
        var (_, vm) = await _fx.OpenAsync();
        var editor = await OpenAsync(vm, _fx.L("data.json"), "{\"a\":[1,2]}");
        vm.Settings.EditorTabSize = 2;
        Assert.True(await editor.TransformAsync(t => TextTransforms.FormatJson(t, 2)));
        Assert.Equal("{\n  \"a\": [\n    1,\n    2\n  ]\n}", editor.Editor.Text.Replace("\r\n", "\n", StringComparison.Ordinal));
        editor.Editor.Document.Text = "{ broken";
        Assert.False(await editor.TransformAsync(TextTransforms.MinifyJson));
        Assert.Equal("{ broken", editor.Editor.Text);
        Assert.Contains("not valid JSON", _messages.Last(), StringComparison.Ordinal);

        editor.Editor.Document.Text = "iki kelime\nüç";
        var stats = editor.Statistics();
        Assert.Equal((2, 3), (stats.Lines, stats.Words));
    }

    [AvaloniaFact]
    public async Task The_AI_menu_follows_the_setting_and_a_rewrite_replaces_after_the_preview()
    {
        var (_, vm) = await _fx.OpenAsync();
        var editor = await OpenAsync(vm, _fx.L("note.txt"), "first line\nsecond line");
        var ai = editor.GetLogicalDescendants().OfType<MenuItem>().Single(m => Equals(m.Header, "_AI"));
        Assert.False(ai.IsVisible);
        vm.Settings.AiEnabled = true;
        editor.Activate();
        await SettleAsync(2);
        Assert.True(ai.IsVisible);

        var fake = new FakeAi("""{ "text": "FIRST LINE", "note": "Upper case." }""");
        vm.Ai.ClientOverride = () => fake;
        SelectLines(editor, 1, 1);
        string? previewed = null;
        editor.PreviewAiEdit = (before, after, note) =>
        {
            previewed = before + " -> " + after + " | " + note;
            return Task.FromResult(true);
        };
        Assert.True(await editor.EditWithAiAsync(EditorAiAction.Rewrite, "upper case"));
        Assert.StartsWith("first line -> FIRST LINE | Upper case.", previewed, StringComparison.Ordinal);
        Assert.Equal("FIRST LINE\nsecond line", editor.Editor.Text);
        Assert.Contains("upper case", fake.Asked.Single().System, StringComparison.Ordinal);
        Assert.Contains("The part the user selected", fake.Asked.Single().User, StringComparison.Ordinal);
        editor.Editor.Undo();
        Assert.Equal("first line\nsecond line", editor.Editor.Text);

        // cancelled in the preview: nothing changes
        editor.PreviewAiEdit = (_, _, _) => Task.FromResult(false);
        Assert.False(await editor.EditWithAiAsync(EditorAiAction.Fix, null));
        Assert.Equal("first line\nsecond line", editor.Editor.Text);

        vm.Ai.ClientOverride = () => new FakeAi("Two lines of notes.");
        editor.Editor.TextArea.ClearSelection();
        await editor.ExplainAsync();
        Assert.Equal("Two lines of notes.", _fx.Dialogs.AiAnswers.Last().Text);
    }

    /// <summary>Answers every question with one text and keeps the questions.</summary>
    private sealed class FakeAi(string reply) : IAiClient
    {
        public List<AiRequest> Asked { get; } = [];

        public string Description => "Fake AI";

        public Task<AiAnswer> AskAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Asked.Add(request);
            return Task.FromResult(new AiAnswer(reply, "Fake model", 100, 20, 0.001m));
        }

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["fake"]);
    }
}
