using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Macro recording (Tools > Record macro; user's request, 24 November 2026), everything between start and stop since
/// 1 December 2026 (user's request): besides the commands run from menus, keys, buttons and the command line, what was
/// done directly in the panels is kept as steps that bring the panels back to the same state before each command and
/// at the end: the active panel (<c>nc_FocusSide</c>), its folder (<c>nc_CdTree</c>, relative where it can be), the
/// marked files (<c>nc_MarkNames</c>) and the cursor (<c>nc_FocusName</c>). The answers given in a command's dialog
/// (copy / move target and options, new folder name, new name, pack options, selection mask) become its parameter, so
/// the macro runs without asking again; deleting still asks. The steps are saved as a user command (uc_Name).
/// </summary>
public partial class MainWindowViewModel
{
    private static readonly HashSet<string> s_notRecorded = new(StringComparer.OrdinalIgnoreCase) { "nc_RecordMacro" };

    /// <summary>What a macro step's replay brings back: the panels' folders, the active side, its cursor and marks.</summary>
    private sealed record MacroState(VfsPath? Left, VfsPath? Right, bool LeftActive, string? Cursor, string Marks);

    private List<string>? _macro;
    private MacroState? _macroState;

    /// <summary>The step of the command running now (its dialog's answers go into it); -1: none.</summary>
    private int _macroStep = -1;

    /// <summary>A macro is being recorded (the check mark of its menu item, the window's title).</summary>
    public bool IsRecordingMacro => _macro is not null;

    /// <summary>The steps recorded so far (null: not recording).</summary>
    public IReadOnlyList<string>? RecordedMacro => _macro;

    private void RegisterMacroCommands(CommandRegistry c)
    {
        c.Register("nc_RecordMacro", "Record a macro: everything done from now on, saved as a user command (again: stop)", _ => ToggleMacroAsync());
        c.Register("nc_Macros", "The recorded macros: run or delete one", _ => ShowMacrosAsync());
        c.Register("nc_DeleteMacro", "Delete a recorded macro (parameter: its command, uc_...)", name => DeleteMacroAsync(name));
        c.Register("nc_FocusSide", "Make the left or the right panel the active one (parameter: left or right)", side => FocusSide(side));
        c.Register("nc_FocusName", "Put the cursor on a file or folder of the active panel (parameter: its name)", name => FocusName(name));
        c.Register("nc_MarkNames", "Mark exactly these files of the active panel (parameter: names separated by /; none: unmark all)", names => MarkNames(names));
        c.Executing += (_, command) =>
        {
            if (_macro is not null && !s_notRecorded.Contains(command.Name))
            {
                SyncMacroState();
                _macro.Add(string.IsNullOrWhiteSpace(command.Parameter) ? command.Name : command.Name + " " + command.Parameter);
                _macroStep = _macro.Count - 1;
            }
        };
        c.Executed += (_, _) =>
        {
            // what the command changed it does again when the macro runs: the state counts from here
            _macroStep = -1;
            if (_macro is not null)
            {
                _macroState = CaptureMacroState();
            }
        };
    }

    private Task FocusSide(string? side)
    {
        var left = string.Equals(side?.Trim(), "left", StringComparison.OrdinalIgnoreCase);
        var right = string.Equals(side?.Trim(), "right", StringComparison.OrdinalIgnoreCase);
        if (left || right)
        {
            ActivateSide(left ? LeftSide : RightSide);
        }
        return Task.CompletedTask;
    }

    private Task FocusName(string? name)
    {
        if (!string.IsNullOrEmpty(name))
        {
            var panel = ActivePanel;
            var index = panel.Items.ToList().FindIndex(i => string.Equals(MacroName(i), name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                panel.MoveCursorTo(index);
            }
        }
        return Task.CompletedTask;
    }

    private Task MarkNames(string? names)
    {
        if (string.IsNullOrWhiteSpace(names))
        {
            ActivePanel.MarkAll(false);
        }
        else
        {
            ActivePanel.ApplySelection(names.Split('/', StringSplitOptions.RemoveEmptyEntries)); // no name holds a "/"
        }
        return Task.CompletedTask;
    }

    /// <summary>The name a step uses for an item: the file's own name, ".." for the parent entry.</summary>
    private static string? MacroName(FileItemViewModel item) => item.IsParent ? ".." : item.Entry?.Name;

    private MacroState CaptureMacroState()
    {
        var panel = ActivePanel;
        var marks = string.Join('/', panel.Items.Where(i => i.IsMarked && i.Entry is not null).Select(i => i.Entry!.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        return new MacroState(LeftSide.ActiveTab.CurrentPath, RightSide.ActiveTab.CurrentPath, ReferenceEquals(ActiveSide, LeftSide),
            panel.CursorItem is { } cursor ? MacroName(cursor) : null, marks);
    }

    /// <summary>
    /// The steps that bring the panels from the state of the last step to what they are now (folders changed, the
    /// active side, marks, cursor); nothing when nothing changed.
    /// </summary>
    private void SyncMacroState()
    {
        if (_macro is null)
        {
            return;
        }
        var now = CaptureMacroState();
        var was = _macroState ?? now;
        var leftActive = was.LeftActive;
        var changedFolder = false;
        foreach (var (isLeft, before, after) in new[] { (true, was.Left, now.Left), (false, was.Right, now.Right) }
            .OrderBy(s => s.Item1 == now.LeftActive)) // the active side's folder last: the focus stays there
        {
            if (after is null || before == after)
            {
                continue;
            }
            if (leftActive != isLeft)
            {
                _macro.Add("nc_FocusSide " + (isLeft ? "left" : "right"));
                leftActive = isLeft;
            }
            _macro.Add(FolderStep(before, after));
            changedFolder |= isLeft == now.LeftActive;
        }
        if (leftActive != now.LeftActive)
        {
            _macro.Add("nc_FocusSide " + (now.LeftActive ? "left" : "right"));
        }
        var sideChanged = was.LeftActive != now.LeftActive || changedFolder;
        if (now.Marks != was.Marks || (sideChanged && now.Marks.Length > 0))
        {
            _macro.Add(now.Marks.Length == 0 ? "nc_MarkNames" : "nc_MarkNames " + now.Marks);
        }
        if (now.Cursor is { } cursor && (cursor != was.Cursor || sideChanged))
        {
            _macro.Add("nc_FocusName " + cursor);
        }
        _macroState = now;
    }

    /// <summary>
    /// The step from one folder to another: "sub", "a/b" or ".." style when the new folder is next to the old one (the
    /// macro then works from wherever it starts), else the full path.
    /// </summary>
    internal static string FolderStep(VfsPath? from, VfsPath to)
    {
        if (from is not null && from.Scheme == to.Scheme && from.Authority == to.Authority)
        {
            if (from.Parent == to)
            {
                return "nc_GoToParent";
            }
            if (to.GetRelativeTo(from) is { Length: > 0 } below)
            {
                return "nc_CdTree " + below;
            }
            if (to.IsLocal && from.Parent is { } parent && to.Parent == parent)
            {
                return "nc_CdTree .." + Path.DirectorySeparatorChar + to.Name;
            }
        }
        return "nc_CdTree " + to;
    }

    /// <summary>
    /// The answers given in the dialog of the command now running (<paramref name="command"/>) become its step's
    /// parameter; a change made without a command (drag and drop) becomes a step of its own.
    /// </summary>
    private void RecordMacroAnswer(string command, string parameter)
    {
        if (_macro is null)
        {
            return;
        }
        if (_macroStep >= 0 && _macroStep < _macro.Count
            && string.Equals(CommandRegistry.ParseStep(_macro[_macroStep]).Name, command, StringComparison.OrdinalIgnoreCase))
        {
            _macro[_macroStep] = command + " " + parameter;
            return;
        }
        if (!CommandRegistry.IsRunningCommand)
        {
            SyncMacroState();
            _macro.Add(command + " " + parameter);
        }
    }

    /// <summary>The command running now is a recorded step named <paramref name="command"/>.</summary>
    private bool IsRecordingStep(string command) =>
        _macro is not null && _macroStep >= 0 && _macroStep < _macro.Count
        && string.Equals(CommandRegistry.ParseStep(_macro[_macroStep]).Name, command, StringComparison.OrdinalIgnoreCase);

    /// <summary>A rename typed in the file list: the new name goes into the rename step (or a step of its own).</summary>
    private void RecordMacroRename(string newName)
    {
        if (_macro is null)
        {
            return;
        }
        var last = _macro.FindLastIndex(s => CommandRegistry.ParseStep(s).Name.Equals("nc_RenameOnly", StringComparison.OrdinalIgnoreCase));
        if (last >= 0 && last == _macro.Count - 1 && CommandRegistry.ParseStep(_macro[last]).Parameter is null)
        {
            _macro[last] = "nc_RenameOnly " + newName;
        }
        else
        {
            SyncMacroState();
            _macro.Add("nc_RenameOnly " + newName);
        }
    }

    /// <summary>After a recorded rename: the new name is where the cursor is now.</summary>
    private void MacroStateChanged()
    {
        if (_macro is not null)
        {
            _macroState = CaptureMacroState();
        }
    }

    private async Task ToggleMacroAsync()
    {
        if (_macro is null)
        {
            _macro = [];
            _macroState = CaptureMacroState();
            OnPropertyChanged(nameof(IsRecordingMacro));
            return;
        }
        SyncMacroState(); // where the panels are at the end
        var recorded = _macro;
        _macro = null;
        _macroState = null;
        OnPropertyChanged(nameof(IsRecordingMacro));
        await SaveMacroAsync(recorded);
    }

    /// <summary>The recorded steps as a user command under a name the user gives.</summary>
    internal async Task SaveMacroAsync(IReadOnlyList<string> recorded)
    {
        var steps = recorded.Where(s => s.Trim().Length > 0).ToList();
        if (steps.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Record macro", "Nothing was done while recording: nothing to save.");
            return;
        }
        var shown = string.Join("\n", steps.Take(12)) + (steps.Count > 12 ? "\n..." : string.Empty);
        var name = await _dialogs.PromptAsync("Record macro", $"{steps.Count} steps:\n{shown}\n\nName of the user command (uc_...):", "Macro" + (_settings.UserCommands.Count + 1));
        while (name is not null && MacroNameProblem(name) is { } problem)
        {
            name = await _dialogs.PromptAsync("Record macro", $"{problem}\n\nName of the user command (uc_...):", name);
        }
        if (name is null)
        {
            return;
        }
        var command = "uc_" + StripUserPrefix(name.Trim());
        if (_settings.UserCommands.ContainsKey(command)
            && !await _dialogs.ConfirmAsync("Record macro", $"{command} exists. Replace it?", "Replace"))
        {
            return;
        }
        var definition = new ButtonDefinition
        {
            Command = string.Join(", ", steps),
            Steps = steps,
            Label = StripUserPrefix(name.Trim()),
            Tooltip = $"Macro: {steps.Count} steps",
            IsMacro = true,
        };
        _settings.UserCommands[command] = definition;
        Commands.Register(command, definition.Tooltip, extra => ExecuteButtonAsync(definition, extra));
        SaveSettings();
        await _dialogs.ShowMessageAsync("Record macro",
            $"Saved as {command}. Configuration > Commands and shortcuts gives it a key; the button bar's editor a button.");
    }

    /// <summary>A recorded macro's steps one by one (their parameters may hold commas).</summary>
    private async Task RunMacroStepsAsync(IReadOnlyList<string> steps)
    {
        foreach (var step in steps)
        {
            var (name, parameter) = CommandRegistry.ParseStep(step);
            if (name.Length > 0)
            {
                await Commands.ExecuteStepAsync(name, parameter);
            }
        }
    }

    /// <summary>The steps of a macro as shown: its own list, or its command chain (older macros).</summary>
    private static IReadOnlyList<string> MacroSteps(ButtonDefinition definition) =>
        definition.Steps is { Count: > 0 } steps ? steps
            : [.. CommandRegistry.Parse(definition.Command).Select(s => s.Parameter is null ? s.Name : s.Name + " " + s.Parameter)];

    /// <summary>
    /// The recorded macros (user's request, 25 November 2026): their commands (uc_...) by name with their steps. Macros
    /// recorded before <see cref="ButtonDefinition.IsMacro"/> are known by their tooltip.
    /// </summary>
    public IReadOnlyList<(string Command, ButtonDefinition Definition)> Macros() =>
        [.. _settings.UserCommands
            .Where(p => p.Value.IsMacro || (p.Value.Tooltip?.StartsWith("Macro: ", StringComparison.Ordinal) == true && p.Value.Command.StartsWith("nc_", StringComparison.OrdinalIgnoreCase)))
            .Select(p => (Command: p.Key.StartsWith("uc_", StringComparison.OrdinalIgnoreCase) ? p.Key : "uc_" + p.Key, Definition: p.Value))
            .OrderBy(p => p.Command, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Tools > Macros > Macros...: the macros window (the user's template, 25 November 2026): run or delete one.</summary>
    private async Task ShowMacrosAsync()
    {
        var macros = Macros().Select(m => new Views.Dialogs.MacroInfo(m.Definition.Label ?? StripUserPrefix(m.Command), m.Command,
            [.. MacroSteps(m.Definition)])).ToList();
        await _dialogs.ShowMacrosAsync(new Views.Dialogs.MacrosRequest(macros, command => ExecuteAsync(command), RemoveMacro));
    }

    /// <summary>nc_DeleteMacro uc_...: deletes a macro after asking, with its keys and its buttons on the button bars.</summary>
    internal async Task DeleteMacroAsync(string? command)
    {
        var macro = Macros().FirstOrDefault(m => string.Equals(m.Command, command?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (macro.Definition is null)
        {
            await _dialogs.ShowMessageAsync("Macros", $"There is no macro named {command}.");
            return;
        }
        var name = macro.Definition.Label ?? StripUserPrefix(macro.Command);
        if (await _dialogs.ConfirmAsync("Macros", $"Delete the macro \"{name}\" ({macro.Command})? Its keys and buttons go with it.", "Delete"))
        {
            RemoveMacro(macro.Command);
        }
    }

    /// <summary>The macro's user command, its keys and its buttons go (asked already).</summary>
    private void RemoveMacro(string command)
    {
        var macro = Macros().FirstOrDefault(m => string.Equals(m.Command, command.Trim(), StringComparison.OrdinalIgnoreCase));
        if (macro.Definition is null)
        {
            return;
        }
        foreach (var key in _settings.UserCommands.Keys.Where(k => string.Equals(k.StartsWith("uc_", StringComparison.OrdinalIgnoreCase) ? k : "uc_" + k, macro.Command, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _settings.UserCommands.Remove(key);
        }
        Commands.Unregister(macro.Command);
        foreach (var key in _settings.Hotkeys.Where(h => string.Equals(h.Value.Trim(), macro.Command, StringComparison.OrdinalIgnoreCase)).Select(h => h.Key).ToList())
        {
            _settings.Hotkeys.Remove(key);
        }
        static bool Drop(List<ButtonDefinition> bar, string command)
        {
            var removed = bar.RemoveAll(b => string.Equals(b.Command.Trim(), command, StringComparison.OrdinalIgnoreCase)) > 0;
            foreach (var menu in bar.Where(b => b.Menu is not null))
            {
                removed |= Drop(menu.Menu!, command);
            }
            return removed;
        }
        if (Drop(_settings.ButtonBar, macro.Command) | Drop(_settings.VerticalButtonBar, macro.Command))
        {
            ButtonBarsChanged?.Invoke(this, EventArgs.Empty);
        }
        Hotkeys.Rebuild();
        SaveSettings();
    }

    private static string StripUserPrefix(string name) => name.StartsWith("uc_", StringComparison.OrdinalIgnoreCase) ? name[3..] : name;

    /// <summary>What is wrong with a macro's name: it becomes a command name (letters, digits, _ and -).</summary>
    internal static string? MacroNameProblem(string name)
    {
        var bare = StripUserPrefix(name.Trim());
        return bare.Length == 0 ? "The name is empty."
            : bare.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') ? null
            : "A command name has only letters, digits, _ and -.";
    }
}
