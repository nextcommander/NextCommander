namespace NextCommander.Core.Config;

/// <summary>
/// The items of the macOS look's toolbar (user's request, 20 December 2026: "Customize toolbar" as in Finder, from a
/// chosen list): <see cref="AppSettings.MacToolbarItems"/> holds their ids in order, empty = <see cref="Default"/>. The
/// start of the bar (sidebar, back / forward, the folder's name) stays where it is; the items follow it at the right.
/// </summary>
public static class MacToolbarLayout
{
    /// <summary>The view modes and Quick View (one item, as Finder's View).</summary>
    public const string Views = "views";

    /// <summary>The filter box of the active panel.</summary>
    public const string Search = "search";

    /// <summary>A gap: it also ends a group of buttons; the only item that can be there more than once.</summary>
    public const string Space = "space";

    /// <summary>Every item that can be in the bar, in the order the customize window lists them.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Views,
        "nc_List", "nc_Edit", "nc_Copy", "nc_RenMov", "nc_MkDir", "nc_Delete",
        "nc_ToggleTerminal", "nc_SwitchHidSys",
        Search,
        "nc_ToggleAssistant", "nc_CommandPalette",
        "nc_Share", "nc_QuickOpen", "nc_ClipboardHistory", "nc_SearchFor", "nc_OpenNewTab", "nc_SyncDirs", "nc_DiskCleanup", "nc_SyncChangeDir",
        Space,
    ];

    /// <summary>The bar as it was before it could be changed.</summary>
    public static IReadOnlyList<string> Default { get; } =
    [
        Views, Space,
        "nc_List", "nc_Edit", "nc_Copy", "nc_RenMov", "nc_MkDir", "nc_Delete", Space,
        "nc_ToggleTerminal", "nc_SwitchHidSys", Space,
        Search, Space,
        "nc_ToggleAssistant", Space,
        "nc_CommandPalette",
    ];

    /// <summary>The bar's items by the settings (the default set while none are kept).</summary>
    public static List<string> Of(AppSettings settings) =>
        settings.MacToolbarItems.Count == 0 ? [.. Default] : Normalize(settings.MacToolbarItems);

    /// <summary>Known items only, each once (spaces excepted), in their order.</summary>
    public static List<string> Normalize(IEnumerable<string> items)
    {
        var result = new List<string>();
        foreach (var item in items)
        {
            if (!All.Contains(item) || (item != Space && result.Contains(item)))
            {
                continue;
            }
            result.Add(item);
        }
        return result;
    }

    /// <summary>Keeps the items in the settings (the default set as an empty list, so a later default follows).</summary>
    public static void Set(AppSettings settings, IEnumerable<string> items)
    {
        var list = Normalize(items);
        settings.MacToolbarItems = list.SequenceEqual(Default) ? [] : list;
    }

    /// <summary>The items not in the bar that can be added (a space always).</summary>
    public static List<string> Available(IEnumerable<string> shown)
    {
        var used = shown.ToHashSet();
        return [.. All.Where(i => i == Space || !used.Contains(i))];
    }
}
