using Avalonia.Input;
using NextCommander.Core.Config;
using Serilog;

namespace NextCommander.App.Services;

/// <summary>Key gesture → command line. Settings may override the defaults.</summary>
public sealed class HotkeyMap
{
    public static readonly IReadOnlyDictionary<string, string> Defaults = WithMacKeys(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        // Files
        ["F2"] = "nc_RereadSource",
        ["Ctrl+R"] = "nc_RereadSource",
        ["F3"] = "nc_List",
        ["F4"] = "nc_Edit",
        ["Shift+F4"] = "nc_EditNewFile",
        ["Ctrl+Q"] = "nc_QuickView",
        ["Alt+F7"] = "nc_SearchFor",
        ["Alt+Shift+F7"] = "nc_SearchStandalone",
        ["Ctrl+M"] = "nc_MultiRenameFiles",
        ["Ctrl+Alt+S"] = "nc_Config",
        ["Shift+Enter"] = "nc_OpenWith",
        ["Ctrl+F"] = "nc_RemoteConnection",
        ["Ctrl+Shift+F"] = "nc_FtpDisconnect",
        ["Alt+F5"] = "nc_PackFiles",
        ["Alt+F9"] = "nc_UnpackFiles",
        ["Alt+Shift+F9"] = "nc_TestArchive",
        ["Ctrl+PageDown"] = "nc_OpenArchive",
        ["F5"] = "nc_Copy",
        ["F6"] = "nc_RenMov",
        ["Shift+F6"] = "nc_RenameOnly",
        ["F7"] = "nc_MkDir",
        ["Shift+F7"] = "nc_MkDirInTarget",
        ["F8"] = "nc_Delete",
        ["Delete"] = "nc_Delete",
        ["Shift+F8"] = "nc_DeletePermanent",
        ["Shift+Delete"] = "nc_DeletePermanent",
        ["Alt+F4"] = "nc_Exit",
        ["Ctrl+C"] = "nc_CopyToClipboard",
        ["Ctrl+X"] = "nc_CutToClipboard",
        ["Ctrl+V"] = "nc_PasteFromClipboard",
        ["Ctrl+Shift+V"] = "nc_ClipboardHistory",
        ["Ctrl+Shift+O"] = "nc_QuickOpen",

        // Views
        ["Ctrl+F1"] = "nc_SrcShort",
        ["Ctrl+F2"] = "nc_SrcLong",
        ["Ctrl+Shift+F1"] = "nc_SrcThumbs",
        ["Ctrl+F3"] = "nc_SrcByName",
        ["Ctrl+F4"] = "nc_SrcByExt",
        ["Ctrl+F5"] = "nc_SrcByDateTime",
        ["Ctrl+F6"] = "nc_SrcBySize",
        ["Ctrl+F7"] = "nc_SrcUnsorted",
        ["Ctrl+Shift+F2"] = "nc_SrcComments",
        ["Shift+F1"] = "nc_SrcCustomViewMenu",
        ["Ctrl+F10"] = "nc_SrcAllFiles",
        ["Ctrl+F11"] = "nc_SrcExecs",
        ["Ctrl+F12"] = "nc_SrcUserSpec",
        ["Ctrl+N"] = "nc_FtpNewConnection",
        ["Ctrl+B"] = "nc_DirBranch",
        ["Alt+Insert"] = "nc_AddToPool",
        ["Ctrl+Shift+B"] = "nc_DirBranchSel",
        ["Ctrl+F8"] = "nc_ShowTreePane",
        ["Alt+F10"] = "nc_DirTree",
        ["Ctrl+H"] = "nc_SwitchHidSys",
        ["Ctrl+Shift+D"] = "nc_SwitchDarkmode",

        // Navigation
        ["F11"] = "nc_Gallery", // the gallery over the whole screen (user's request, 20 December 2026)
        ["F10"] = "nc_ShowMainMenu", // the menu from the keyboard (accessibility, 7 December 2026)
        ["Alt+F1"] = "nc_LeftOpenDrives",
        ["Alt+F2"] = "nc_RightOpenDrives",
        ["Ctrl+U"] = "nc_Exchange",
        ["Ctrl+Left"] = "nc_TransferLeft",
        ["Ctrl+Right"] = "nc_TransferRight",
        ["Alt+Left"] = "nc_GoBack",
        ["Alt+Right"] = "nc_GoForward",
        ["Alt+Down"] = "nc_DirectoryHistory",
        ["Alt+Shift+Down"] = "nc_FrequentDirectories",
        ["Ctrl+D"] = "nc_DirectoryHotlist",
        ["Ctrl+PageUp"] = "nc_GoToParent",
        ["Ctrl+Back"] = "nc_GoToRoot",
        ["Ctrl+L"] = "nc_GetFileSpace",
        ["Alt+D"] = "nc_EditPath",
        ["Alt+Enter"] = "nc_Properties",
        ["Ctrl+Z"] = "nc_Undo",
        ["Ctrl+Alt+Z"] = "nc_EditComment",
        ["Alt+Add"] = "nc_SelectCurrentExtension",
        ["Divide"] = "nc_RestoreSelection",
        ["Shift+F2"] = "nc_CompareDirs",
        ["Ctrl+S"] = "nc_ShowQuickFilter",
        ["Ctrl+Y"] = "nc_ClearQuickFilter",

        // Tabs
        ["Ctrl+T"] = "nc_OpenNewTab",
        ["Ctrl+Up"] = "nc_OpenDirInNewTab",
        ["Ctrl+Shift+Up"] = "nc_OpenDirInNewTabOther",
        ["Ctrl+W"] = "nc_CloseCurrentTab",
        ["Ctrl+Shift+W"] = "nc_CloseAllTabs",
        ["Ctrl+Shift+T"] = "nc_RestoreLastClosedTab",
        ["Ctrl+Tab"] = "nc_SwitchToNextTab",
        ["Ctrl+Shift+Tab"] = "nc_SwitchToPreviousTab",
        ["Ctrl+Shift+A"] = "nc_ShowTabList",
        ["Ctrl+Shift+I"] = "nc_ToggleAssistant",
        ["Ctrl+K"] = "nc_AskAssistant",
        // the built-in panel layouts (user's request, 20 December 2026)
        ["Ctrl+Alt+D1"] = "nc_PanelLayout two",
        ["Ctrl+Alt+D2"] = "nc_PanelLayout one",
        ["Ctrl+Alt+D3"] = "nc_PanelLayout stacked",
        ["Ctrl+Alt+D4"] = "nc_PanelLayout four",
        ["Ctrl+Alt+D5"] = "nc_PanelLayout quickview",
        ["Ctrl+Alt+D6"] = "nc_PanelLayout tree",
        ["Ctrl+D1"] = "nc_SrcActivateTab1",
        ["Ctrl+D2"] = "nc_SrcActivateTab2",
        ["Ctrl+D3"] = "nc_SrcActivateTab3",
        ["Ctrl+D4"] = "nc_SrcActivateTab4",
        ["Ctrl+D5"] = "nc_SrcActivateTab5",
        ["Ctrl+D6"] = "nc_SrcActivateTab6",
        ["Ctrl+D7"] = "nc_SrcActivateTab7",
        ["Ctrl+D8"] = "nc_SrcActivateTab8",
        ["Ctrl+D9"] = "nc_SrcActivateTab9",

        // Selection
        ["Ctrl+A"] = "nc_SelectAll",
        ["Ctrl+Add"] = "nc_SelectAll",
        ["Ctrl+Subtract"] = "nc_ClearAll",
        ["Add"] = "nc_SpreadSelection",
        ["Subtract"] = "nc_ShrinkSelection",
        ["Multiply"] = "nc_ExchangeSelection",
        ["Ctrl+Shift+R"] = "nc_RestoreSelection",
        ["Alt+Shift+Enter"] = "nc_CountDirContent",

        // Command line / clipboard text
        ["Ctrl+Enter"] = "nc_AddFilenameToCmdline",
        ["Ctrl+Shift+Enter"] = "nc_AddPathAndFilenameToCmdline",
        ["Ctrl+P"] = "nc_AddPathToCmdline",
        ["Ctrl+Shift+C"] = "nc_CopyFullNamesToClip",
        ["Ctrl+Alt+C"] = "nc_CopyNamesToClip",
        ["Ctrl+Alt+D"] = "nc_CopyDetailsToClip",
        ["Ctrl+Alt+P"] = "nc_CopySrcPathToClip",
        ["Ctrl+Shift+P"] = "nc_CommandPalette",

        // Misc
        ["Ctrl+Alt+T"] = "nc_ExecuteTerminal",
        ["Ctrl+OemTilde"] = "nc_ToggleTerminal",
        ["Alt+F8"] = "nc_ShowCmdLineHistory",
        ["Ctrl+Shift+E"] = "nc_RevealInExplorer",
        ["Alt+Shift+F11"] = "nc_FocusButtonBar",
        ["Ctrl+Shift+F12"] = "nc_CommandBrowser",
    });

    /// <summary>
    /// macOS' own keys: Cmd+Y Quick Look, as in Finder (a Cmd binding wins over Cmd taken for Ctrl, so Ctrl+Y still
    /// clears the quick filter; <see cref="Find(KeyEventArgs)"/>).
    /// </summary>
    private static Dictionary<string, string> WithMacKeys(Dictionary<string, string> keys)
    {
        if (OperatingSystem.IsMacOS())
        {
            keys["Meta+Y"] = "nc_QuickLook";
        }
        return keys;
    }

    private readonly AppSettings _settings;
    private List<(KeyGesture Gesture, string Text, string Command)> _bindings = [];

    public HotkeyMap(AppSettings settings)
    {
        _settings = settings;
        Rebuild();
    }

    /// <summary>All active bindings (defaults merged with overrides).</summary>
    public IReadOnlyList<(string Gesture, string Command)> Bindings => _bindings.Select(b => (b.Text, b.Command)).ToList();

    /// <summary>Re-reads the overrides from the settings.</summary>
    public void Rebuild()
    {
        var merged = new Dictionary<string, string>(Defaults, StringComparer.OrdinalIgnoreCase);
        foreach (var (key, command) in _settings.Hotkeys)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                merged.Remove(key);
            }
            else
            {
                merged[key] = command;
            }
        }
        // a saved workspace's key: over the defaults, under the user's own shortcuts
        foreach (var workspace in _settings.Workspaces)
        {
            if (workspace.Hotkey.Length > 0 && !_settings.Hotkeys.ContainsKey(workspace.Hotkey))
            {
                merged[workspace.Hotkey] = Workspace.CommandFor(workspace.Name);
            }
        }
        // the user's own panel layouts' keys, the same way
        foreach (var layout in _settings.PanelLayouts)
        {
            if (layout.Hotkey.Length > 0 && !_settings.Hotkeys.ContainsKey(layout.Hotkey) && !merged.ContainsKey(layout.Hotkey))
            {
                merged[layout.Hotkey] = PanelLayout.CommandFor(layout);
            }
        }
        var list = new List<(KeyGesture, string, string)>();
        foreach (var (key, command) in merged)
        {
            try
            {
                list.Add((KeyGesture.Parse(key), key, command));
            }
            catch (ArgumentException ex)
            {
                Log.Warning(ex, "Invalid hotkey {Key}", key);
            }
        }
        _bindings = list;
    }

    /// <summary>Gestures that differ from the defaults (shown as "redefined" in the command browser).</summary>
    public bool IsRedefined(string gesture) => _settings.Hotkeys.ContainsKey(gesture);

    public string? Find(KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin)
        {
            return null;
        }
        var found = Find(e.Key, e.KeyModifiers);
        // macOS: Cmd acts like Ctrl unless a Cmd binding exists, but not for the application menu's keys (Cmd+Q quits)
        if (found is null && OperatingSystem.IsMacOS() && e.KeyModifiers.HasFlag(KeyModifiers.Meta)
            && !MacMenuKeys.IsSystemKey(new KeyGesture(e.Key, e.KeyModifiers)))
        {
            found = Find(e.Key, (e.KeyModifiers & ~KeyModifiers.Meta) | KeyModifiers.Control);
        }
        return found;
    }

    private string? Find(Key key, KeyModifiers modifiers)
    {
        foreach (var (gesture, _, command) in _bindings)
        {
            if (gesture.Key == key && gesture.KeyModifiers == modifiers)
            {
                return command;
            }
        }
        return null;
    }

    /// <summary>The command bound to <paramref name="gesture"/> ("Ctrl+Shift+D1"), or null.</summary>
    public string? CommandFor(string gesture)
    {
        try
        {
            var parsed = KeyGesture.Parse(gesture);
            return Find(parsed.Key, parsed.KeyModifiers);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>A stored gesture as people write it: "Ctrl+Shift+D1" → "Ctrl+Shift+1".</summary>
    public static string ShownGesture(string gesture) =>
        System.Text.RegularExpressions.Regex.Replace(gesture, @"(^|\+)D([0-9])$", "$1$2");

    /// <summary>A gesture as typed ("ctrl + shift + 1") in the stored form ("Ctrl+Shift+D1"); empty stays empty.</summary>
    public static string StoredGesture(string? text)
    {
        var parts = (text ?? string.Empty).Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return string.Empty;
        }
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            parts[i] = part.Length == 1 && char.IsAsciiDigit(part[0]) ? "D" + part
                : part.Length > 0 ? char.ToUpperInvariant(part[0]) + part[1..] : part;
        }
        return string.Join('+', parts);
    }

    public string? GestureFor(string command) =>
        _bindings.FirstOrDefault(b => string.Equals(b.Command, command, StringComparison.OrdinalIgnoreCase)).Text;

    /// <summary>Text for a key press ("Ctrl+Shift+K"), used by the hotkey capture dialog.</summary>
    public static string? Describe(Key key, KeyModifiers modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None)
        {
            return null;
        }
        return new KeyGesture(key, modifiers).ToString();
    }
}
