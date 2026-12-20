using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Core.Documents;

/// <summary>
/// Reading the property set streams (MS-OLEPS) of a compound file: the summary information old binary Office files
/// keep their title, author and subject in (20 December 2026).
/// </summary>
public static class PropertySets
{
    /// <summary>The name of the summary information stream.</summary>
    public const string SummaryInformation = "\u0005SummaryInformation";

    /// <summary>The summary section's format id: title (2), subject (3), author (4), last author (8) ...</summary>
    public static readonly Guid SummarySection = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");

    /// <summary>The title property of the summary section.</summary>
    public const uint TitleId = 2;

    /// <summary>The title in a compound file's summary information; null when it has none.</summary>
    public static string? Title(CompoundFile file) =>
        file.Read(SummaryInformation) is { } stream ? Text(stream, SummarySection, TitleId) : null;

    /// <summary>
    /// A text property (VT_LPSTR in the section's code page, or VT_LPWSTR) of the section with
    /// <paramref name="format"/>; null when it is not there, not a text, or the stream is damaged.
    /// </summary>
    public static string? Text(byte[] stream, Guid format, uint id)
    {
        if (stream.Length < 48 || BinaryPrimitives.ReadUInt16LittleEndian(stream) != 0xFFFE)
        {
            return null;
        }
        var sets = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(24));
        for (var i = 0; i < Math.Min(sets, 4); i++)
        {
            var at = 28 + i * 20;
            if (at + 20 > stream.Length)
            {
                break;
            }
            if (new Guid(stream.AsSpan(at, 16)) != format)
            {
                continue;
            }
            var section = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(at + 16));
            if (section < 0 || section + 8 > stream.Length)
            {
                return null;
            }
            var count = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(section + 4));
            int? codePage = null;
            int? found = null;
            for (var p = 0; p < Math.Min(count, 4096); p++)
            {
                var pair = section + 8 + p * 8;
                if (pair + 8 > stream.Length)
                {
                    break;
                }
                var key = BinaryPrimitives.ReadUInt32LittleEndian(stream.AsSpan(pair));
                var value = section + BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(pair + 4));
                if (value < 0 || value + 8 > stream.Length)
                {
                    continue;
                }
                if (key == 1 && BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(value)) == 0x02) // VT_I2
                {
                    codePage = (ushort)BinaryPrimitives.ReadInt16LittleEndian(stream.AsSpan(value + 4));
                }
                else if (key == id)
                {
                    found = value;
                }
            }
            return found is { } offset ? Decode(stream, offset, codePage) : null;
        }
        return null;
    }

    private static string? Decode(byte[] stream, int value, int? codePage)
    {
        var type = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(value));
        var length = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(value + 4));
        long bytes = type switch
        {
            0x1E => length,
            0x1F => length * 2L,
            _ => -1,
        };
        if (bytes <= 0 || value + 8 + bytes > stream.Length)
        {
            return null;
        }
        var span = stream.AsSpan(value + 8, (int)bytes);
        var text = type == 0x1F || codePage == 1200 ? Encoding.Unicode.GetString(span) : EncodingOf(codePage).GetString(span);
        text = text.TrimEnd('\0').Trim();
        return text.Length == 0 ? null : text;
    }

    private static Encoding EncodingOf(int? codePage)
    {
        _ = NextCommander.Core.Text.EncodingDetector.Ansi; // the legacy code pages registered
        try
        {
            return codePage is > 0 and not 1200 ? Encoding.GetEncoding(codePage.Value) : Encoding.Latin1;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }
}
