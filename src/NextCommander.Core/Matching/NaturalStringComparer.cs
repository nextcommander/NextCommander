using System.Globalization;

namespace NextCommander.Core.Matching;

/// <summary>A string comparer that also compares parts of strings without making new strings (sorting by name).</summary>
public interface ISpanComparer : IComparer<string>
{
    int Compare(ReadOnlySpan<char> x, ReadOnlySpan<char> y);
}

/// <summary>Case-insensitive "natural" order: file2 &lt; file10.</summary>
public sealed class NaturalStringComparer : ISpanComparer
{
    public static NaturalStringComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }
        if (x is null)
        {
            return -1;
        }
        if (y is null)
        {
            return 1;
        }
        return Compare(x.AsSpan(), y.AsSpan());
    }

    public int Compare(ReadOnlySpan<char> x, ReadOnlySpan<char> y)
    {
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (si < x.Length && x[si] == '0')
                {
                    si++;
                }
                while (sj < y.Length && y[sj] == '0')
                {
                    sj++;
                }
                var ei = si;
                var ej = sj;
                while (ei < x.Length && char.IsAsciiDigit(x[ei]))
                {
                    ei++;
                }
                while (ej < y.Length && char.IsAsciiDigit(y[ej]))
                {
                    ej++;
                }
                var lenDiff = (ei - si) - (ej - sj);
                if (lenDiff != 0)
                {
                    return lenDiff;
                }
                var cmp = x[si..ei].SequenceCompareTo(y[sj..ej]);
                if (cmp != 0)
                {
                    return cmp;
                }
                i = ei;
                j = ej;
                continue;
            }

            var cx = x[i];
            var cy = y[j];
            if (cx != cy)
            {
                int c;
                if (char.IsAscii(cx) && char.IsAscii(cy))
                {
                    // Fast path: ASCII case-insensitive (culture comparison per char is ~50x slower).
                    c = char.ToLowerInvariant(cx).CompareTo(char.ToLowerInvariant(cy));
                }
                else
                {
                    c = x.Slice(i, 1).CompareTo(y.Slice(j, 1), StringComparison.CurrentCultureIgnoreCase);
                }
                if (c != 0)
                {
                    return c;
                }
            }
            i++;
            j++;
        }
        var rest = (x.Length - i) - (y.Length - j);
        return rest != 0 ? rest : x.SequenceCompareTo(y);
    }
}

/// <summary>The other sort methods' comparers with the span compare.</summary>
public sealed class SpanStringComparer : ISpanComparer
{
    private readonly CompareInfo? _culture;

    private SpanStringComparer(CompareInfo? culture) => _culture = culture;

    /// <summary>Ordinal, ignoring case.</summary>
    public static SpanStringComparer OrdinalIgnoreCase { get; } = new(null);

    /// <summary>The culture's alphabetical order (accents considered), ignoring case.</summary>
    public static SpanStringComparer Culture(CultureInfo culture) => new(culture.CompareInfo);

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }
        if (x is null)
        {
            return -1;
        }
        return y is null ? 1 : Compare(x.AsSpan(), y.AsSpan());
    }

    public int Compare(ReadOnlySpan<char> x, ReadOnlySpan<char> y) => _culture is null
        ? x.CompareTo(y, StringComparison.OrdinalIgnoreCase)
        : _culture.Compare(x, y, CompareOptions.IgnoreCase);
}
