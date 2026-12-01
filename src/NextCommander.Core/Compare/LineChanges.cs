namespace NextCommander.Core.Compare;

/// <summary>How a line of the edited text differs from the saved one.</summary>
public enum LineChange
{
    Added,
    Changed,

    /// <summary>Saved lines were deleted just above this line (or below it, at the end of the text).</summary>
    DeletedAbove,
}

/// <summary>
/// The editor's change markers (user's request, 1 December 2026): which lines of the text being edited were added or
/// changed since the last save, and where lines were deleted; from the same diff as the compare window.
/// </summary>
public sealed class LineChanges
{
    private readonly Dictionary<int, LineChange> _lines;

    private LineChanges(Dictionary<int, LineChange> lines, IReadOnlyList<int> starts)
    {
        _lines = lines;
        Starts = starts;
    }

    public static LineChanges None { get; } = new([], []);

    /// <summary>The marks by line number (1-based) of the edited text.</summary>
    public IReadOnlyDictionary<int, LineChange> Lines => _lines;

    /// <summary>The first line (1-based) of each change, in order: where next / previous change goes.</summary>
    public IReadOnlyList<int> Starts { get; }

    public int Count => Starts.Count;

    public LineChange? Of(int line) => _lines.TryGetValue(line, out var change) ? change : null;

    /// <summary>The changes of <paramref name="current"/> against <paramref name="saved"/>.</summary>
    public static LineChanges Of(IReadOnlyList<string> saved, IReadOnlyList<string> current)
    {
        var hunks = TextDiff.Hunks(saved, current, new DiffOptions { MatchSimilarLines = false });
        if (hunks.Count == 0)
        {
            return None;
        }
        var lines = new Dictionary<int, LineChange>();
        var starts = new List<int>();
        foreach (var hunk in hunks)
        {
            if (hunk.RightCount == 0)
            {
                // deleted: the mark goes on the line after the gap (or the last line when the gap is at the end)
                var line = Math.Clamp(hunk.RightStart + 1, 1, Math.Max(1, current.Count));
                lines.TryAdd(line, LineChange.DeletedAbove);
                starts.Add(line);
                continue;
            }
            var kind = hunk.LeftCount == 0 ? LineChange.Added : LineChange.Changed;
            for (var i = 0; i < hunk.RightCount; i++)
            {
                lines[hunk.RightStart + i + 1] = kind;
            }
            starts.Add(hunk.RightStart + 1);
        }
        return new LineChanges(lines, starts);
    }

    /// <summary>The start of the next change after <paramref name="line"/> (round to the first), null when there is none.</summary>
    public int? Next(int line) => Starts.Count == 0 ? null : Starts.FirstOrDefault(s => s > line, Starts[0]);

    /// <summary>The start of the previous change before <paramref name="line"/> (round to the last), null when there is none.</summary>
    public int? Previous(int line) => Starts.Count == 0 ? null : Starts.LastOrDefault(s => s < line, Starts[^1]);
}
