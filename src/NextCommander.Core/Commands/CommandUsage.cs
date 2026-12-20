namespace NextCommander.Core.Commands;

/// <summary>How often a command was run by the user and when last (<see cref="Config.AppSettings.CommandUsage"/>).</summary>
public sealed class CommandUse
{
    public int Count { get; set; }

    public DateTime Last { get; set; }
}

/// <summary>
/// The commands the user runs (user's request, 20 December 2026): counted for the command palette's "Recently used" and
/// "Frequently used" and for the shortcut suggestions. Only commands no other command started, without a parameter, and
/// not the moves of the cursor and the focus that would swamp the list (<see cref="Counts"/>).
/// </summary>
public static class CommandUsage
{
    /// <summary>The most commands kept; beyond it the least used (then the oldest) go.</summary>
    public const int MaxEntries = 200;

    /// <summary>Runs after which a command without a shortcut is offered one.</summary>
    public const int HintAfter = 10;

    /// <summary>Commands not counted: cursor, focus and tab moves, the palette itself, the hint's own commands.</summary>
    private static readonly HashSet<string> s_ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "nc_CommandPalette", "nc_FocusSide", "nc_FocusName", "nc_MarkNames", "nc_CdTree", "nc_GoToParent", "nc_GoBack",
        "nc_GoForward", "nc_SwitchToNextTab", "nc_SwitchToPreviousTab", "nc_ShowMainMenu", "nc_FocusButtonBar",
        "nc_ClearQuickFilter", "nc_SwitchWorkspaceTab", "nc_AssignShortcut", "nc_DismissShortcutHint",
        "nc_SrcActivateTab1", "nc_SrcActivateTab2", "nc_SrcActivateTab3", "nc_SrcActivateTab4", "nc_SrcActivateTab5",
        "nc_SrcActivateTab6", "nc_SrcActivateTab7", "nc_SrcActivateTab8", "nc_SrcActivateTab9",
    };

    /// <summary>Whether a run of this command is counted.</summary>
    public static bool Counts(string name, string? parameter) =>
        string.IsNullOrWhiteSpace(parameter) && !string.IsNullOrWhiteSpace(name) && !s_ignored.Contains(name);

    /// <summary>Counts one run (when <see cref="Counts"/>); the entry after it, or null when not counted.</summary>
    public static CommandUse? Record(Dictionary<string, CommandUse> usage, string name, string? parameter, DateTime now)
    {
        if (!Counts(name, parameter))
        {
            return null;
        }
        if (!usage.TryGetValue(name, out var use))
        {
            use = new CommandUse();
            usage[name] = use;
        }
        use.Count++;
        use.Last = now;
        if (usage.Count > MaxEntries)
        {
            foreach (var key in usage.Where(u => !ReferenceEquals(u.Value, use))
                .OrderBy(u => u.Value.Count).ThenBy(u => u.Value.Last).Take(usage.Count - MaxEntries).Select(u => u.Key).ToList())
            {
                usage.Remove(key);
            }
        }
        return use;
    }

    /// <summary>The count of a command (0: never run).</summary>
    public static int CountOf(IReadOnlyDictionary<string, CommandUse>? usage, string name) =>
        usage is not null && usage.TryGetValue(name, out var use) ? use.Count : 0;

    /// <summary>The most used commands, the most first (equal counts: the latest first); at least <paramref name="minimum"/> runs.</summary>
    public static IReadOnlyList<string> Frequent(IReadOnlyDictionary<string, CommandUse> usage, int count, int minimum = 2) =>
        [.. usage.Where(u => u.Value.Count >= minimum).OrderByDescending(u => u.Value.Count).ThenByDescending(u => u.Value.Last)
            .Take(count).Select(u => u.Key)];

    /// <summary>
    /// Whether a command just run should be offered a shortcut: run <paramref name="after"/> times or more (the setting,
    /// <see cref="HintAfter"/> by default), without a key,
    /// and not declined before.
    /// </summary>
    public static bool WantsShortcut(CommandUse? use, bool hasKey, IEnumerable<string> declined, string name, int after = HintAfter) =>
        use is { } u && u.Count >= Math.Max(1, after) && !hasKey && !declined.Contains(name, StringComparer.OrdinalIgnoreCase);
}
