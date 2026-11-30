using System.Globalization;
using System.Text.RegularExpressions;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Ai;

/// <summary>What the assistant was asked to do (user's request, 29 November 2026; the main window's assistant template).</summary>
public enum AssistantIntent
{
    Unknown,
    Answer,
    Help,
    Select,
    Go,
    Sort,
    View,
    Biggest,
    Space,
    OldVersions,
    Compare,
    NewFolder,
    Delete,
    Move,
    Copy,
    Zip,
    Rename,
    Undo,
}

/// <summary>How the files of a request are told apart; all set conditions must hold. Empty: no condition.</summary>
public sealed record FileCriteria
{
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>A word for the kinds named ("Installers, Archives"), shown instead of the extensions.</summary>
    public string? KindName { get; init; }

    public string? NameContains { get; init; }

    public long? MinSize { get; init; }

    public long? MaxSize { get; init; }

    public int? OlderThanDays { get; init; }

    public int? NewerThanDays { get; init; }

    public int? BeforeYear { get; init; }

    public int? InYear { get; init; }

    public bool IsEmpty => Extensions.Count == 0 && NameContains is null && MinSize is null && MaxSize is null
        && OlderThanDays is null && NewerThanDays is null && BeforeYear is null && InYear is null;

    /// <summary>Whether a file (folders only with a name condition) meets every condition.</summary>
    public bool Matches(VfsEntry entry, DateTime now)
    {
        if (entry.IsDirectory && NameContains is null)
        {
            return false;
        }
        if (Extensions.Count > 0 && (entry.IsDirectory || !Extensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }
        var age = (now - entry.LastWriteTime).TotalDays;
        return (NameContains is null || entry.Name.Contains(NameContains, StringComparison.OrdinalIgnoreCase))
            && (MinSize is null || entry.Size >= MinSize)
            && (MaxSize is null || entry.Size <= MaxSize)
            && (OlderThanDays is null || age >= OlderThanDays)
            && (NewerThanDays is null || age <= NewerThanDays)
            && (BeforeYear is null || entry.LastWriteTime.Year < BeforeYear)
            && (InYear is null || entry.LastWriteTime.Year == InYear);
    }

    /// <summary>One English phrase per condition (translated on the screen), with the key of the condition to remove it.</summary>
    public IReadOnlyList<(string Key, string Text)> Describe(Func<long, string> size)
    {
        var list = new List<(string, string)>();
        if (Extensions.Count > 0)
        {
            list.Add(("ext", "Type: " + (KindName ?? string.Join(", ", Extensions))));
        }
        if (NameContains is not null)
        {
            list.Add(("name", $"Name contains “{NameContains}”"));
        }
        if (MinSize is { } min)
        {
            list.Add(("min", "Larger than " + size(min)));
        }
        if (MaxSize is { } max)
        {
            list.Add(("max", "Smaller than " + size(max)));
        }
        if (OlderThanDays is { } older)
        {
            list.Add(("older", "Older than " + Days(older)));
        }
        if (NewerThanDays is { } newer)
        {
            list.Add(("newer", "Last " + Days(newer)));
        }
        if (BeforeYear is { } before)
        {
            list.Add(("before", string.Create(CultureInfo.InvariantCulture, $"Before {before}")));
        }
        if (InYear is { } year)
        {
            list.Add(("year", string.Create(CultureInfo.InvariantCulture, $"From {year}")));
        }
        return list;
    }

    /// <summary>The criteria without the condition of <paramref name="key"/> (a chip's ×).</summary>
    public FileCriteria Without(string key) => key switch
    {
        "ext" => this with { Extensions = [], KindName = null },
        "name" => this with { NameContains = null },
        "min" => this with { MinSize = null },
        "max" => this with { MaxSize = null },
        "older" => this with { OlderThanDays = null },
        "newer" => this with { NewerThanDays = null },
        "before" => this with { BeforeYear = null },
        "year" => this with { InYear = null },
        _ => this,
    };

    private static string Days(int days) =>
        days % 365 == 0 ? Plural(days / 365, "year") : days % 30 == 0 ? Plural(days / 30, "month") : days % 7 == 0 ? Plural(days / 7, "week") : Plural(days, "day");

    private static string Plural(int n, string unit) => string.Create(CultureInfo.InvariantCulture, $"{n} {unit}{(n == 1 ? string.Empty : "s")}");
}

/// <summary>How the files of a rename get their new names.</summary>
public enum AssistantRename
{
    None,
    Replace,
    DatePrefix,
    Lower,
    Upper,
}

/// <summary>
/// The assistant's understanding of a request: what to do, on which files (criteria or the selection), where, and a
/// short reply in the user's language. The program does the work itself: it matches the files, shows them and waits.
/// </summary>
public sealed record AssistantPlan
{
    public AssistantIntent Intent { get; init; }

    /// <summary>A short message to show (for <see cref="AssistantIntent.Answer"/> the answer itself).</summary>
    public string Reply { get; init; } = string.Empty;

    public FileCriteria Criteria { get; init; } = new();

    /// <summary>The panel's selection is meant ("the selected files", "these").</summary>
    public bool UseSelection { get; init; }

    /// <summary>The folder to work in: null = the active panel's, "other" = the other panel's, else a path as typed.</summary>
    public string? Source { get; init; }

    /// <summary>Where files go (copy / move) or where to go: null, "other" or a path.</summary>
    public string? Destination { get; init; }

    public string? SortBy { get; init; }

    public string? View { get; init; }

    /// <summary>A new folder's name, or the archive's name for a zip.</summary>
    public string? Name { get; init; }

    public AssistantRename Rename { get; init; }

    public string? RenameFind { get; init; }

    public string? RenameReplace { get; init; }

    /// <summary>Whether the plan changes files (asks first, can be undone).</summary>
    public bool ChangesFiles => Intent is AssistantIntent.NewFolder or AssistantIntent.Delete or AssistantIntent.Move or AssistantIntent.Copy
        or AssistantIntent.Zip or AssistantIntent.Rename;

    /// <summary>Changes that can lose or replace data (asked even when the user chose to be asked only for those).</summary>
    public bool IsRisky => Intent is AssistantIntent.Delete or AssistantIntent.Move;
}

/// <summary>Helpers of the assistant's answers that need no screen: older versions of the same program.</summary>
public static partial class AssistantFiles
{
    [GeneratedRegex(@"^[A-Za-z]+")]
    private static partial Regex Leading();

    private static readonly string[] s_programs = ["exe", "msi", "zip", "rar", "7z", "msix", "dmg", "pkg", "deb", "rpm", "appimage"];

    /// <summary>
    /// Installers and archives grouped by the letters their names start with (at least 3); groups of two or more, the
    /// newest first: the rest are the older versions.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<VfsEntry>> OldVersionGroups(IEnumerable<VfsEntry> entries) =>
        [.. entries.Where(e => !e.IsDirectory && s_programs.Contains(e.Extension, StringComparer.OrdinalIgnoreCase))
            .GroupBy(e => Leading().Match(e.Name).Value.ToLowerInvariant())
            .Where(g => g.Key.Length >= 3 && g.Count() > 1)
            .Select(g => (IReadOnlyList<VfsEntry>)[.. g.OrderByDescending(e => e.LastWriteTime)])
            .OrderByDescending(g => g.Skip(1).Sum(e => e.Size))];

    /// <summary>The new name of a file for a rename plan.</summary>
    public static string NewName(VfsEntry entry, AssistantPlan plan)
    {
        var dot = entry.IsDirectory ? -1 : entry.Name.LastIndexOf('.');
        var (name, extension) = dot > 0 ? (entry.Name[..dot], entry.Name[dot..]) : (entry.Name, string.Empty);
        return plan.Rename switch
        {
            AssistantRename.Replace when !string.IsNullOrEmpty(plan.RenameFind) => name.Replace(plan.RenameFind, plan.RenameReplace ?? string.Empty, StringComparison.Ordinal) + extension,
            AssistantRename.DatePrefix => entry.LastWriteTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + entry.Name,
            AssistantRename.Lower => entry.Name.ToLowerInvariant(),
            AssistantRename.Upper => name.ToUpperInvariant() + extension,
            _ => entry.Name,
        };
    }
}
