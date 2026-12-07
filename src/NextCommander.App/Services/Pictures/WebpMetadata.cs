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
    private const byte XmpFlag = 0x04;

    /// <summary><paramref name="webp"/> with the TIFF block <paramref name="exif"/> in an EXIF chunk (the file as it was when it is not a WebP it knows).</summary>
    public static byte[] AddExif(byte[] webp, byte[] exif) => AddMetadata(webp, exif, null);

    /// <summary>
    /// <paramref name="webp"/> with an EXIF chunk (the TIFF block <paramref name="exif"/>) and an XMP chunk
    /// (<paramref name="xmp"/>), either may be null; the file as it was when it is not a WebP it knows or has them already.
    /// </summary>
    public static byte[] AddMetadata(byte[] webp, byte[]? exif, byte[]? xmp)
    {
        if (!IsWebp(webp) || (exif is null && xmp is null))
        {
            return webp;
        }
        var chunks = Chunks(webp);
        // what the file holds already stays as it is
        if (chunks.Any(c => c.FourCc == "EXIF"))
        {
            exif = null;
        }
        if (chunks.Any(c => c.FourCc == "XMP "))
        {
            xmp = null;
        }
        if (chunks.Count == 0 || (exif is null && xmp is null))
        {
            return webp;
        }
        var flags = (byte)((exif is null ? 0 : ExifFlag) | (xmp is null ? 0 : XmpFlag));
        using var body = new MemoryStream(webp.Length + (exif?.Length ?? 0) + (xmp?.Length ?? 0) + 32);
        body.Write("WEBP"u8);
        var first = chunks[0];
        if (first.FourCc == "VP8X")
        {
            var header = webp[first.Offset..(first.Offset + 8 + first.Size)];
            header[8] |= flags;
            body.Write(header);
        }
        else if (SizeOf(webp, first) is { } size)
        {
            var header = new byte[18];
            "VP8X"u8.CopyTo(header);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), 10);
            header[8] = (byte)(flags | (size.Alpha ? AlphaFlag : 0));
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
        // EXIF and XMP after the image data, in this order
        if (exif is not null)
        {
            WriteChunk(body, "EXIF"u8, exif);
        }
        if (xmp is not null)
        {
            WriteChunk(body, "XMP "u8, xmp);
        }
        var result = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)body.Length);
        body.ToArray().CopyTo(result, 8);
        return result;
    }

    /// <summary><paramref name="webp"/> without its EXIF and XMP chunks, their flags cleared (everything else byte for byte).</summary>
    public static byte[] WithoutPhotoData(byte[] webp)
    {
        if (!IsWebp(webp))
        {
            return webp;
        }
        var chunks = Chunks(webp);
        if (!chunks.Any(c => c.FourCc is "EXIF" or "XMP "))
        {
            return webp;
        }
        using var body = new MemoryStream(webp.Length);
        body.Write("WEBP"u8);
        foreach (var chunk in chunks.Where(c => c.FourCc is not ("EXIF" or "XMP ")))
        {
            if (chunk.FourCc == "VP8X")
            {
                var header = webp[chunk.Offset..(chunk.Offset + 8 + chunk.Size)];
                header[8] &= unchecked((byte)~(ExifFlag | XmpFlag));
                body.Write(header);
            }
            else
            {
                Write(body, webp, chunk);
            }
        }
        var result = new byte[8 + body.Length];
        "RIFF"u8.CopyTo(result);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), (uint)body.Length);
        body.ToArray().CopyTo(result, 8);
        return result;
    }

    /// <summary>The TIFF block of a WebP's EXIF chunk (null: none; an "Exif" header some writers put first is left out).</summary>
    public static byte[]? ExifOf(byte[] webp)
    {
        if (ChunkData(webp, "EXIF") is not { } data)
        {
            return null;
        }
        return data.AsSpan().StartsWith("Exif\0\0"u8) ? data[6..] : data;
    }

    /// <summary>The XMP packet of a WebP (null: none).</summary>
    public static byte[]? XmpOf(byte[] webp) => ChunkData(webp, "XMP ");

    private static byte[]? ChunkData(byte[] webp, string fourCc) =>
        IsWebp(webp) && Chunks(webp).FirstOrDefault(c => c.FourCc == fourCc) is { FourCc: not null } chunk
            ? webp[(chunk.Offset + 8)..(chunk.Offset + 8 + chunk.Size)]
            : null;

    private static void WriteChunk(Stream body, ReadOnlySpan<byte> fourCc, byte[] data)
    {
        var header = new byte[8];
        fourCc.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(4), (uint)data.Length);
        body.Write(header);
        body.Write(data);
        if (data.Length % 2 == 1)
        {
            body.WriteByte(0);
        }
    }

    public static bool IsWebp(byte[] data) => data.Length > 20 && data.AsSpan(0, 4).SequenceEqual("RIFF"u8) && data.AsSpan(8, 4).SequenceEqual("WEBP"u8);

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
