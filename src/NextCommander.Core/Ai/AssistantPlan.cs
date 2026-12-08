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
    /// <summary>How to do something in NextCommander: answered from the user guides (<see cref="AssistantPlan.Topic"/>).</summary>
    HowTo,
    /// <summary>Put a folder's files into subfolders (the AI is asked for the folders next: <see cref="AiTasks.OrganizeFolder"/>).</summary>
    Organize,
}

/// <summary>Which files of those matching are kept: the largest, the newest ... (<see cref="FileCriteria.PickCount"/> of them).</summary>
public enum FilePick
{
    None,
    Largest,
    Smallest,
    Newest,
    Oldest,
}

/// <summary>Which date the age / year conditions and the newest / oldest pick look at.</summary>
public enum FileDateField
{
    Modified,

    /// <summary>The creation time; a file without one (some servers) is judged by its last change.</summary>
    Created,
}

/// <summary>How the files of a request are told apart; all set conditions must hold. Empty: no condition.</summary>
public sealed record FileCriteria
{
    /// <summary>The date of <see cref="OlderThanDays"/>, <see cref="NewerThanDays"/>, the years and the newest / oldest pick.</summary>
    public FileDateField DateField { get; init; }

    /// <summary>Exact names (a file named earlier in the conversation: "copy that file").</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>Only the largest / smallest / newest / oldest of the files that match ("the biggest file").</summary>
    public FilePick Pick { get; init; }

    /// <summary>How many files <see cref="Pick"/> keeps (1 when not said).</summary>
    public int PickCount { get; init; } = 1;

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

    public bool IsEmpty => Names.Count == 0 && Pick == FilePick.None && Extensions.Count == 0 && NameContains is null && MinSize is null && MaxSize is null
        && OlderThanDays is null && NewerThanDays is null && BeforeYear is null && InYear is null;

    /// <summary>
    /// Whether a file (folders only with a name condition) meets every condition; <see cref="Pick"/> is not one of them:
    /// <see cref="Apply"/> keeps the largest / newest ... of the matching files.
    /// </summary>
    public bool Matches(VfsEntry entry, DateTime now)
    {
        if (entry.IsDirectory && NameContains is null && Names.Count == 0)
        {
            return false;
        }
        if (Names.Count > 0 && !Names.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }
        if (Extensions.Count > 0 && (entry.IsDirectory || !Extensions.Contains(entry.Extension, StringComparer.OrdinalIgnoreCase)))
        {
            return false;
        }
        var date = DateOf(entry);
        var age = (now - date).TotalDays;
        return (NameContains is null || entry.Name.Contains(NameContains, StringComparison.OrdinalIgnoreCase))
            && (MinSize is null || entry.Size >= MinSize)
            && (MaxSize is null || entry.Size <= MaxSize)
            && (OlderThanDays is null || age >= OlderThanDays)
            && (NewerThanDays is null || age <= NewerThanDays)
            && (BeforeYear is null || date.Year < BeforeYear)
            && (InYear is null || date.Year == InYear);
    }

    /// <summary>The date the conditions look at: the creation time with <see cref="FileDateField.Created"/> (else the last change).</summary>
    public DateTime DateOf(VfsEntry entry) => DateField == FileDateField.Created && entry.CreationTime is { } created ? created : entry.LastWriteTime;

    /// <summary>Whether a condition looks at dates (the creation time's note is shown only then).</summary>
    public bool UsesDates => OlderThanDays is not null || NewerThanDays is not null || BeforeYear is not null || InYear is not null
        || Pick is FilePick.Newest or FilePick.Oldest;

    /// <summary>The files of a folder that match, only the <see cref="PickCount"/> largest / smallest / newest / oldest with a <see cref="Pick"/>.</summary>
    public IReadOnlyList<VfsEntry> Apply(IEnumerable<VfsEntry> entries, DateTime now)
    {
        var matching = entries.Where(e => Matches(e, now) && (Pick == FilePick.None || !e.IsDirectory));
        var count = Math.Max(1, PickCount);
        return Pick switch
        {
            FilePick.Largest => [.. matching.OrderByDescending(e => e.Size).Take(count)],
            FilePick.Smallest => [.. matching.OrderBy(e => e.Size).Take(count)],
            FilePick.Newest => [.. matching.OrderByDescending(DateOf).Take(count)],
            FilePick.Oldest => [.. matching.OrderBy(DateOf).Take(count)],
            _ => [.. matching],
        };
    }

    /// <summary>One English phrase per condition (translated on the screen), with the key of the condition to remove it.</summary>
    public IReadOnlyList<(string Key, string Text)> Describe(Func<long, string> size)
    {
        var list = new List<(string, string)>();
        if (Pick != FilePick.None)
        {
            var one = PickCount <= 1;
            var n = PickCount.ToString(CultureInfo.InvariantCulture);
            list.Add(("pick", Pick switch
            {
                FilePick.Largest => one ? "The largest" : $"The {n} largest",
                FilePick.Smallest => one ? "The smallest" : $"The {n} smallest",
                FilePick.Newest => one ? "The newest" : $"The {n} newest",
                _ => one ? "The oldest" : $"The {n} oldest",
            }));
        }
        if (Names.Count > 0)
        {
            list.Add(("names", "Name: " + string.Join(", ", Names)));
        }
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
        if (DateField == FileDateField.Created && UsesDates)
        {
            list.Add(("created", "By creation date"));
        }
        return list;
    }

    /// <summary>The criteria without the condition of <paramref name="key"/> (a chip's ×).</summary>
    public FileCriteria Without(string key) => key switch
    {
        "pick" => this with { Pick = FilePick.None, PickCount = 1 },
        "names" => this with { Names = [] },
        "ext" => this with { Extensions = [], KindName = null },
        "name" => this with { NameContains = null },
        "min" => this with { MinSize = null },
        "max" => this with { MaxSize = null },
        "older" => this with { OlderThanDays = null },
        "newer" => this with { NewerThanDays = null },
        "before" => this with { BeforeYear = null },
        "year" => this with { InYear = null },
        "created" => this with { DateField = FileDateField.Modified },
        _ => this,
    };

    private static string Days(int days) =>
        days % 365 == 0 ? Plural(days / 365, "year") : days % 30 == 0 ? Plural(days / 30, "month") : days % 7 == 0 ? Plural(days / 7, "week") : Plural(days, "day");

    private static string Plural(int n, string unit) => string.Create(CultureInfo.InvariantCulture, $"{n} {unit}{(n == 1 ? string.Empty : "s")}");
}

/// <summary>
/// The files of a request as groups of conditions (user's request, 5 December 2026: "the pdf files of the last 3 days and
/// the dmg files over 15 MB"): a file is taken when it meets every condition of any group.
/// </summary>
public sealed record FileFilter
{
    public FileFilter()
    {
    }

    public FileFilter(params IEnumerable<FileCriteria> groups)
    {
        Groups = [.. groups.Where(g => !g.IsEmpty)];
    }

    public IReadOnlyList<FileCriteria> Groups { get; init; } = [];

    public bool IsEmpty => Groups.Count == 0;

    /// <summary>Whether any group looks at the creation time.</summary>
    public bool UsesCreationTime => Groups.Any(g => g.DateField == FileDateField.Created && g.UsesDates);

    /// <summary>The files of every group (each with its own pick), in the folder's order, each once.</summary>
    public IReadOnlyList<VfsEntry> Apply(IEnumerable<VfsEntry> entries, DateTime now)
    {
        var all = entries as IReadOnlyList<VfsEntry> ?? [.. entries];
        if (Groups.Count == 1)
        {
            return Groups[0].Apply(all, now);
        }
        var taken = Groups.SelectMany(g => g.Apply(all, now)).ToHashSet();
        return [.. all.Where(taken.Contains)];
    }

    /// <summary>Whether a file meets every condition of a group (picks left out: <see cref="Apply"/>).</summary>
    public bool Matches(VfsEntry entry, DateTime now) => Groups.Any(g => g.Matches(entry, now));

    /// <summary>The conditions per group (chips; "or" between the groups), keys "group:condition" for <see cref="Without"/>.</summary>
    public IReadOnlyList<IReadOnlyList<(string Key, string Text)>> Describe(Func<long, string> size) =>
        [.. Groups.Select((g, i) => (IReadOnlyList<(string, string)>)[.. g.Describe(size).Select(d => (string.Create(CultureInfo.InvariantCulture, $"{i}:{d.Key}"), d.Text))])];

    /// <summary>The filter without one condition (a chip's ×); a group left without conditions goes.</summary>
    public FileFilter Without(string key)
    {
        var colon = key.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0 || !int.TryParse(key.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= Groups.Count)
        {
            return this;
        }
        return new FileFilter(Groups.Select((g, i) => i == index ? g.Without(key[(colon + 1)..]) : g));
    }

    /// <summary>The same filter with every group's pick set (the biggest files of the request's kinds).</summary>
    public FileFilter WithPick(FilePick pick, int count) =>
        IsEmpty ? new FileFilter(new FileCriteria { Pick = pick, PickCount = count }) : new FileFilter(Groups.Select(g => g with { Pick = pick, PickCount = count }));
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

    /// <summary>The files by conditions: groups, any of which a file meets.</summary>
    public FileFilter Criteria { get; init; } = new();

    /// <summary>The panel's selection is meant ("the selected files", "these").</summary>
    public bool UseSelection { get; init; }

    /// <summary>The folder to work in: null = the active panel's, "other" = the other panel's, else a path as typed.</summary>
    public string? Source { get; init; }

    /// <summary>Where files go (copy / move) or where to go: null, "other", "same" (a copy beside it: "name (2).ext") or a path.</summary>
    public string? Destination { get; init; }

    public string? SortBy { get; init; }

    public string? View { get; init; }

    /// <summary>A new folder's name, or the archive's name for a zip.</summary>
    public string? Name { get; init; }

    public AssistantRename Rename { get; init; }

    public string? RenameFind { get; init; }

    public string? RenameReplace { get; init; }

    /// <summary>A how-to question: English words to look for in the user guides ("synchronize folders compare").</summary>
    public string? Topic { get; init; }

    /// <summary>Whether the plan changes files (asks first, can be undone).</summary>
    public bool ChangesFiles => Intent is AssistantIntent.NewFolder or AssistantIntent.Delete or AssistantIntent.Move or AssistantIntent.Copy
        or AssistantIntent.Zip or AssistantIntent.Rename or AssistantIntent.Organize;

    /// <summary>Changes that can lose or replace data (asked even when the user chose to be asked only for those).</summary>
    public bool IsRisky => Intent is AssistantIntent.Delete or AssistantIntent.Move or AssistantIntent.Organize;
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
