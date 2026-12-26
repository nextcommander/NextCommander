namespace NextCommander.Core.Documents;

/// <summary>
/// Page ranges as people write them (the PDF tools): "1-3, 5, 8-" (the last page when the end is left out, "-4" from
/// the first), 1-based; "all" or nothing: every page.
/// </summary>
public static class PdfPages
{
    /// <summary>Each part of the text as its own list of 0-based pages (split makes a file of each); an error says what is wrong.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> ParseGroups(string? text, int pageCount, out string? error) =>
        [.. Ranges(text, pageCount, out error).Select(r => (IReadOnlyList<int>)[.. Enumerable.Range(r.From - 1, r.To - r.From + 1)])];

    /// <summary>What is wrong with the text whatever the page count (the pages of each file are checked when it runs); null: nothing.</summary>
    public static string? SyntaxProblem(string? text)
    {
        Ranges(text, int.MaxValue, out var error);
        return error;
    }

    /// <summary>The parts as 1-based ranges, not expanded.</summary>
    private static List<(int From, int To)> Ranges(string? text, int pageCount, out string? error)
    {
        error = null;
        var ranges = new List<(int, int)>();
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            if (pageCount > 0)
            {
                ranges.Add((1, pageCount));
            }
            return ranges;
        }
        foreach (var raw in trimmed.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var dash = raw.IndexOf('-', StringComparison.Ordinal);
            var fromText = dash < 0 ? raw : raw[..dash].Trim();
            var toText = dash < 0 ? raw : raw[(dash + 1)..].Trim();
            if (!TryPage(fromText, 1, out var from) || !TryPage(toText, pageCount, out var to))
            {
                error = $"\"{raw}\" is not a page or a range of pages.";
                return [];
            }
            if (from < 1 || to > pageCount || from > to)
            {
                error = pageCount == int.MaxValue ? $"\"{raw}\" is not a page or a range of pages." : $"\"{raw}\" is outside the pages 1-{pageCount}.";
                return [];
            }
            ranges.Add((from, to));
        }
        if (ranges.Count == 0)
        {
            error = "Name the pages, e.g. 1-3, 5, 8-.";
        }
        return ranges;
    }

    /// <summary>Every page the text names, once each, in order.</summary>
    public static IReadOnlyList<int> Parse(string? text, int pageCount, out string? error) =>
        [.. ParseGroups(text, pageCount, out error).SelectMany(g => g).Distinct().Order()];

    /// <summary>
    /// The text for chosen 0-based pages as people write it ("1-3, 5, 8"): pages that follow each other as one range
    /// (the page picker's box; a split makes one file of each range).
    /// </summary>
    public static string Text(IEnumerable<int> pages)
    {
        var sorted = pages.Distinct().Order().ToList();
        var parts = new List<string>();
        for (var i = 0; i < sorted.Count;)
        {
            var end = i;
            while (end + 1 < sorted.Count && sorted[end + 1] == sorted[end] + 1)
            {
                end++;
            }
            parts.Add(end == i ? Describe([sorted[i]]) : Describe([sorted[i], sorted[end]]));
            i = end + 1;
        }
        return string.Join(", ", parts);
    }

    /// <summary>"3" or "2-5" for a list of 1-based pages that follow each other (a split file's name).</summary>
    public static string Describe(IReadOnlyList<int> pages) =>
        pages.Count == 1 ? $"{pages[0] + 1}" : $"{pages[0] + 1}-{pages[^1] + 1}";

    private static bool TryPage(string text, int whenEmpty, out int page)
    {
        if (text.Length == 0)
        {
            page = whenEmpty;
            return true;
        }
        return int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out page);
    }
}
