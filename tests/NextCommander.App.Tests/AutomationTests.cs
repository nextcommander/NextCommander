using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using NextCommander.Core.Config;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Macro recording and JavaScript scripts (Commands menu; user's request, 24 November 2026).</summary>
public sealed class AutomationTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task A_recorded_macro_becomes_a_user_command()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_RecordMacro");
        Assert.True(vm.IsRecordingMacro);
        w.UpdateTitle();
        Assert.StartsWith("●", w.Title, StringComparison.Ordinal);
        await vm.ExecuteAsync("nc_SrcByExt");
        await vm.ExecuteAsync("nc_PanelsSplitPercent 40");
        _fx.Dialogs.NextPrompt = "Sorted view";
        await vm.ExecuteAsync("nc_RecordMacro"); // stop: a name with a space is refused, the next prompt is empty
        Assert.False(vm.IsRecordingMacro);
        Assert.Empty(vm.Settings.UserCommands); // the second prompt was cancelled

        await vm.ExecuteAsync("nc_RecordMacro");
        await vm.ExecuteAsync("nc_SrcByExt");
        await vm.ExecuteAsync("nc_PanelsSplitPercent 40");
        _fx.Dialogs.NextPrompt = "SortedView";
        await vm.ExecuteAsync("nc_RecordMacro");
        var macro = vm.Settings.UserCommands["uc_SortedView"];
        Assert.Equal("nc_SrcByExt, nc_PanelsSplitPercent 40", macro.Command);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("uc_SortedView", StringComparison.Ordinal));

        // the macro runs; a macro run while recording is one step, not its commands
        vm.Left.SetSort(Core.Config.SortColumn.Name);
        await vm.ExecuteAsync("nc_RecordMacro");
        await vm.ExecuteAsync("uc_SortedView");
        Assert.Equal(Core.Config.SortColumn.Extension, vm.Left.SortColumn);
        Assert.Equal(["uc_SortedView"], vm.RecordedMacro);
        _fx.Dialogs.NextPrompt = null;
        await vm.ExecuteAsync("nc_RecordMacro");

        await vm.ExecuteAsync("nc_RecordMacro");
        await vm.ExecuteAsync("nc_RecordMacro"); // nothing recorded
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("nothing to save", StringComparison.Ordinal));
        Assert.Null(ViewModels.MainWindowViewModel.MacroNameProblem("uc_Fine-1"));
        Assert.NotNull(ViewModels.MainWindowViewModel.MacroNameProblem("not fine"));
    }

    [AvaloniaFact]
    public async Task Everything_done_while_recording_is_replayed_with_the_dialogs_answers()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_RecordMacro");

        // done directly in the panel, not through commands: into a folder, the cursor, a mark
        await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(_fx.L("sub")));
        var inner = vm.Left.Items.First(i => i.Entry?.Name == "inner.txt");
        vm.Left.CursorItem = inner;
        vm.Left.ToggleMark(inner);
        await vm.ExecuteAsync("nc_Copy"); // the dialog answers: the other panel's folder
        await WaitUntilAsync(() => File.Exists(_fx.R("inner.txt")));
        await vm.Left.GoUpAsync(); // Backspace
        vm.ActivateSide(vm.RightSide); // Tab
        _fx.Dialogs.NextPrompt = "made, with a comma";
        await vm.ExecuteAsync("nc_MkDir");
        Assert.True(Directory.Exists(_fx.R("made, with a comma")));
        _fx.Dialogs.NextPrompt = "Session";
        await vm.ExecuteAsync("nc_RecordMacro");

        var macro = vm.Settings.UserCommands["uc_Session"];
        var steps = macro.Steps!;
        Assert.Equal("nc_CdTree sub", steps[0]);
        Assert.Contains("nc_MarkNames inner.txt", steps);
        Assert.Contains("nc_FocusName inner.txt", steps);
        // the suggested target taken as it was: "auto" (another file copied by the macro keeps its own name)
        Assert.StartsWith("nc_Copy auto=1", steps.Single(s => s.StartsWith("nc_Copy", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("policy=Overwrite", steps.Single(s => s.StartsWith("nc_Copy", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("nc_GoToParent", steps);
        Assert.Contains("nc_FocusSide right", steps);
        Assert.Equal("nc_MkDir made, with a comma", steps.Single(s => s.StartsWith("nc_MkDir", StringComparison.Ordinal)));
        Assert.True(steps.IndexOf("nc_GoToParent") < steps.IndexOf("nc_FocusSide right"));

        // back to the start, then the macro: the same work, no dialog asked
        File.Delete(_fx.R("inner.txt"));
        Directory.Delete(_fx.R("made, with a comma"));
        await vm.Right.RefreshAsync();
        vm.ActivateSide(vm.LeftSide);
        vm.Left.MarkAll(false);
        var dialogs = _fx.Dialogs.CopyDialogsShown;
        await vm.ExecuteAsync("uc_Session");
        await WaitUntilAsync(() => File.Exists(_fx.R("inner.txt")) && Directory.Exists(_fx.R("made, with a comma")));
        Assert.Equal(dialogs, _fx.Dialogs.CopyDialogsShown);
        Assert.Same(vm.RightSide, vm.ActiveSide);
        Assert.Equal(_fx.L(), vm.Left.CurrentPath?.Path);

        // started in another folder, the relative steps work from there
        Assert.Equal("nc_CdTree sub", ViewModels.MainWindowViewModel.FolderStep(Core.Vfs.VfsPath.Local(_fx.L()), Core.Vfs.VfsPath.Local(_fx.L("sub"))));
        Assert.Equal("nc_CdTree " + _fx.R(), ViewModels.MainWindowViewModel.FolderStep(Core.Vfs.VfsPath.Local(_fx.L("sub")), Core.Vfs.VfsPath.Local(_fx.R())));
    }

    [AvaloniaFact]
    public async Task A_session_typed_on_the_keyboard_is_replayed_in_another_folder()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_RecordMacro");

        // keys as typed: ↓ Enter into sub, ↓ Ins marks inner.txt, F5 copies it, Backspace goes back
        Press(w, Key.Down);
        Assert.Equal("sub", vm.Left.CursorItem?.FullName);
        Press(w, Key.Enter);
        await WaitUntilAsync(() => vm.Left.CurrentPath?.Path == _fx.L("sub"));
        Press(w, Key.Down);
        Assert.Equal("inner.txt", vm.Left.CursorItem?.FullName);
        Press(w, Key.Insert);
        Assert.True(vm.Left.Items.Single(i => i.FullName == "inner.txt").IsMarked);
        Press(w, Key.F5);
        await WaitUntilAsync(() => File.Exists(_fx.R("inner.txt")));
        Press(w, Key.Back);
        await WaitUntilAsync(() => vm.Left.CurrentPath?.Path == _fx.L());
        // F7: a new folder; Tab: the right panel; ↓ Shift+F6: the copied file renamed in the list
        _fx.Dialogs.NextPrompt = "made";
        Press(w, Key.F7);
        await WaitUntilAsync(() => Directory.Exists(_fx.L("made")));
        Press(w, Key.Tab);
        Assert.Same(vm.RightSide, vm.ActiveSide);
        await vm.Right.RefreshAsync();
        vm.Right.CursorItem = vm.Right.Items.First(i => i.FullName == "inner.txt");
        // the list draws its new rows first: the name is edited in its cell (without a drawn row, Shift+F6 asks in a dialog)
        await WaitUntilAsync(() => w.RightPanel.GetVisualDescendants().OfType<Controls.DetailListControl>().First(l => l.IsEffectivelyVisible).NameRect(vm.Right.CursorItem!) is not null);
        await SettleAsync(2);
        Press(w, Key.F6, RawInputModifiers.Shift);
        await WaitUntilAsync(() => w.RightPanel.IsRenaming && w.RightPanel.RenameBox is not null);
        Assert.True(w.RightPanel.IsRenaming, $"Shift+F6 did not open the name for editing (cursor {vm.Right.CursorItem?.FullName})");
        w.RightPanel.RenameBox!.Text = "renamed.txt";
        Press(w, Key.Enter);
        await WaitUntilAsync(() => File.Exists(_fx.R("renamed.txt")));
        _fx.Dialogs.NextPrompt = "Session";
        await vm.ExecuteAsync("nc_RecordMacro");
        var steps = vm.Settings.UserCommands["uc_Session"].Steps!;
        Assert.Equal(["nc_CdTree sub", "nc_MarkNames inner.txt", "nc_FocusName inner.txt", "nc_Copy auto=1 policy=Overwrite verify=0 queue=0",
            "nc_GoToParent", "nc_MkDir made", "nc_FocusSide right", "nc_FocusName inner.txt", "nc_RenameOnly renamed.txt"], steps);
        Assert.DoesNotContain(steps, s => s.Contains(_fx.Root, StringComparison.OrdinalIgnoreCase)); // nothing tied to these folders

        // another pair of folders: the same work happens there
        var start = Path.Combine(_fx.Root, "elsewhere");
        var target = Path.Combine(_fx.Root, "target");
        Directory.CreateDirectory(Path.Combine(start, "sub"));
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(start, "sub", "inner.txt"), "other");
        await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(start));
        await vm.Right.NavigateAsync(Core.Vfs.VfsPath.Local(target));
        vm.ActivateSide(vm.LeftSide);
        var dialogs = _fx.Dialogs.CopyDialogsShown;
        await vm.ExecuteAsync("uc_Session");
        await WaitUntilAsync(() => File.Exists(Path.Combine(target, "renamed.txt")));
        Assert.True(File.Exists(Path.Combine(target, "renamed.txt")), "the steps: " + string.Join(" | ", steps));
        Assert.Equal("other", File.ReadAllText(Path.Combine(target, "renamed.txt")));
        Assert.False(File.Exists(Path.Combine(target, "inner.txt")));
        Assert.True(Directory.Exists(Path.Combine(start, "made")));
        Assert.Equal(dialogs, _fx.Dialogs.CopyDialogsShown); // no dialog asked
        Assert.Equal("I", File.ReadAllText(_fx.R("renamed.txt"))); // the first folders left as they were
        Assert.Equal(start, vm.Left.CurrentPath?.Path);
    }

    [AvaloniaFact]
    public async Task A_script_uses_the_panels_the_dialogs_and_the_files()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.ExecuteAsync("nc_RunScript");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("no script yet", StringComparison.Ordinal));

        Directory.CreateDirectory(vm.ScriptsFolder);
        File.WriteAllText(Path.Combine(vm.ScriptsFolder, "report.js"), """
            var p = nc.panel();
            var name = nc.prompt("Name of the report:", "report.txt");
            if (name !== null && nc.confirm("Write " + p.files.length + " names?")) {
              nc.writeText(nc.otherPanel().path + "/" + name, nc.args + ":" + p.files.join(","));
              nc.run("nc_RereadSource");
              nc.message("done " + nc.exists(nc.otherPanel().path + "/" + name));
            }
            nc.log("ran");
            """);
        _fx.Dialogs.NextPrompt = "out.txt";
        vm.ActivateSide(vm.LeftSide);
        await vm.ExecuteAsync("nc_RunScript report hello");
        var written = File.ReadAllText(_fx.R("out.txt"));
        Assert.StartsWith("hello:", written, StringComparison.Ordinal);
        Assert.Contains("a.txt", written, StringComparison.Ordinal);
        Assert.Contains("done true", _fx.Dialogs.Messages);
        Assert.Contains("ran", File.ReadAllText(Path.Combine(_fx.Root, "settings", "logs", "scripts.log")), StringComparison.Ordinal);

        File.WriteAllText(Path.Combine(vm.ScriptsFolder, "broken.js"), "var a = 1;\nundefinedThing();\n");
        await vm.ExecuteAsync("nc_RunScript broken.js");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("broken.js: line 2", StringComparison.Ordinal));
        await vm.ExecuteAsync("nc_RunScript missing");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("No script found: missing", StringComparison.Ordinal));

        w.FillScriptsMenu();
        var menu = w.Menus.ScriptsMenu;
        Assert.Contains(menu.Items.OfType<MenuItem>(), m => m.Header as string == "report.js" && m.Classes.Contains("noloc"));
        // the commands at the top, the user's scripts below the line (user's request, 2 December 2026)
        var line = menu.Items.IndexOf(menu.Items.OfType<Separator>().Single());
        Assert.Equal("New script...", menu.Items.OfType<MenuItem>().First().Header);
        Assert.True(menu.Items.Cast<object>().Skip(line + 1).OfType<MenuItem>().All(m => m.Classes.Contains("noloc")));
    }

    [AvaloniaFact]
    public async Task New_scripts_start_from_examples_that_work()
    {
        var (_, vm) = await _fx.OpenAsync();
        _fx.Dialogs.NextPrompt = "list";
        await vm.ExecuteAsync("nc_NewScript");
        var script = Path.Combine(vm.ScriptsFolder, "list.js");
        Assert.True(File.Exists(script));
        Assert.Equal(VfsPathOf(vm.ScriptsFolder), vm.ActivePanel.CurrentPath);

        _fx.Dialogs.NextPrompt = "lines";
        await vm.ExecuteAsync("nc_NewColumnScript");
        var column = Core.Scripting.ScriptColumnProvider.Load(Path.Combine(vm.ScriptColumnsFolder, "lines.js"),
            File.ReadAllText(Path.Combine(vm.ScriptColumnsFolder, "lines.js")));
        Assert.Equal("js_lines.lines", Assert.Single(column.Fields).Id);

        // the command example: nothing selected but the cursor's file; answered "no"
        await vm.Left.NavigateAsync(VfsPathOf(vm.ScriptsFolder)); // the column script took the panel to its folder
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "list.js");
        _fx.Dialogs.ConfirmAnswer = false;
        await vm.ExecuteAsync("nc_RunScript list.js");
        Assert.Single(_fx.Dialogs.ConfirmMessages);
    }

    private static Core.Vfs.VfsPath VfsPathOf(string path) => Core.Vfs.VfsPath.Local(path);
}
