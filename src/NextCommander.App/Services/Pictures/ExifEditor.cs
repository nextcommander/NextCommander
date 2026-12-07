using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using NextCommander.Core.Imaging;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// Changes the EXIF data (a TIFF block) of a new picture as the picture tool's options say (user's request, 7 December
/// 2026): the author, copyright and description, and the dates shifted. Nothing of the block moves: the dates are
/// written over in place (the same length), and a changed IFD0 is written again at the end of the block, the header
/// pointing to it; the old one stays unused. So every offset into the block (the Exif and GPS directories, the
/// thumbnail, the camera's maker note) stays valid. A picture without EXIF data gets a block with only the new values.
/// </summary>
public static class ExifEditor
{
    private const ushort TagDescription = 0x010E;
    private const ushort TagDateTime = 0x0132;
    private const ushort TagArtist = 0x013B;
    private const ushort TagCopyright = 0x8298;
    private const ushort TagExifIfd = 0x8769;
    private const ushort TagDateTimeOriginal = 0x9003;
    private const ushort TagDateTimeDigitized = 0x9004;
    private const ushort Ascii = 2;

    /// <summary><paramref name="tiff"/> (null: none) changed as <paramref name="options"/> say; the block as it was when nothing changes.</summary>
    public static byte[]? Apply(byte[]? tiff, PictureOptions options)
    {
        var strings = new SortedDictionary<ushort, string>();
        void Set(ushort tag, string value)
        {
            if (value.Trim().Length > 0)
            {
                strings[tag] = value.Trim();
            }
        }
        Set(TagArtist, options.Author);
        Set(TagCopyright, options.Copyright);
        Set(TagDescription, options.Description);
        var shift = options.DateShiftMinutes is not 0 and not PictureOptions.InvalidShift ? options.DateShiftMinutes : 0;
        if (strings.Count == 0 && shift == 0)
        {
            return tiff;
        }
        var block = tiff is { Length: >= 8 } && Reader.Of(tiff) is not null ? (byte[])tiff.Clone() : NewBlock();
        var reader = Reader.Of(block)!.Value;
        if (shift != 0)
        {
            ShiftDates(block, reader, shift);
        }
        return strings.Count == 0 ? block : WithIfd0(block, reader, strings);
    }

    /// <summary>A little-endian TIFF header with an empty IFD0.</summary>
    private static byte[] NewBlock()
    {
        var block = new byte[14];
        "II"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        return block;
    }

    private readonly record struct Reader(bool BigEndian)
    {
        public static Reader? Of(byte[] tiff) =>
            tiff.Length < 8 ? null
            : tiff[0] == 'I' && tiff[1] == 'I' ? new Reader(false)
            : tiff[0] == 'M' && tiff[1] == 'M' ? new Reader(true)
            : null;

        public ushort U16(byte[] b, long at) => BigEndian ? BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan((int)at)) : BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)at));

        public uint U32(byte[] b, long at) => BigEndian ? BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan((int)at)) : BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)at));

        public void W16(Span<byte> s, ushort v)
        {
            if (BigEndian)
            {
                BinaryPrimitives.WriteUInt16BigEndian(s, v);
            }
            else
            {
                BinaryPrimitives.WriteUInt16LittleEndian(s, v);
            }
        }

        public void W32(Span<byte> s, uint v)
        {
            if (BigEndian)
            {
                BinaryPrimitives.WriteUInt32BigEndian(s, v);
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(s, v);
            }
        }

        /// <summary>The entries of the directory at <paramref name="ifd"/> (each the offset of its 12 bytes); empty when it is out of the block.</summary>
        public List<long> Entries(byte[] b, long ifd)
        {
            var entries = new List<long>();
            if (ifd < 8 || ifd + 2 > b.Length)
            {
                return entries;
            }
            var count = U16(b, ifd);
            for (var i = 0; i < count; i++)
            {
                var entry = ifd + 2 + (i * 12);
                if (entry + 12 > b.Length)
                {
                    break;
                }
                entries.Add(entry);
            }
            return entries;
        }
    }

    /// <summary>The dates taken, digitized and changed moved by <paramref name="minutes"/>, written over in place.</summary>
    private static void ShiftDates(byte[] block, Reader r, int minutes)
    {
        var ifd0 = r.U32(block, 4);
        var dates = new List<long>();
        foreach (var entry in r.Entries(block, ifd0))
        {
            var tag = r.U16(block, entry);
            if (tag == TagDateTime)
            {
                dates.Add(entry);
            }
            else if (tag == TagExifIfd)
            {
                dates.AddRange(r.Entries(block, r.U32(block, entry + 8)).Where(e => r.U16(block, e) is TagDateTimeOriginal or TagDateTimeDigitized));
            }
        }
        foreach (var entry in dates)
        {
            if (r.U16(block, entry + 2) != Ascii || r.U32(block, entry + 4) < 19)
            {
                continue;
            }
            var at = r.U32(block, entry + 8);
            if (at + 19 > block.Length)
            {
                continue;
            }
            var text = Encoding.ASCII.GetString(block, (int)at, 19);
            if (DateTime.TryParseExact(text, "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                var moved = date.AddMinutes(minutes);
                Encoding.ASCII.GetBytes(moved.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture)).CopyTo(block, (int)at);
            }
        }
    }

    /// <summary>The block with IFD0 written again at its end with <paramref name="strings"/> set (UTF-8, as most programs read them).</summary>
    private static byte[] WithIfd0(byte[] block, Reader r, SortedDictionary<ushort, string> strings)
    {
        var ifd0 = r.U32(block, 4);
        var old = r.Entries(block, ifd0);
        var next = old.Count > 0 && ifd0 + 2 + (old.Count * 12) + 4 <= block.Length ? r.U32(block, ifd0 + 2 + (old.Count * 12)) : 0;
        var entries = new SortedDictionary<ushort, byte[]>();
        foreach (var entry in old)
        {
            entries[r.U16(block, entry)] = block[(int)entry..(int)(entry + 12)];
        }
        var start = block.Length + (block.Length % 2);
        var values = new MemoryStream();
        var valuesAt = start + 2 + ((entries.Keys.Union(strings.Keys).Count()) * 12) + 4;
        foreach (var (tag, text) in strings)
        {
            var bytes = Encoding.UTF8.GetBytes(text + "\0");
            var entry = new byte[12];
            r.W16(entry, tag);
            r.W16(entry.AsSpan(2), Ascii);
            r.W32(entry.AsSpan(4), (uint)bytes.Length);
            if (bytes.Length <= 4)
            {
                bytes.CopyTo(entry, 8);
            }
            else
            {
                r.W32(entry.AsSpan(8), (uint)(valuesAt + values.Length));
                values.Write(bytes);
                if (values.Length % 2 == 1)
                {
                    values.WriteByte(0);
                }
            }
            entries[tag] = entry;
        }
        var result = new byte[valuesAt + values.Length];
        block.CopyTo(result, 0);
        r.W16(result.AsSpan(start), (ushort)entries.Count);
        var at = start + 2;
        foreach (var entry in entries.Values)
        {
            entry.CopyTo(result, at);
            at += 12;
        }
        r.W32(result.AsSpan(at), next);
        values.ToArray().CopyTo(result, valuesAt);
        r.W32(result.AsSpan(4), (uint)start);
        return result;
    }
}
