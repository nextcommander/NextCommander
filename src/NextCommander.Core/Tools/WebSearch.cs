namespace NextCommander.Core.Tools;

/// <summary>A web search engine the Lister offers for the selected text.</summary>
/// <param name="Name">The engine's name, shown as it is (not translated).</param>
/// <param name="QueryUrl">The address with <c>{0}</c> where the escaped words go.</param>
public sealed record WebSearchEngine(string Name, string QueryUrl);

/// <summary>
/// Searching the web for a text (user's request, 1 December 2026: the Lister's right-click menu with Google, Bing and
/// Yandex). Only the address is built here; the system's browser opens it.
/// </summary>
public static class WebSearch
{
    /// <summary>Longest text searched; a longer selection is cut at a whole word.</summary>
    public const int MaxQueryLength = 200;

    public static IReadOnlyList<WebSearchEngine> Engines { get; } =
    [
        new("Google", "https://www.google.com/search?q={0}"),
        new("Bing", "https://www.bing.com/search?q={0}"),
        new("Yandex", "https://yandex.com/search/?text={0}"),
    ];

    /// <summary>The text as one line of words (line breaks, tabs and runs of spaces made one space), cut to <see cref="MaxQueryLength"/>; null when nothing is left.</summary>
    public static string? Query(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var words = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(w => !w.All(char.IsControl)));
        if (words.Length > MaxQueryLength)
        {
            var cut = words.LastIndexOf(' ', MaxQueryLength);
            words = words[..(cut > 0 ? cut : MaxQueryLength)];
        }
        return words.Length == 0 ? null : words;
    }

    /// <summary>The engine's address for the text; null when the text has no words.</summary>
    public static string? UrlFor(WebSearchEngine engine, string? text) =>
        Query(text) is { } query ? engine.QueryUrl.Replace("{0}", Uri.EscapeDataString(query), StringComparison.Ordinal) : null;
}
