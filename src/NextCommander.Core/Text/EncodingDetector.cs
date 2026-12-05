using System.Globalization;
using System.Text;

namespace NextCommander.Core.Text;

/// <summary>A selectable text encoding (Lister / editor encoding menus).</summary>
public sealed record EncodingChoice(string Name, Encoding Encoding);

/// <summary>Guesses the encoding of text files from a sample (BOM, UTF-8 validity, UTF-16 zero patterns, legacy code page).</summary>
public static class EncodingDetector
{
    // The legacy code pages first: static fields are set in the order they are written, all before a static constructor's
    // body ran, and Choices below asks for Ansi (its "ANSI" entry was Latin-1 on a Turkish system while the provider was
    // registered in the static constructor; 6 December 2026).
    private static readonly bool s_codePages = RegisterCodePages();

    private static bool RegisterCodePages()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return true;
    }

    /// <summary>Makes sure the legacy code pages (1254, 866, KOI8-R...) are available.</summary>
    public static void EnsureCodePages() => _ = s_codePages;

    /// <summary>
    /// The ANSI code page of old files without a BOM (1254 for Turkish), Latin-1 as fallback: on Windows the system's own
    /// (its "language for non-Unicode programs"), elsewhere the culture's, by its region when its language gives the
    /// Western one (<see cref="RegionalCodePage"/>: en_TR reads 1254, not 1252).
    /// </summary>
    public static Encoding Ansi => (OperatingSystem.IsWindows() ? SystemAnsi() : null)
        ?? Get(RegionalCodePage(CultureInfo.CurrentCulture, t => t.ANSICodePage)) ?? Encoding.Latin1;

    /// <summary>The DOS/OEM code page (857 for Turkish), by the region like <see cref="Ansi"/>.</summary>
    public static Encoding Oem => Get(RegionalCodePage(CultureInfo.CurrentCulture, t => t.OEMCodePage)) ?? Encoding.Latin1;

    private const int WesternAnsi = 1252, WesternOem = 850, UsOem = 437;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string, bool), int> s_regional = new();

    /// <summary>
    /// The code page of a culture (<paramref name="of"/>: ANSI or OEM). When its language gives the Western one (an
    /// English or other Western language on a Turkish, Greek, Russian ... region: en_TR on a Mac), the one the languages of
    /// its region agree on (Turkey: 1254 / 857); the language's own otherwise, or when the region's languages differ.
    /// </summary>
    public static int RegionalCodePage(CultureInfo culture, Func<TextInfo, int> of)
    {
        var own = of(culture.TextInfo);
        if (own is not (WesternAnsi or WesternOem or UsOem) || culture.IsNeutralCulture || culture.Name.Length == 0)
        {
            return own;
        }
        var oem = own != WesternAnsi;
        return s_regional.GetOrAdd((culture.Name, oem), _ =>
        {
            string region;
            try
            {
                region = new RegionInfo(culture.Name).TwoLetterISORegionName;
            }
            catch (ArgumentException)
            {
                return own;
            }
            var pages = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
                .Where(c => c.Name.EndsWith("-" + region, StringComparison.OrdinalIgnoreCase))
                .Select(c => of(c.TextInfo))
                .Where(cp => cp is > 1 and not (WesternAnsi or WesternOem or UsOem))
                .Distinct().ToList();
            return pages.Count == 1 && Get(pages[0]) is not null ? pages[0] : own;
        });
    }

    /// <summary>Windows' active ANSI code page (null when it is UTF-8 or not known).</summary>
    private static Encoding? SystemAnsi()
    {
        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(0) is { CodePage: not (65001 or 0) } system ? system : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public static Encoding Utf8NoBom { get; } = new UTF8Encoding(false);

    public static IReadOnlyList<EncodingChoice> Choices { get; } = BuildChoices();

    private static List<EncodingChoice> BuildChoices()
    {
        var list = new List<EncodingChoice>
        {
            new("UTF-8", Utf8NoBom),
            new("UTF-16 LE", Encoding.Unicode),
            new("UTF-16 BE", Encoding.BigEndianUnicode),
            new($"ANSI ({Ansi.WebName})", Ansi),
            new($"DOS/OEM ({Oem.WebName})", Oem),
        };
        foreach (var cp in new[] { 1250, 1251, 1252, 1253, 1254, 1255, 1256, 1257, 1258, 28591, 28592, 28595, 28597, 28599, 28605, 20866, 21866, 866, 857, 437, 10000 })
        {
            if (Get(cp) is { } e && list.TrueForAll(c => c.Encoding.CodePage != cp))
            {
                list.Add(new EncodingChoice(e.WebName, e));
            }
        }
        return list;
    }

    public static Encoding? Get(int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Length of the byte order mark of <paramref name="encoding"/> at the start of <paramref name="data"/> (0 when none).</summary>
    public static int BomLength(ReadOnlySpan<byte> data, Encoding encoding)
    {
        var preamble = encoding.CodePage switch
        {
            65001 => [0xEF, 0xBB, 0xBF],
            1200 => [0xFF, 0xFE],
            1201 => [0xFE, 0xFF],
            _ => ReadOnlySpan<byte>.Empty,
        };
        return preamble.Length > 0 && data.StartsWith(preamble) ? preamble.Length : 0;
    }

    /// <summary>Detects the encoding of <paramref name="sample"/> (the start of the file).</summary>
    /// <param name="complete">True when the sample is the whole file (a truncated UTF-8 sequence at the end is then an error).</param>
    public static Encoding Detect(ReadOnlySpan<byte> sample, out int bomLength, bool complete = false)
    {
        bomLength = 0;
        if (sample.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            bomLength = 3;
            return Encoding.UTF8;
        }
        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            bomLength = 2;
            return Encoding.Unicode;
        }
        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            bomLength = 2;
            return Encoding.BigEndianUnicode;
        }
        if (GuessUtf16(sample) is { } utf16)
        {
            return utf16;
        }
        return IsValidUtf8(sample, complete) ? Utf8NoBom : Ansi;
    }

    /// <summary>UTF-16 text without BOM: mostly ASCII, so every second byte is zero.</summary>
    private static Encoding? GuessUtf16(ReadOnlySpan<byte> sample)
    {
        var n = Math.Min(sample.Length, 4096) & ~1;
        if (n < 8)
        {
            return null;
        }
        int evenZeros = 0, oddZeros = 0;
        for (var i = 0; i < n; i += 2)
        {
            if (sample[i] == 0)
            {
                evenZeros++;
            }
            if (sample[i + 1] == 0)
            {
                oddZeros++;
            }
        }
        var pairs = n / 2;
        if (oddZeros > pairs * 0.4 && evenZeros < pairs * 0.05)
        {
            return Encoding.Unicode;
        }
        if (evenZeros > pairs * 0.4 && oddZeros < pairs * 0.05)
        {
            return Encoding.BigEndianUnicode;
        }
        return null;
    }

    /// <summary>Strict UTF-8 validation; a sequence cut off by the end of an incomplete sample is accepted.</summary>
    public static bool IsValidUtf8(ReadOnlySpan<byte> data, bool complete = false)
    {
        var i = 0;
        while (i < data.Length)
        {
            var b = data[i];
            if (b < 0x80)
            {
                i++;
                continue;
            }
            int extra;
            if ((b & 0xE0) == 0xC0 && b >= 0xC2)
            {
                extra = 1;
            }
            else if ((b & 0xF0) == 0xE0)
            {
                extra = 2;
            }
            else if ((b & 0xF8) == 0xF0 && b <= 0xF4)
            {
                extra = 3;
            }
            else
            {
                return false;
            }
            for (var k = 1; k <= extra; k++)
            {
                if (i + k >= data.Length)
                {
                    // Sequence cut off by the end of the sample.
                    return !complete;
                }
                if ((data[i + k] & 0xC0) != 0x80)
                {
                    return false;
                }
            }
            i += extra + 1;
        }
        return true;
    }

    /// <summary>Binary content: NUL bytes in the sample (UTF-16 text excluded).</summary>
    public static bool LooksBinary(ReadOnlySpan<byte> sample)
    {
        if (sample.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) || sample.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) || GuessUtf16(sample) is not null)
        {
            return false;
        }
        return sample[..Math.Min(sample.Length, 8192)].Contains((byte)0);
    }

    /// <summary>Dominant line ending of the text ("\r\n", "\n" or "\r"; platform default when there is none).</summary>
    public static string DetectNewLine(string text)
    {
        var index = text.IndexOfAny(['\r', '\n']);
        if (index < 0)
        {
            return Environment.NewLine;
        }
        if (text[index] == '\n')
        {
            return "\n";
        }
        return index + 1 < text.Length && text[index + 1] == '\n' ? "\r\n" : "\r";
    }
}
