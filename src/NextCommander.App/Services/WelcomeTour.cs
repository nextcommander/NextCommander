namespace NextCommander.App.Services;

/// <summary>A key of the welcome tour and what it does ("F5" → "Copy to the other panel"); its parts as written on the key caps.</summary>
public sealed record WelcomeTourKey(IReadOnlyList<string> Parts, string Text)
{
    /// <summary>The parts with "+" between them: "Ctrl+Shift+P".</summary>
    public string Gesture => string.Join('+', Parts);
}

/// <summary>A page of the welcome tour: a title, a line about it and its keys.</summary>
public sealed record WelcomeTourStep(string Title, string Text, IReadOnlyList<WelcomeTourKey> Keys);

/// <summary>
/// The welcome tour (user's request, 6 December 2026): the main keys in a few pages, shown once at the first start and
/// again from Help > Welcome tour. The keys of commands are the ones they have now (the user may have changed them);
/// a command without a key is left out. The keys the file list handles itself (Tab, Enter, Backspace, Insert, Space)
/// are written as they are.
/// </summary>
public static class WelcomeTour
{
    /// <summary>The pages, the commands' keys read through <paramref name="gestureFor"/> (<see cref="HotkeyMap.GestureFor"/>).</summary>
    public static IReadOnlyList<WelcomeTourStep> Steps(Func<string, string?> gestureFor)
    {
        WelcomeTourKey? Command(string command, string text) =>
            gestureFor(command) is { Length: > 0 } gesture ? new WelcomeTourKey(Shown(gesture), text) : null;
        static WelcomeTourKey Fixed(string key, string text) => new([key], text);
        static IReadOnlyList<WelcomeTourKey> Keys(params WelcomeTourKey?[] keys) => [.. keys.OfType<WelcomeTourKey>()];

        return
        [
            new("Welcome to NextCommander",
                "Two file panels side by side: you work in one and copy or move to the other. This short tour shows the keys you will use most.",
                Keys(
                    Fixed("Tab", "Switch between the left and the right panel"),
                    Fixed("Enter", "Open a folder, run or open a file"),
                    Fixed("Backspace", "Go up to the parent folder"),
                    Command("nc_GoBack", "Back to the folder before"))),
            new("Marking files",
                "Most commands work on the marked files, or on the file under the cursor when nothing is marked.",
                Keys(
                    Fixed("Insert", "Mark the file under the cursor and go to the next one"),
                    Fixed("Space", "Mark the file under the cursor"),
                    Command("nc_SpreadSelection", "Mark files by a pattern such as *.jpg"),
                    Command("nc_SelectAll", "Mark all files"),
                    Command("nc_ClearAll", "Unmark all files"))),
            new("The function keys",
                "The bar at the bottom of the window shows them too; click a button or press its key.",
                Keys(
                    Command("nc_List", "View the file"),
                    Command("nc_Edit", "Edit the file"),
                    Command("nc_Copy", "Copy to the other panel"),
                    Command("nc_RenMov", "Move to the other panel, or rename"),
                    Command("nc_MkDir", "New folder"),
                    Command("nc_Delete", "Delete"))),
            new("Tabs and places",
                "Each panel has its own tabs; drives, favorites and recent folders are a key away.",
                Keys(
                    Command("nc_OpenNewTab", "New tab"),
                    Command("nc_CloseCurrentTab", "Close the tab"),
                    Command("nc_SwitchToNextTab", "Next tab"),
                    Command("nc_LeftOpenDrives", "Drives of the left panel"),
                    Command("nc_RightOpenDrives", "Drives of the right panel"),
                    Command("nc_DirectoryHotlist", "Favorite folders"))),
            new("Finding things",
                "Search, filter or run any command by its name.",
                Keys(
                    Command("nc_SearchFor", "Find files"),
                    Command("nc_ShowQuickFilter", "Filter the list as you type"),
                    Command("nc_CommandPalette", "Command palette: every command by its name"),
                    Command("nc_Undo", "Undo the last change"))),
            new("And more",
                "You can run this tour again from Help > Welcome tour. Every key can be changed in Configuration > Commands and shortcuts.",
                Keys(
                    Command("nc_QuickView", "Quick view of the file under the cursor"),
                    Command("nc_ToggleTerminal", "The built-in terminal"),
                    Command("nc_Config", "Options"),
                    Command("nc_CommandBrowser", "All keyboard shortcuts"))),
        ];
    }

    /// <summary>A stored gesture as it is written on the key caps: "Ctrl+OemTilde" → Ctrl, `; "Ctrl+D1" → Ctrl, 1.</summary>
    public static IReadOnlyList<string> Shown(string gesture) =>
        [.. HotkeyMap.ShownGesture(gesture).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(part => part switch
        {
            "OemTilde" => "`",
            "Left" => "←",
            "Right" => "→",
            "Up" => "↑",
            "Down" => "↓",
            "Back" => "Backspace",
            "PageUp" => "PgUp",
            "PageDown" => "PgDn",
            "Add" => "Num +",
            "Subtract" => "Num −",
            "Multiply" => "Num *",
            "Divide" => "Num /",
            _ => part,
        })];
}
