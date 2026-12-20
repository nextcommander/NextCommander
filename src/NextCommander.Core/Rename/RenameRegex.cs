using System.Text.RegularExpressions;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Rename;

/// <summary>A piece of a name for the regex preview: <see cref="Group"/> -1 outside a match, 0 matched outside a group, n the n-th group.</summary>
public readonly record struct RegexRun(string Text, int Group)
{
    public bool Matched => Group >= 0;
}

/// <summary>A capture group of a pattern: its place in the legend (1, 2 …), the regex group number and how a replacement names it.</summary>
public sealed record RegexGroup(int Index, int Number, string Label);

/// <summary>What a group of the pattern captured in one name (null: the group took no part in the match).</summary>
public sealed record RegexCapture(RegexGroup Group, string? Value);

/// <summary>
/// The live regex helper of the multi-rename tool: the pattern checked, the matched parts and capture groups of a name as
/// runs for the preview, and what each group captured for the legend.
/// </summary>
public static class RenameRegex
{
    /// <summary>The time a pattern may take on one name.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The pattern's options: without case, by the invariant culture (under Turkish "img" did not match "IMG": the lower
    /// case of I is ı there; found on a Turkish Windows, 20 December 2026).
    /// </summary>
    public static RegexOptions OptionsFor(bool caseSensitive) =>
        caseSensitive ? RegexOptions.CultureInvariant : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The regex of <paramref name="options"/>, or null when the search is not a regex.</summary>
    /// <exception cref="ArgumentException">Invalid pattern.</exception>
    public static Regex? Create(MultiRenameOptions options) =>
        options.SearchIsRegex && !string.IsNullOrEmpty(options.Search) ? new Regex(options.Search, OptionsFor(options.SearchCaseSensitive), Timeout) : null;

    /// <summary>Parses a pattern; <paramref name="error"/> is the parser's message when it is not valid.</summary>
    public static bool TryCreate(string pattern, bool caseSensitive, out Regex? regex, out string? error)
    {
        try
        {
            regex = new Regex(pattern, OptionsFor(caseSensitive), Timeout);
            error = null;
            return true;
        }
        catch (ArgumentException ex)
        {
            regex = null;
            error = ex.Message;
            return false;
        }
    }

    /// <summary>The capture groups of the pattern in the order of their numbers ($1, $2 …, then the named ones as ${name}).</summary>
    public static IReadOnlyList<RegexGroup> Groups(Regex regex)
    {
        var groups = new List<RegexGroup>();
        foreach (var number in regex.GetGroupNumbers().Where(n => n > 0).Order())
        {
            var name = regex.GroupNameFromNumber(number);
            var label = name == number.ToString(System.Globalization.CultureInfo.InvariantCulture) ? "$" + name : "${" + name + "}";
            groups.Add(new RegexGroup(groups.Count + 1, number, label));
        }
        return groups;
    }

    /// <summary>
    /// <paramref name="text"/> cut into runs: outside a match, inside a match, inside a capture group (the innermost group
    /// wins where groups nest). With <paramref name="firstOnly"/> only the first match is marked, as the replacement does.
    /// </summary>
    public static IReadOnlyList<RegexRun> Runs(Regex regex, string text, bool firstOnly = false)
    {
        var marks = new int[text.Length];
        Array.Fill(marks, -1);
        var groups = Groups(regex);
        try
        {
            foreach (Match match in regex.Matches(text))
            {
                Array.Fill(marks, 0, match.Index, match.Length);
                // the widest groups first, so a group inside another paints over it
                var spans = groups.Select(g => (g.Index, Group: match.Groups[g.Number]))
                    .Where(s => s.Group.Success && s.Group.Length > 0)
                    .OrderByDescending(s => s.Group.Length).ThenBy(s => s.Index);
                foreach (var (index, group) in spans)
                {
                    Array.Fill(marks, index, group.Index, group.Length);
                }
                if (firstOnly)
                {
                    break;
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            Array.Fill(marks, -1);
        }
        var runs = new List<RegexRun>();
        var start = 0;
        for (var i = 1; i <= text.Length; i++)
        {
            if (i == text.Length || marks[i] != marks[start])
            {
                runs.Add(new RegexRun(text[start..i], marks[start]));
                start = i;
            }
        }
        return runs;
    }

    /// <summary>What every group captured in the first match in <paramref name="text"/>; empty when the pattern does not match.</summary>
    public static IReadOnlyList<RegexCapture> Captures(Regex regex, string text)
    {
        Match match;
        try
        {
            match = regex.Match(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return [];
        }
        if (!match.Success)
        {
            return [];
        }
        return [.. Groups(regex).Select(g => new RegexCapture(g, match.Groups[g.Number] is { Success: true } group ? group.Value : null))];
    }

    /// <summary>
    /// The part of an entry's current name the search runs on: the whole name with "Include extension" (or for folders and
    /// names without an extension), else the name without the extension.
    /// </summary>
    public static string SearchedText(VfsEntry entry, MultiRenameOptions options) =>
        options.SearchIncludesExtension || entry.IsDirectory || entry.Extension.Length == 0 ? entry.Name : entry.BaseName;
}
