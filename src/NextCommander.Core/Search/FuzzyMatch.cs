namespace NextCommander.Core.Search;

/// <summary>
/// Quick open's matching (user's request, 19 December 2026): the letters typed in their order anywhere in a name
/// ("mwvm" finds MainWindowViewModel.cs). A whole name scores most, then its start, then a part of it, then letters
/// spread out; letters at word starts (after a separator or a lower → upper change) and in a row score more, a longer
/// name a little less. A query with "/" or "\" also needs its earlier parts, in order, in the folder's path.
/// </summary>
public static class FuzzyMatch
{
    private const int Exact = 10_000;
    private const int Prefix = 8_000;
    private const int Contains = 6_000;
    private const int Spread = 1_000;

    /// <summary>The query split into the name's part (the last one, spaces left out) and the folder parts before it.</summary>
    public readonly record struct Query(string Name, IReadOnlyList<string> Folders)
    {
        public bool IsEmpty => Name.Length == 0 && Folders.Count == 0;
    }

    public static Query Parse(string text)
    {
        var parts = text.Split(['/', '\\'], StringSplitOptions.TrimEntries);
        var name = parts[^1].Replace(" ", string.Empty, StringComparison.Ordinal);
        var folders = parts[..^1].Where(p => p.Length > 0).ToList();
        return new Query(name, folders);
    }

    /// <summary>The score of <paramref name="name"/> for the query's name part; null: no match.</summary>
    public static int? Score(string query, ReadOnlySpan<char> name)
    {
        if (query.Length == 0)
        {
            return 0;
        }
        if (query.Length > name.Length)
        {
            return null;
        }
        var lengthPenalty = Math.Min(name.Length, 500);
        if (name.Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            return Exact - lengthPenalty;
        }
        // the name without its extension equal to the query counts as whole too
        var dot = name.LastIndexOf('.');
        if (dot > 0 && name[..dot].Equals(query, StringComparison.OrdinalIgnoreCase))
        {
            return Exact - 1 - lengthPenalty;
        }
        if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
        {
            return Prefix - lengthPenalty;
        }
        var at = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (at > 0)
        {
            return Contains + (IsWordStart(name, at) ? 500 : 0) - Math.Min(at, 500) - lengthPenalty;
        }
        // letters in order
        var score = Spread;
        var previous = -2;
        var q = 0;
        for (var i = 0; i < name.Length && q < query.Length; i++)
        {
            if (char.ToLowerInvariant(name[i]) != char.ToLowerInvariant(query[q]))
            {
                continue;
            }
            if (i == previous + 1)
            {
                score += 30;
            }
            else if (previous >= 0)
            {
                score -= Math.Min(i - previous, 20);
            }
            if (IsWordStart(name, i))
            {
                score += 40;
            }
            previous = i;
            q++;
        }
        return q == query.Length ? Math.Max(1, score - lengthPenalty) : null;
    }

    /// <summary>The query's folder parts appear, in order, in <paramref name="folder"/> (case ignored).</summary>
    public static bool FoldersMatch(IReadOnlyList<string> folders, string folder)
    {
        var from = 0;
        foreach (var part in folders)
        {
            var at = folder.IndexOf(part, from, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                return false;
            }
            from = at + part.Length;
        }
        return true;
    }

    /// <summary>The score of a full path: its name by <see cref="Score"/>, its folder by the folder parts; null: no match.</summary>
    public static int? ScorePath(Query query, string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        var name = cut >= 0 ? trimmed.AsSpan(cut + 1) : trimmed.AsSpan();
        if (Score(query.Name, name) is not { } score)
        {
            return null;
        }
        return query.Folders.Count == 0 || FoldersMatch(query.Folders, cut >= 0 ? trimmed[..cut] : string.Empty) ? score : null;
    }

    private static bool IsWordStart(ReadOnlySpan<char> name, int i) =>
        i == 0 || !char.IsLetterOrDigit(name[i - 1]) || (char.IsUpper(name[i]) && char.IsLower(name[i - 1]));
}
