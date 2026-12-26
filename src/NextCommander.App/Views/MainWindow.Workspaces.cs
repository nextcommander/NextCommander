using Avalonia.Controls;
using NextCommander.Core.Config;

namespace NextCommander.App.Views;

/// <summary>
/// The window side of the file management additions of 23 November 2026: the internal terminal's place for saved
/// workspaces, and the menus filled when they open (Show > Workspaces, Mark > Tags, Commands > Saved searches, Tools > Scripts).
/// </summary>
public partial class MainWindow
{
    private void WireWorkspaces()
    {
        if (_vm is null)
        {
            return;
        }
        _vm.TerminalLayout = CurrentTerminalLayout;
        _vm.WorkspaceTerminalRequested += (_, workspace) => ApplyWorkspaceTerminal(workspace);
    }

    /// <summary>
    /// Commands > Selection pools: each pool with its count (opened in the active panel), then the pools' list, New pool,
    /// Add to pool and, in a pool, Remove from pool / Delete the files / Empty the pool.
    /// </summary>
    internal void FillPoolsMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.PoolsMenu.Items;
        items.Clear();
        foreach (var name in _vm.Pools.Names)
        {
            var count = _vm.Pools.CountOf(name);
            var item = new MenuItem { Header = $"{name} ({count})", Icon = Services.MenuIcons.Create("nc_ShowPool") };
            item.Classes.Add("noloc"); // the user's own names
            var open = name;
            item.Click += (_, _) => _ = _vm.ExecuteAsync("nc_ShowPool " + open);
            items.Add(item);
        }
        items.Add(new Separator());
        void Command(string header, string command, string? gesture = null)
        {
            var item = new MenuItem { Header = header, Icon = Services.MenuIcons.Create(command) };
            if (gesture is not null)
            {
                item.InputGesture = Avalonia.Input.KeyGesture.Parse(gesture);
            }
            item.Click += (_, _) => _ = _vm.ExecuteAsync(command);
            items.Add(item);
        }
        Command("Show the pools", "nc_ShowPool");
        Command("New pool...", "nc_NewPool");
        Command("Add to pool...", "nc_AddToPool", "Alt+Insert");
        if (_vm.ActivePanel.InPool)
        {
            Command("Remove from pool", "nc_RemoveFromPool", "Delete");
            Command("Delete the files...", "nc_DeletePoolFiles");
            Command("Empty the pool...", "nc_ClearPool");
        }
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }

    /// <summary>
    /// Files > Recent files (user's request, 12 December 2026): Clear at the top, a line, then the files opened last, the
    /// latest first (the same name twice: with its folder; the full path as the tip).
    /// </summary>
    internal void FillRecentFilesMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.RecentFilesMenu.Items;
        items.Clear();
        var recent = _vm.RecentFiles;
        var clear = new MenuItem { Header = "Clear", Icon = Services.MenuIcons.Create("nc_ClearRecentFiles"), IsEnabled = recent.Count > 0 };
        clear.Click += (_, _) => _ = _vm.ExecuteAsync("nc_ClearRecentFiles");
        items.Add(clear);
        var show = new MenuItem { Header = "Show in the panel", Icon = Services.MenuIcons.Create("nc_ShowRecentFiles"), IsEnabled = recent.Count > 0 };
        show.Click += (_, _) => _ = _vm.ExecuteAsync("nc_ShowRecentFiles");
        items.Add(show);
        items.Add(new Separator());
        if (recent.Count == 0)
        {
            items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
        }
        var twice = recent.GroupBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        for (var i = 0; i < recent.Count; i++)
        {
            var path = recent[i];
            var folder = path.Parent?.ToString() ?? string.Empty;
            var item = new MenuItem
            {
                Header = twice.Contains(path.Name) ? $"{path.Name}  ({folder})" : path.Name,
                Icon = Services.MenuIcons.Create("nc_OpenRecentFile"),
            };
            item.Classes.Add("noloc"); // file names
            ToolTip.SetTip(item, path.ToString());
            var number = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            item.Click += (_, _) => _ = _vm.ExecuteAsync("nc_OpenRecentFile " + number);
            items.Add(item);
        }
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }

    /// <summary>
    /// Tools > Macros: Macros... (the window where one is deleted) and Record macro at the top (the items of the XAML), a
    /// line, then each recorded macro (runs it, with its key) (user's request, 2 December 2026).
    /// </summary>
    internal void FillMacrosMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.MacrosMenu.Items;
        while (items.Count > 3)
        {
            items.RemoveAt(3); // Macros..., Record macro and the line stay
        }
        var first = items.Count;
        foreach (var (command, definition) in _vm.Macros())
        {
            Avalonia.Input.KeyGesture? gesture = null;
            try
            {
                gesture = _vm.Hotkeys.GestureFor(command) is { Length: > 0 } key ? Avalonia.Input.KeyGesture.Parse(key) : null;
            }
            catch (ArgumentException)
            {
                // a key Avalonia cannot show: without it
            }
            var item = new MenuItem { Header = definition.Label ?? command, InputGesture = gesture, Icon = Services.MenuIcons.Create("nc_RecordMacro") };
            ToolTip.SetTip(item, string.Join(" → ", Core.Commands.CommandRegistry.Parse(definition.Command).Select(s => s.Name)));
            item.Classes.Add("noloc"); // the user's own names
            var run = command;
            item.Click += (_, _) => _ = _vm.ExecuteAsync(run);
            items.Add(item);
        }
        if (items.Count == first)
        {
            items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items.Skip(first));
        }
    }

    /// <summary>
    /// Tools > Scripts: new script / new column / new file system script / the folder at the top, a line, then each
    /// script of the scripts folder (user's request, 2 December 2026).
    /// </summary>
    internal void FillScriptsMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.ScriptsMenu.Items;
        items.Clear();
        foreach (var (header, command) in new[] { ("New script...", "nc_NewScript"), ("New column script...", "nc_NewColumnScript"), ("New file system script...", "nc_NewFileSystemScript"), ("Open the scripts folder", "nc_OpenScriptsFolder") })
        {
            var item = new MenuItem { Header = header, Icon = Services.MenuIcons.Create(command) };
            item.Click += (_, _) => _ = _vm.ExecuteAsync(command);
            items.Add(item);
        }
        items.Add(new Separator());
        var first = items.Count;
        foreach (var name in _vm.ScriptNames())
        {
            var item = new MenuItem { Header = name, Icon = Services.MenuIcons.Create("nc_RunScript") };
            item.Classes.Add("noloc"); // file names
            item.Click += (_, _) => _ = _vm.ExecuteAsync("nc_RunScript \"" + name + "\"");
            items.Add(item);
        }
        if (items.Count == first)
        {
            items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }

    /// <summary>Commands > Saved searches: each saved search (opened as a folder of its results), then Find files.</summary>
    internal void FillSavedSearchesMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.SavedSearchesMenu.Items;
        items.Clear();
        foreach (var name in _vm.Settings.SavedSearches.Keys.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new MenuItem { Header = name, Icon = Services.MenuIcons.Create("nc_OpenSavedSearch") };
            item.Classes.Add("noloc"); // the user's own names
            item.Click += (_, _) => _ = _vm.ExecuteAsync("nc_OpenSavedSearch " + name);
            items.Add(item);
        }
        if (items.Count == 0)
        {
            items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
        items.Add(new Separator());
        var find = new MenuItem { Header = "Find files...", Icon = Services.MenuIcons.Create("nc_SearchFor") };
        find.Click += (_, _) => _ = _vm.ExecuteAsync("nc_SearchFor");
        items.Add(find);
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }

    /// <summary>Mark > Tags: each tag with its color (checked when all the selected files have it), then the tag commands.</summary>
    internal void FillTagsMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.TagsMenu.Items;
        items.Clear();
        var paths = _vm.ActivePanel.GetSelectedEntries().Select(e => e.Path).ToList();
        foreach (var tag in _vm.Settings.Tags)
        {
            var name = tag.Name;
            var swatch = new Border
            {
                Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(6),
                Background = Avalonia.Media.Color.TryParse(tag.Color, out var color) ? new Avalonia.Media.SolidColorBrush(color) : null,
            };
            var item = new MenuItem
            {
                Header = name, Icon = swatch, ToggleType = MenuItemToggleType.CheckBox, IsEnabled = paths.Count > 0,
                IsChecked = paths.Count > 0 && paths.All(p => _vm.Tags.TagsOf(p).Contains(name, StringComparer.OrdinalIgnoreCase)),
            };
            item.Classes.Add("noloc"); // the user's own names
            item.Click += (_, _) => _ = _vm.ExecuteAsync("nc_Tag " + name);
            items.Add(item);
        }
        items.Add(new Separator());
        MenuItem Command(string header, string command)
        {
            var item = new MenuItem { Header = header, Icon = Services.MenuIcons.Create(command.Split(' ')[0]) };
            item.Click += (_, _) => _ = _vm.ExecuteAsync(command);
            return item;
        }
        items.Add(Command("Tags...", "nc_Tags"));
        items.Add(Command("Take every tag off", "nc_ClearTags"));
        items.Add(_vm.ActivePanel.TagFilter is { } shown
            ? Command("Show all files again", "nc_TagFilter " + shown) // the same tag again: off
            : Command("Show only the files with a tag...", "nc_TagFilter"));
        items.Add(new Separator());
        items.Add(Command("Edit tags...", "nc_EditTags"));
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items.Skip(_vm.Settings.Tags.Count));
        }
    }

    /// <summary>Where the terminal is now and the shells of its tabs (remote sessions are not kept).</summary>
    private (WorkspaceTerminal Layout, List<string> Shells) CurrentTerminalLayout()
    {
        var shells = _terminal is null
            ? _vm?.Settings.TerminalTabs.ToList() ?? []
            : _terminal.Consoles.Where(c => !c.IsRemote).Select(c => c.Shell.Name).ToList();
        if (_vm?.IsTerminalOpen != true && _terminalSide is null)
        {
            return (WorkspaceTerminal.Closed, shells);
        }
        return (IsTerminalMaximizedPage ? WorkspaceTerminal.Maximized : WorkspaceTerminal.Below, shells);
    }

    /// <summary>
    /// The terminal where the workspace has it. Running shells are never closed: the workspace's shells open only in a
    /// terminal without tabs.
    /// </summary>
    internal void ApplyWorkspaceTerminal(Workspace workspace)
    {
        if (_vm is null)
        {
            return;
        }
        if (workspace.Terminal == WorkspaceTerminal.Closed)
        {
            if (_vm.IsTerminalOpen || _terminalSide is not null)
            {
                HideTerminal(); // the shells keep running
            }
            SelectPage(WorkspacePage.Files);
            return;
        }
        EnsureTerminal();
        if (_terminal!.Consoles.Count == 0 && workspace.TerminalTabs.Count > 0)
        {
            _terminal.RestoreTabs = workspace.TerminalTabs.ToList();
        }
        if (workspace.Terminal == WorkspaceTerminal.Maximized)
        {
            ShowTerminalPage();
            return;
        }
        ReleaseTerminalFromSide();
        RestoreTerminalSize();
        SelectPage(WorkspacePage.Files);
        ShowTerminal();
    }

    /// <summary>Show > Workspaces: save, the saved ones (each with its key), the list and editing.</summary>
    /// <summary>Show > Panels > Layouts: the built-in layouts with their keys, the user's, saving and deleting.</summary>
    internal void FillPanelLayoutsMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.PanelLayoutsMenu.Items;
        items.Clear();
        MenuItem Command(string header, string command, string icon, string key = "", bool check = false)
        {
            Avalonia.Input.KeyGesture? gesture = null;
            try
            {
                gesture = key.Length > 0 ? Avalonia.Input.KeyGesture.Parse(key) : null;
            }
            catch (ArgumentException)
            {
                // a key the settings window refused: shown without it
            }
            var item = new MenuItem { Header = header, InputGesture = gesture, ToggleType = check ? MenuItemToggleType.Radio : MenuItemToggleType.None, IsChecked = check };
            item.Icon = Services.MenuIcons.Create(icon);
            item.Click += (_, _) => _ = _vm.ExecuteAsync(command);
            return item;
        }
        string IconOf(Core.Config.PanelLayout layout) => layout.Id switch
        {
            "two" => "nc_SplitSideBySide",
            "one" => "nc_Unsplit",
            "stacked" => "nc_SplitStacked",
            "four" => "nc_FourPanels",
            "quickview" => "nc_QuickView",
            "tree" => "nc_ShowTreePane",
            _ => "nc_PanelLayout",
        };
        foreach (var layout in Core.Config.PanelLayout.BuiltIn)
        {
            var command = Core.Config.PanelLayout.CommandFor(layout);
            items.Add(Command(layout.Name, command, IconOf(layout), _vm.Hotkeys.GestureFor(command) ?? string.Empty, _vm.IsPanelLayout(layout)));
        }
        if (_vm.Settings.PanelLayouts.Count > 0)
        {
            items.Add(new Separator());
            foreach (var layout in _vm.Settings.PanelLayouts)
            {
                var command = Core.Config.PanelLayout.CommandFor(layout);
                var item = Command(layout.Name, command, IconOf(layout), _vm.Hotkeys.GestureFor(command) ?? string.Empty, _vm.IsPanelLayout(layout));
                item.Classes.Add("noloc"); // a name of the user
                items.Add(item);
            }
        }
        items.Add(new Separator());
        items.Add(Command("Save the layout...", "nc_SavePanelLayout", "nc_SavePanelLayout"));
        if (_vm.Settings.PanelLayouts.Count > 0)
        {
            items.Add(Command("Delete a layout...", "nc_DeletePanelLayout", "nc_DeletePanelLayout"));
        }
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }

    internal void FillWorkspacesMenu()
    {
        if (_vm is null)
        {
            return;
        }
        var items = Menus.WorkspacesMenu.Items;
        items.Clear();
        MenuItem Command(string header, string command, Avalonia.Input.KeyGesture? gesture = null)
        {
            var item = new MenuItem { Header = header, InputGesture = gesture };
            item.Icon = Services.MenuIcons.Create(command.Split(' ')[0]);
            item.Click += (_, _) => _ = _vm.ExecuteAsync(command);
            return item;
        }
        items.Add(Command("Save workspace...", "nc_SaveWorkspace"));
        items.Add(Command("Open workspace...", "nc_OpenWorkspace"));
        if (_vm.Settings.Workspaces.Count > 0)
        {
            items.Add(new Separator());
            foreach (var workspace in _vm.Settings.Workspaces)
            {
                Avalonia.Input.KeyGesture? gesture = null;
                try
                {
                    gesture = workspace.Hotkey.Length > 0 ? Avalonia.Input.KeyGesture.Parse(workspace.Hotkey) : null;
                }
                catch (ArgumentException)
                {
                    // a key the settings window refused: shown without it
                }
                var item = Command(workspace.Name, Workspace.CommandFor(workspace.Name), gesture);
                item.Classes.Add("noloc"); // a name of the user
                items.Add(item);
            }
        }
        items.Add(new Separator());
        items.Add(Command("Edit workspaces...", "nc_EditWorkspaces"));
        if (!_vm.Settings.ShowMenuIcons)
        {
            Services.MenuIcons.Clear(items);
        }
    }
}
