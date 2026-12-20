using System.Text;
using NextCommander.Core.Text;

namespace NextCommander.Columns;

/// <summary>
/// Repairs tag texts old taggers wrote in the wrong encoding (user's report, 20 December 2026: Turkish titles came as
/// "Ýstanbul" / "Ä°stanbul"). ID3v1 and the ISO-8859-1 frames of ID3v2 hold bytes TagLib# reads as Latin-1, while the
/// tagger wrote the Windows code page of its system (1254 in Turkey) or UTF-8. Those bytes are read as UTF-8 when they
/// are valid UTF-8 with non-ASCII characters, else in the ANSI code page of this computer's region
/// (<see cref="EncodingDetector.Ansi"/>), else, when that is the Western one and the text shows the letters that stand
/// for Turkish ones there (Ý ý Þ þ Ð ð), in Windows-1254.
/// </summary>
public static class TagText
{
    private static readonly UTF8Encoding s_strictUtf8 = new(false, true);
    private static readonly System.Buffers.SearchValues<char> s_turkishInWestern = System.Buffers.SearchValues.Create("ÝýÞþÐð");
    private static int s_installed;

    /// <summary>Puts the ID3v1 reader / writer in place once (ID3v1 tags are then written in the same code page).</summary>
    public static void Install()
    {
        if (Interlocked.Exchange(ref s_installed, 1) == 0)
        {
            EncodingDetector.EnsureCodePages();
            TagLib.Id3v1.Tag.DefaultStringHandler = new Id3v1Text();
        }
    }

    /// <summary>The text of <paramref name="bytes"/> stored without a known encoding.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        var ascii = true;
        foreach (var b in bytes)
        {
            if (b >= 0x80)
            {
                ascii = false;
                break;
            }
        }
        if (ascii)
        {
            return Encoding.ASCII.GetString(bytes);
        }
        try
        {
            return s_strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
        }
        var ansi = EncodingDetector.Ansi;
        var text = ansi.GetString(bytes);
        if (ansi.CodePage is 1252 or 28591 && text.AsSpan().IndexOfAny(s_turkishInWestern) >= 0 && EncodingDetector.Get(1254) is { } turkish)
        {
            return turkish.GetString(bytes);
        }
        return text;
    }

    /// <summary>A text TagLib# read as Latin-1, decoded again (<see cref="Decode"/>); other texts stay.</summary>
    public static string FromLatin1(string text)
    {
        foreach (var c in text)
        {
            if (c > 0xFF)
            {
                return text; // not read as Latin-1
            }
        }
        return Decode(Encoding.Latin1.GetBytes(text));
    }

    /// <summary>
    /// Decodes again the ISO-8859-1 frames of the song's ID3v2 tag (in memory; saving writes them as Unicode), so every
    /// field read afterwards, and the tag written on a save, has the repaired text.
    /// </summary>
    public static void Repair(TagLib.File file)
    {
        Install();
        if (file.GetTag(TagLib.TagTypes.Id3v2, false) is not TagLib.Id3v2.Tag tag)
        {
            return;
        }
        foreach (var frame in tag.GetFrames().ToList())
        {
            switch (frame)
            {
                case TagLib.Id3v2.TextInformationFrame text when text.TextEncoding == TagLib.StringType.Latin1:
                    var texts = text.Text;
                    var repaired = texts.Select(FromLatin1).ToArray();
                    if (!texts.SequenceEqual(repaired, StringComparer.Ordinal))
                    {
                        text.TextEncoding = TagLib.StringType.UTF16;
                        text.Text = repaired;
                    }
                    break;
                case TagLib.Id3v2.CommentsFrame comment when comment.TextEncoding == TagLib.StringType.Latin1:
                    var fixedText = FromLatin1(comment.Text ?? string.Empty);
                    if (!string.Equals(fixedText, comment.Text, StringComparison.Ordinal))
                    {
                        comment.TextEncoding = TagLib.StringType.UTF16;
                        comment.Text = fixedText;
                    }
                    break;
            }
        }
    }

    /// <summary>ID3v1 texts: read by <see cref="Decode"/>, written in this computer's ANSI code page.</summary>
    private sealed class Id3v1Text : TagLib.Id3v1.StringHandler
    {
        public override string Parse(TagLib.ByteVector data)
        {
            var bytes = data.Data;
            var end = Array.IndexOf(bytes, (byte)0);
            return Decode(bytes.AsSpan(0, end < 0 ? bytes.Length : end)).Trim();
        }

        public override TagLib.ByteVector Render(string text) => new(EncodingDetector.Ansi.GetBytes(text));
    }
}
