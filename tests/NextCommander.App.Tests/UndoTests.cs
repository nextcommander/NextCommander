using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.App.Tests;

/// <summary>Ctrl+Z (nc_Undo): the last file operations undone, the latest first.</summary>
public sealed class UndoTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Copy_move_rename_and_new_folder_are_undone_latest_first()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.BeginInlineRename = null; // the name is asked in the dialog
        await vm.Left.RefreshAsync();

        // nothing yet
        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("There is nothing to undo.", _fx.Dialogs.Messages);

        // F5: a.txt and the folder sub copied to the right
        foreach (var item in vm.Left.Items.Where(i => i.FullName is "a.txt" or "sub"))
        {
            item.IsMarked = true;
        }
        await vm.ExecuteAsync("nc_Copy");
        Assert.True(File.Exists(_fx.R("a.txt")));
        Assert.True(File.Exists(_fx.R("sub", "inner.txt")));

        // F6: b.log moved to the right
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "b.log");
        await vm.ExecuteAsync("nc_RenMov");
        Assert.True(File.Exists(_fx.R("b.log")));
        Assert.False(File.Exists(_fx.L("b.log")));

        // Shift+F6: file2.txt renamed
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "file2.txt");
        _fx.Dialogs.NextPrompt = "second.txt";
        await vm.ExecuteAsync("nc_RenameOnly");
        Assert.True(File.Exists(_fx.L("second.txt")));

        // F7: new folders, one inside another
        _fx.Dialogs.NextPrompt = "made/deeper";
        await vm.ExecuteAsync("nc_MkDir");
        Assert.True(Directory.Exists(_fx.L("made", "deeper")));
        Assert.Equal(4, vm.Undo.Count);

        // the undo history lists each step's files, the newest first
        var steps = vm.Undo.Steps;
        Assert.Equal(2, steps[0].Files.Count); // made, made/deeper
        Assert.Equal([_fx.L("second.txt")], steps[1].Files);
        Assert.Equal([_fx.R("b.log")], steps[2].Files);
        Assert.Contains(_fx.R("a.txt"), steps[3].Files);
        Assert.Contains(_fx.R("sub", "inner.txt"), steps[3].Files);
        Assert.All(steps, s => Assert.True(DateTime.Now - s.Time < TimeSpan.FromMinutes(5)));

        // undone one by one, the latest first, each after asking
        _fx.Dialogs.ConfirmAnswer = false;
        await vm.ExecuteAsync("nc_Undo");
        Assert.True(Directory.Exists(_fx.L("made"))); // not confirmed: nothing undone
        Assert.Equal(4, vm.Undo.Count);
        _fx.Dialogs.ConfirmAnswer = true;

        await vm.ExecuteAsync("nc_Undo");
        // the question says what will be done (user's request, 24 November 2026)
        var asked = _fx.Dialogs.ConfirmMessages[^1];
        Assert.Contains("This will be done:", asked, StringComparison.Ordinal);
        Assert.Contains("These folders are deleted if they are still empty:", asked, StringComparison.Ordinal);
        Assert.Contains(_fx.L("made", "deeper"), asked, StringComparison.Ordinal);
        Assert.EndsWith("Undo it?", asked, StringComparison.Ordinal);
        Assert.False(Directory.Exists(_fx.L("made")));

        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("“second.txt” is renamed back to “file2.txt”", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.True(File.Exists(_fx.L("file2.txt")));
        Assert.False(File.Exists(_fx.L("second.txt")));

        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains($"1 item goes back from {_fx.R()} to {_fx.L()}:", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.Contains("  • b.log", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.True(File.Exists(_fx.L("b.log")));
        Assert.False(File.Exists(_fx.R("b.log")));
        Assert.Equal("BB", File.ReadAllText(_fx.L("b.log")));

        await vm.ExecuteAsync("nc_Undo");
        Assert.Contains("copies in " + _fx.R(), _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.Contains("  • inner.txt", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.Contains("The folder the copy made is deleted if it is empty.", _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
        Assert.False(File.Exists(_fx.R("a.txt")));
        Assert.False(Directory.Exists(_fx.R("sub")));
        Assert.True(File.Exists(_fx.L("a.txt"))); // the originals stay
        Assert.True(File.Exists(_fx.L("sub", "inner.txt")));
        Assert.Equal(0, vm.Undo.Count);
        Assert.DoesNotContain(_fx.Dialogs.Messages, m => m.Contains(':', StringComparison.Ordinal)); // no problems
        vm.Dispose();
    }

    private static UndoStep Step(string title, List<string> ran, params string[] problems) =>
        new(title, _ =>
        {
            ran.Add(title);
            return Task.FromResult(new UndoResult(problems.Length == 0 ? 1 : 0, problems));
        });

    [Fact]
    public async Task Undo_to_here_undoes_the_newer_steps_and_the_chosen_one_newest_first()
    {
        var ran = new List<string>();
        var history = new UndoHistory();
        foreach (var title in new[] { "one", "two", "three", "four" })
        {
            history.Push(Step(title, ran));
        }
        Assert.Equal(["four", "three", "two", "one"], history.Steps.Select(s => s.Title));
        var two = history.Steps[2];

        var batch = await history.UndoThroughAsync(two);

        Assert.Equal(["four", "three", "two"], ran);
        Assert.Equal(["four", "three", "two"], batch.Undone.Select(s => s.Title));
        Assert.Null(batch.Failed);
        Assert.Equal(["one"], history.Steps.Select(s => s.Title));
    }

    [Fact]
    public async Task Undo_to_here_stops_at_the_first_step_that_fails()
    {
        var ran = new List<string>();
        var history = new UndoHistory();
        history.Push(Step("one", ran));
        history.Push(Step("two", ran));
        history.Push(Step("three", ran, "a.txt: in use"));
        history.Push(Step("four", ran));
        history.Push(new UndoStep("five", _ => throw new IOException("disk gone")));
        var one = history.Steps[^1];

        // an exception counts as a problem: it stops at once, the step taken off as Ctrl+Z takes it
        var first = await history.UndoThroughAsync(one);
        Assert.Empty(first.Undone);
        Assert.Equal("five", first.Failed!.Title);
        Assert.Equal(["disk gone"], first.Problems);
        Assert.Empty(ran);
        Assert.Equal(4, history.Count);

        var second = await history.UndoThroughAsync(one);
        Assert.Equal(["four", "three"], ran);
        Assert.Equal(["four"], second.Undone.Select(s => s.Title));
        Assert.Equal("three", second.Failed!.Title);
        Assert.Equal(["a.txt: in use"], second.Problems);
        Assert.Equal(["two", "one"], history.Steps.Select(s => s.Title)); // the older ones stay

        // a step no longer in the history: nothing happens
        var none = await history.UndoThroughAsync(new UndoStep("gone", _ => throw new InvalidOperationException()));
        Assert.Empty(none.Undone);
        Assert.Null(none.Failed);
        Assert.Equal(2, history.Count);
    }

    [AvaloniaFact]
    public async Task The_undo_history_command_undoes_to_the_chosen_step_and_tells_where_it_stopped()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_UndoHistory");
        Assert.Contains("There is nothing to undo.", _fx.Dialogs.Messages);
        Assert.Null(_fx.Dialogs.LastUndoHistory);

        var ran = new List<string>();
        vm.Undo.Push(Step("one", ran));
        vm.Undo.Push(Step("two", ran, "b.txt: not in the recycle bin any more."));
        vm.Undo.Push(Step("three", ran));
        vm.Undo.Push(Step("four", ran));

        // closed: nothing undone
        await vm.ExecuteAsync("nc_UndoHistory");
        Assert.Equal(["four", "three", "two", "one"], _fx.Dialogs.LastUndoHistory!.Steps.Select(s => s.Title));
        Assert.Empty(ran);
        Assert.Equal(4, vm.Undo.Count);

        // to "one": four and three undone, two fails and stops it, one stays
        _fx.Dialogs.UndoHistoryHandler = request => request.Steps[^1];
        var messages = _fx.Dialogs.Messages.Count;
        await vm.ExecuteAsync("nc_UndoHistory");
        Assert.Equal(["four", "three", "two"], ran);
        Assert.Equal(["one"], vm.Undo.Steps.Select(s => s.Title));
        var message = Assert.Single(_fx.Dialogs.Messages.Skip(messages));
        Assert.Contains("Undo stopped at: two", message);
        Assert.Contains("2 newer operations were undone before it.", message);
        Assert.Contains("b.txt: not in the recycle bin any more.", message);

        // to the last one: no message
        messages = _fx.Dialogs.Messages.Count;
        await vm.ExecuteAsync("nc_UndoHistory");
        Assert.Equal(["four", "three", "two", "one"], ran);
        Assert.Equal(0, vm.Undo.Count);
        Assert.Equal(messages, _fx.Dialogs.Messages.Count);
    }

    [AvaloniaFact]
    public async Task Undo_to_here_shows_its_progress_and_stops_after_the_step_underway()
    {
        var (_, vm) = await _fx.OpenAsync();
        var ran = new List<string>();
        var notices = new List<string>();
        vm.Undo.Push(Step("one", ran));
        vm.Undo.Push(Step("two", ran));
        vm.Undo.Push(new UndoStep("three", async _ =>
        {
            ran.Add("three");
            notices.Add(vm.Notice?.Text ?? "");
            Assert.Equal("nc_StopUndo", vm.Notice?.Command);
            await vm.ExecuteAsync("nc_StopUndo"); // the strip's Stop while this step runs: it still finishes
            return new UndoResult(1, []);
        }));
        vm.Undo.Push(Step("four", ran));

        _fx.Dialogs.UndoHistoryHandler = request => request.Steps[^1];
        await vm.ExecuteAsync("nc_UndoHistory");

        Assert.Equal(["four", "three"], ran);
        Assert.Equal(["Undoing 2 of 4: three"], notices);
        Assert.Equal(["two", "one"], vm.Undo.Steps.Select(s => s.Title)); // Ctrl+Z still has them
        Assert.Contains("2 of 4 operations were undone", vm.Notice?.Text);
        Assert.Null(vm.Notice?.Command);
    }

    [Fact]
    public async Task Undo_to_here_stopped_before_it_starts_undoes_nothing()
    {
        var ran = new List<string>();
        var history = new UndoHistory();
        history.Push(Step("one", ran));
        history.Push(Step("two", ran));
        var batch = await history.UndoThroughAsync(history.Steps[^1], cancellation: new CancellationToken(canceled: true));
        Assert.True(batch.Stopped);
        Assert.Empty(ran);
        Assert.Equal(2, history.Count);
    }
}

/// <summary>The undo of single operations, on files of its own (no window).</summary>
public sealed class FileUndoTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("nc-undo-").FullName;

    public FileUndoTests()
    {
        Directory.CreateDirectory(L("sub"));
        Directory.CreateDirectory(R());
        File.WriteAllText(L("a.txt"), "A");
        File.WriteAllText(L("file10.txt"), "10");
        File.WriteAllText(L("file2.txt"), "2");
        File.WriteAllText(L("sub", "inner.txt"), "I");
    }

    private string L(params string[] parts) => Path.Combine([_root, "left", .. parts]);

    private string R(params string[] parts) => Path.Combine([_root, "right", .. parts]);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_moved_folder_and_a_copy_over_a_file_are_undone_as_far_as_they_can_be()
    {
        var registry = new ProviderRegistry([new LocalFileSystemProvider()]);
        var left = VfsPath.Local(L());
        var right = VfsPath.Local(R());
        var local = registry.Resolve(left);

        // a folder moved whole (renamed) and back
        var sub = (await local.GetEntryAsync(left.Combine("sub"), CancellationToken.None))!;
        var move = new CopyMoveJob(registry, [sub], right, move: true);
        await move.RunAsync();
        Assert.True(File.Exists(R("sub", "inner.txt")));
        var undoMove = FileUndo.ForCopyMove(registry, move, null)!;
        Assert.StartsWith("Move of “sub” to ", undoMove.Title, StringComparison.Ordinal);
        Assert.Equal([$"1 item goes back from {R()} to {L()}:", "  • sub"], undoMove.Plan);
        var result = await undoMove.RunAsync(CancellationToken.None);
        Assert.Empty(result.Problems);
        Assert.True(File.Exists(L("sub", "inner.txt")));
        Assert.False(Directory.Exists(R("sub")));

        // a copy over an existing file: the new file stays (what it replaced is gone), with a problem said
        File.WriteAllText(R("a.txt"), "old");
        var a = (await local.GetEntryAsync(left.Combine("a.txt"), CancellationToken.None))!;
        var copy = new CopyMoveJob(registry, [a], right, move: false, new CopyOptions { ConflictPolicy = ConflictPolicy.Overwrite });
        await copy.RunAsync();
        Assert.Equal("A", File.ReadAllText(R("a.txt")));
        var undoCopy = FileUndo.ForCopyMove(registry, copy, null)!;
        Assert.Contains(undoCopy.Plan, line => line.Contains("cannot be brought back", StringComparison.Ordinal)); // said before, not only after
        result = await undoCopy.RunAsync(CancellationToken.None);
        Assert.Single(result.Problems);
        Assert.True(File.Exists(R("a.txt")));

        // a file renamed aside to make room gets its name back
        File.WriteAllText(R("file10.txt"), "in the way");
        var file10 = (await local.GetEntryAsync(left.Combine("file10.txt"), CancellationToken.None))!;
        var aside = new CopyMoveJob(registry, [file10], right, move: false, new CopyOptions { ConflictPolicy = ConflictPolicy.AutoRenameTarget });
        await aside.RunAsync();
        Assert.Equal("10", File.ReadAllText(R("file10.txt")));
        result = await FileUndo.ForCopyMove(registry, aside, null)!.RunAsync(CancellationToken.None);
        Assert.Empty(result.Problems);
        Assert.Equal("in the way", File.ReadAllText(R("file10.txt")));
        Assert.Single(Directory.GetFiles(R(), "file10*"));

        // undo after the file went away: said, not thrown
        var file2 = (await local.GetEntryAsync(left.Combine("file2.txt"), CancellationToken.None))!;
        var renamed = left.Combine("two.txt");
        await local.MoveAsync(file2.Path, renamed, overwrite: false, CancellationToken.None);
        File.Delete(renamed.Path);
        result = await FileUndo.ForRename(registry, file2.Path, renamed).RunAsync(CancellationToken.None);
        Assert.Single(result.Problems);
    }

    [Fact]
    public void The_history_keeps_the_latest_operations()
    {
        var history = new UndoHistory();
        Assert.Null(history.Next);
        history.Push(null); // nothing to undo: not kept
        Assert.Equal(0, history.Count);
        for (var i = 0; i < UndoHistory.Capacity + 5; i++)
        {
            history.Push(new UndoStep("step " + i, _ => Task.FromResult(new UndoResult(0, []))));
        }
        Assert.Equal(UndoHistory.Capacity, history.Count);
        Assert.Equal("step " + (UndoHistory.Capacity + 4), history.Pop()!.Title);
        Assert.Equal("step " + (UndoHistory.Capacity + 3), history.Next!.Title);
    }
}
