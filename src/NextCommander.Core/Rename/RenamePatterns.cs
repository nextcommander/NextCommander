namespace NextCommander.Core.Rename;

/// <summary>
/// A ready-made regex of the multi-rename tool's Patterns menu: it fills Find and Replace (and turns Regex on); a pattern
/// that needs the counter also sets the name mask and the counter's digits.
/// </summary>
/// <param name="Id">Stable id; the menu icon is <c>rename.pattern.&lt;id&gt;</c>.</param>
/// <param name="Title">The menu text (English, translated at run time).</param>
/// <param name="Search">The regex.</param>
/// <param name="Replace">The replacement.</param>
public sealed record RenamePattern(string Id, string Title, string Search, string Replace)
{
    /// <summary>The name mask the pattern needs, or null to keep the window's.</summary>
    public string? NameMask { get; init; }

    /// <summary>The counter's digits the pattern needs, or null to keep the window's.</summary>
    public int? CounterDigits { get; init; }

    /// <summary>The menu icon's key.</summary>
    public string IconKey => "rename.pattern." + Id;

    /// <summary><paramref name="options"/> with this pattern applied (a copy; the other settings kept).</summary>
    public MultiRenameOptions ApplyTo(MultiRenameOptions options)
    {
        var result = options.Clone();
        result.Search = Search;
        result.Replace = Replace;
        result.SearchIsRegex = true;
        result.ReplaceFirstOnly = false;
        if (NameMask is not null)
        {
            result.NameMask = NameMask;
            result.CounterStart = 1;
            result.CounterStep = 1;
        }
        if (CounterDigits is { } digits)
        {
            result.CounterDigits = digits;
        }
        return result;
    }
}

/// <summary>The ready-made patterns of the multi-rename tool (user's request, 20 December 2026).</summary>
public static class RenamePatterns
{
    public static IReadOnlyList<RenamePattern> All { get; } =
    [
        new("date", "Date 2026-12-20 → 20.12.2026", @"(\d{4})-(\d{2})-(\d{2})", "$3.$2.$1"),
        new("photo", "IMG_1234 → photo 1234", @"^(?:IMG|DSC|PXL)[_-]?(\d+)", "photo $1"),
        new("swap", "Artist - Title → Title - Artist", @"^(?<artist>.+?) - (?<title>.+)$", "${title} - ${artist}"),
        new("brackets", "Remove text in (parentheses) and [brackets]", @"\s*(?:\([^)]*\)|\[[^\]]*\])", string.Empty),
        new("spaces", "Spaces and underscores → one space", @"[\s_]+", " "),
        // a replacement cannot pad a number with zeros: the counter numbers the files again in the list's order
        new("number", "Leading number → counter 001, 002 …", @"^(\d+) \d+[\s._-]*", "$1 ") { NameMask = "[C] [N]", CounterDigits = 3 },
        new("copymark", "Remove copy marks like \" (2)\" at the end", @"\s*\(\d+\)$", string.Empty),
        new("camel", "camelCase → separate words", @"(?-i)(?<=\p{Ll})(?=\p{Lu})", " "),
    ];
}
