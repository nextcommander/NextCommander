using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Core.Tags;

/// <summary>A tag as Finder keeps it: its name and its color (0 none, 1 gray, 2 green, 3 purple, 4 blue, 5 yellow, 6 red, 7 orange).</summary>
public readonly record struct FinderTag(string Name, int Color);

/// <summary>
/// Finder's tags of a file (user's request, 19 December 2026): the extended attribute
/// <c>com.apple.metadata:_kMDItemUserTags</c> holds a binary property list, an array of strings "name\ncolor". Read and
/// written here without a system call, so the format is tested on every system.
/// </summary>
public static class FinderTagList
{
    /// <summary>The extended attribute holding them.</summary>
    public const string AttributeName = "com.apple.metadata:_kMDItemUserTags";

    /// <summary>Finder's colors by their number, as #RRGGBB (index 0: none).</summary>
    public static readonly IReadOnlyList<string> Colors = ["", "#8E8E93", "#34C759", "#AF52DE", "#007AFF", "#FFCC00", "#FF3B30", "#FF9500"];

    /// <summary>The tags of a property list; empty for anything else.</summary>
    public static IReadOnlyList<FinderTag> Read(ReadOnlySpan<byte> data)
    {
        try
        {
            return [.. Strings(data).Select(Parse)];
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException)
        {
            return [];
        }
    }

    /// <summary>"Red\n6" → (Red, 6); a name without a color has 0.</summary>
    public static FinderTag Parse(string text)
    {
        var newline = text.LastIndexOf('\n');
        return newline >= 0 && int.TryParse(text.AsSpan(newline + 1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var color) && color is >= 0 and <= 7
            ? new FinderTag(text[..newline], color)
            : new FinderTag(text, 0);
    }

    /// <summary>The binary property list of the tags (an array of "name\ncolor").</summary>
    public static byte[] Write(IReadOnlyList<FinderTag> tags)
    {
        // objects: 0 = the array, 1.. = the strings
        var count = tags.Count + 1;
        var refSize = count < 256 ? 1 : 2;
        using var body = new MemoryStream();
        body.Write("bplist00"u8);
        var offsets = new List<long>();

        offsets.Add(body.Position);
        WriteMarker(body, 0xA, tags.Count);
        for (var i = 1; i < count; i++)
        {
            WriteSized(body, i, refSize);
        }
        foreach (var tag in tags)
        {
            offsets.Add(body.Position);
            var text = $"{tag.Name}\n{Math.Clamp(tag.Color, 0, 7)}"; // as macOS writes them: "\n0" for no color too
            if (text.All(c => c < 128))
            {
                WriteMarker(body, 0x5, text.Length);
                body.Write(Encoding.ASCII.GetBytes(text));
            }
            else
            {
                WriteMarker(body, 0x6, text.Length); // UTF-16 code units
                body.Write(Encoding.BigEndianUnicode.GetBytes(text));
            }
        }
        var tableOffset = body.Position;
        var offsetSize = tableOffset < 256 ? 1 : tableOffset < 65536 ? 2 : 4;
        foreach (var offset in offsets)
        {
            WriteSized(body, offset, offsetSize);
        }
        Span<byte> trailer = stackalloc byte[32];
        trailer[6] = (byte)offsetSize;
        trailer[7] = (byte)refSize;
        BinaryPrimitives.WriteInt64BigEndian(trailer[8..], count);
        BinaryPrimitives.WriteInt64BigEndian(trailer[16..], 0);
        BinaryPrimitives.WriteInt64BigEndian(trailer[24..], tableOffset);
        body.Write(trailer);
        return body.ToArray();
    }

    /// <summary>The Finder color nearest to a #RRGGBB color (0 when it cannot be read).</summary>
    public static int NearestColor(string? hex)
    {
        if (!TryRgb(hex, out var r, out var g, out var b))
        {
            return 0;
        }
        var best = 0;
        var bestDistance = double.MaxValue;
        for (var i = 1; i < Colors.Count; i++)
        {
            TryRgb(Colors[i], out var cr, out var cg, out var cb);
            // weighted for the eye (a rough "redmean")
            var mean = (r + cr) / 2.0;
            var distance = ((2 + (mean / 256)) * Math.Pow(r - cr, 2)) + (4 * Math.Pow(g - cg, 2)) + ((2 + ((255 - mean) / 256)) * Math.Pow(b - cb, 2));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }
        return best;
    }

    private static bool TryRgb(string? hex, out int r, out int g, out int b)
    {
        r = g = b = 0;
        if (hex is null || hex.Length < 7 || hex[0] != '#')
        {
            return false;
        }
        var digits = hex.Length == 9 ? hex[3..] : hex[1..]; // #AARRGGBB too
        if (digits.Length != 6 || !int.TryParse(digits, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }
        (r, g, b) = ((value >> 16) & 0xFF, (value >> 8) & 0xFF, value & 0xFF);
        return true;
    }

    private static void WriteMarker(Stream stream, int kind, int length)
    {
        if (length < 15)
        {
            stream.WriteByte((byte)((kind << 4) | length));
            return;
        }
        stream.WriteByte((byte)((kind << 4) | 0xF));
        if (length < 256)
        {
            stream.WriteByte(0x10);
            stream.WriteByte((byte)length);
        }
        else if (length < 65536)
        {
            stream.WriteByte(0x11);
            WriteSized(stream, length, 2);
        }
        else
        {
            stream.WriteByte(0x12);
            WriteSized(stream, length, 4);
        }
    }

    private static void WriteSized(Stream stream, long value, int size)
    {
        for (var shift = (size - 1) * 8; shift >= 0; shift -= 8)
        {
            stream.WriteByte((byte)(value >> shift));
        }
    }

    private static List<string> Strings(ReadOnlySpan<byte> data)
    {
        if (data.Length < 40 || !data[..8].SequenceEqual("bplist00"u8))
        {
            return [];
        }
        var trailer = data[^32..];
        int offsetSize = trailer[6], refSize = trailer[7];
        var count = checked((int)BinaryPrimitives.ReadInt64BigEndian(trailer[8..]));
        var top = checked((int)BinaryPrimitives.ReadInt64BigEndian(trailer[16..]));
        var table = checked((int)BinaryPrimitives.ReadInt64BigEndian(trailer[24..]));
        if (offsetSize is < 1 or > 8 || refSize is < 1 or > 8 || count <= 0 || top >= count)
        {
            return [];
        }
        long OffsetOf(int index, ReadOnlySpan<byte> all) => Sized(all.Slice(table + (index * offsetSize), offsetSize));

        var position = (int)OffsetOf(top, data);
        var marker = data[position];
        if (marker >> 4 != 0xA)
        {
            return [];
        }
        var (length, start) = Length(data, position);
        var result = new List<string>(length);
        for (var i = 0; i < length; i++)
        {
            var reference = (int)Sized(data.Slice(start + (i * refSize), refSize));
            var at = (int)OffsetOf(reference, data);
            var kind = data[at] >> 4;
            var (chars, from) = Length(data, at);
            switch (kind)
            {
                case 0x5:
                    result.Add(Encoding.ASCII.GetString(data.Slice(from, chars)));
                    break;
                case 0x6:
                    result.Add(Encoding.BigEndianUnicode.GetString(data.Slice(from, chars * 2)));
                    break;
                case 0x7:
                    result.Add(Encoding.UTF8.GetString(data.Slice(from, chars)));
                    break;
            }
        }
        return result;
    }

    /// <summary>The length of the object at <paramref name="position"/> and where its contents start.</summary>
    private static (int Length, int Start) Length(ReadOnlySpan<byte> data, int position)
    {
        var low = data[position] & 0xF;
        if (low != 0xF)
        {
            return (low, position + 1);
        }
        var intMarker = data[position + 1];
        if (intMarker >> 4 != 0x1)
        {
            throw new InvalidDataException();
        }
        var size = 1 << (intMarker & 0xF);
        return (checked((int)Sized(data.Slice(position + 2, size))), position + 2 + size);
    }

    private static long Sized(ReadOnlySpan<byte> bytes)
    {
        long value = 0;
        foreach (var b in bytes)
        {
            value = (value << 8) | b;
        }
        return value;
    }
}
