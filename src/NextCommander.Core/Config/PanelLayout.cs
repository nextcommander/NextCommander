namespace NextCommander.Core.Config;

/// <summary>How a side of a <see cref="PanelLayout"/> shows its file panels.</summary>
public enum LayoutSplit
{
    None,
    SideBySide,
    Stacked,
}

/// <summary>
/// A panel layout (user's request, 20 December 2026): how the panels are arranged, without their folders (those are a
/// <see cref="Workspace"/>'s): one panel or two, their widths, side by side or one above the other, each side split, the
/// Quick View and the folder tree. The built-in ones open with Ctrl+Alt+1 … 6; the user's own are saved under a name.
/// </summary>
public sealed class PanelLayout
{
    /// <summary>A built-in layout's id ("two", "one" …); empty for the user's own.</summary>
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>The active panel at the window's full width.</summary>
    public bool SinglePanel { get; set; }

    /// <summary>The left (upper) panel's share of the width (height), in percent.</summary>
    public double LeftPercent { get; set; } = 50;

    /// <summary>The panels one above the other.</summary>
    public bool Vertical { get; set; }

    public LayoutSplit LeftSplit { get; set; }

    public LayoutSplit RightSplit { get; set; }

    /// <summary>The first panel's share of a split side, in percent (the splitter between the two).</summary>
    public double LeftSplitPercent { get; set; } = 50;

    public double RightSplitPercent { get; set; } = 50;

    public bool QuickView { get; set; }

    public bool TreePane { get; set; }

    /// <summary>The key that opens it ("Ctrl+Alt+7"); empty: none (the built-in ones have theirs in the key map).</summary>
    public string Hotkey { get; set; } = string.Empty;

    /// <summary>The command line that opens a layout (keys, buttons, the command line).</summary>
    public static string CommandFor(PanelLayout layout) => "nc_PanelLayout " + (layout.Id.Length > 0 ? layout.Id : layout.Name);

    /// <summary>The layouts that come with the program, in their keys' order (Ctrl+Alt+1 …).</summary>
    public static IReadOnlyList<PanelLayout> BuiltIn { get; } =
    [
        new() { Id = "two", Name = "Two panels" },
        new() { Id = "one", Name = "One panel", SinglePanel = true },
        new() { Id = "stacked", Name = "One above the other", Vertical = true },
        new() { Id = "four", Name = "Four panels", LeftSplit = LayoutSplit.Stacked, RightSplit = LayoutSplit.Stacked },
        new() { Id = "quickview", Name = "With Quick View", QuickView = true },
        new() { Id = "tree", Name = "With the folder tree", TreePane = true },
    ];

    /// <summary>A built-in layout by its id or English name, else the user's by name (case does not matter).</summary>
    public static PanelLayout? Find(IEnumerable<PanelLayout> own, string? idOrName)
    {
        var key = idOrName?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }
        return BuiltIn.FirstOrDefault(l => key.Equals(l.Id, StringComparison.OrdinalIgnoreCase) || key.Equals(l.Name, StringComparison.OrdinalIgnoreCase))
            ?? own.FirstOrDefault(l => key.Equals(l.Name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What is wrong with a name for the user's own layout, or null (it must not be a built-in one's).</summary>
    public static string? NameProblem(string? name) =>
        Workspace.NameProblem(name)
        ?? (BuiltIn.Any(l => l.Id.Equals(name!.Trim(), StringComparison.OrdinalIgnoreCase) || l.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
            ? "A layout of the program has this name."
            : null);

    /// <summary>A copy under another name (saving the current layout).</summary>
    public PanelLayout Named(string name) => new()
    {
        Name = name,
        SinglePanel = SinglePanel,
        LeftPercent = LeftPercent,
        Vertical = Vertical,
        LeftSplit = LeftSplit,
        RightSplit = RightSplit,
        LeftSplitPercent = LeftSplitPercent,
        RightSplitPercent = RightSplitPercent,
        QuickView = QuickView,
        TreePane = TreePane,
        Hotkey = Hotkey,
    };
}
