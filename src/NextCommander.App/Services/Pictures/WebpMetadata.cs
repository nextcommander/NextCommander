using System.Buffers.Binary;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// Puts EXIF data into a WebP SkiaSharp wrote (it writes none): the extended header (VP8X) gets the EXIF flag, made
/// first from the picture's size when the file is a simple one, and an EXIF chunk with the TIFF block goes at the end.
/// </summary>
public static class WebpMetadata
{
    private const byte ExifFlag = 0x08;
    private const byte AlphaFlag = 0x10;

    /// <summary><paramref name="webp"/> with the TIFF block <paramref name="exif"/> in an EXIF chunk (the file as it was when it is not a WebP it knows).</summary>
    public static byte[] AddExif(byte[] webp, byte[] exif)
    {
        if (!IsWebp(webp))
        {
            return webp;
        }
        var chunks = Chunks(webp);
        if (chunks.Count == 0 || chunks.Any(c => c.FourCc == "EXIF"))
        {
            return webp;
        }
        using var body = new MemoryStream(webp.Length + exif.Length + 32);
        body.Write("WEBP"u8);
        var first = chunks[0];
        if (first.FourCc == "VP8X")
        {
            var header = webp[first.Offset..(first.Offset + 8 + first.Size)];
            header[8] |= ExifFlag;
            body.Write(header);
        }
        else if (SizeOf(webp, first) is { } size)
        {
            var header = new byte[18];
            "VP8X"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 10);
            header[8] = (byte)(ExifFlag | (size.Alpha ? AlphaFlag : 0));
            WriteUInt24(header.AsSpan(12), size.Width - 1);
            WriteUInt24(header.AsSpan(15), size.Height - 1);
            body.Write(header);
            Write(body, webp, first);
        }
        else
        {
            return webp;
        }
        foreach (var chunk in chunks.Skip(1))
        {
            Write(body, webp, chunk);
        }
        var exifHeader = new byte[8];
        "EXIF"u8.CopyTo(exifHeader);
        BinaryPrimitives.WriteUInt32LittleEndian(exifHeader.AsSpan(4), (uint)exif.Length);
        body.Write(exifHeader);
        body.Write(exif);
        if (exif.Length % 2 == 1)
        {
            body.WriteByte(0);
        }
        var result = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)body.Length);
        body.ToArray().CopyTo(result, 8);
        return result;
    }

    /// <summary>The TIFF block of a WebP's EXIF chunk (null: none).</summary>
    public static byte[]? ExifOf(byte[] webp) =>
        IsWebp(webp) && Chunks(webp).FirstOrDefault(c => c.FourCc == "EXIF") is { FourCc: not null } chunk
            ? webp[(chunk.Offset + 8)..(chunk.Offset + 8 + chunk.Size)]
            : null;

    private static bool IsWebp(byte[] data) => data.Length > 20 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8);

    private readonly record struct Chunk(string FourCc, int Offset, int Size);

    private static List<Chunk> Chunks(byte[] webp)
    {
        var chunks = new List<Chunk>();
        var at = 12;
        while (at + 8 <= webp.Length)
        {
            var size = (int)BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(at + 4));
            if (size < 0 || at + 8 + size > webp.Length)
            {
                break;
            }
            chunks.Add(new Chunk(System.Text.Encoding.ASCII.GetString(webp, at, 4), at, size));
            at += 8 + size + (size % 2);
        }
        return chunks;
    }

    private static void Write(Stream body, byte[] webp, Chunk chunk)
    {
        body.Write(webp, chunk.Offset, 8 + chunk.Size);
        if (chunk.Size % 2 == 1)
        {
            body.WriteByte(0);
        }
    }

    /// <summary>The picture's size from a simple WebP's image chunk (lossy VP8 or lossless VP8L).</summary>
    private static (int Width, int Height, bool Alpha)? SizeOf(byte[] webp, Chunk chunk)
    {
        var data = chunk.Offset + 8;
        if (chunk.FourCc == "VP8 " && chunk.Size >= 10 && webp[data + 3] == 0x9D && webp[data + 4] == 0x01 && webp[data + 5] == 0x2A)
        {
            var width = BinaryPrimitives.ReadUInt16LittleEndian(webp.AsSpan(data + 6)) & 0x3FFF;
            var height = BinaryPrimitives.ReadUInt16LittleEndian(webp.AsSpan(data + 8)) & 0x3FFF;
            return (width, height, false);
        }
        if (chunk.FourCc == "VP8L" && chunk.Size >= 5 && webp[data] == 0x2F)
        {
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(webp.AsSpan(data + 1));
            return ((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1, ((bits >> 28) & 1) == 1);
        }
        return null;
    }

    private static void WriteUInt24(Span<byte> target, int value)
    {
        target[0] = (byte)value;
        target[1] = (byte)(value >> 8);
        target[2] = (byte)(value >> 16);
    }
}
