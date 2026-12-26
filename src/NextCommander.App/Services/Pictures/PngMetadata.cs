using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The photo data of a PNG (user's request, 7 December 2026): its eXIf chunk (a TIFF block, as in a WebP) and the XMP
/// packet of its iTXt chunk "XML:com.adobe.xmp"; and both put into a PNG SkiaSharp wrote (it writes neither), before
/// the picture data.
/// </summary>
public static class PngMetadata
{
    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private const string XmpKeyword = "XML:com.adobe.xmp";

    public static bool IsPng(ReadOnlySpan<byte> data) => data.Length > 16 && data[..8].SequenceEqual(Signature);

    private readonly record struct Chunk(string Type, int Offset, int Size);

    private static List<Chunk> Chunks(byte[] png)
    {
        var chunks = new List<Chunk>();
        var at = 8;
        while (at + 12 <= png.Length)
        {
            var size = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            if (size < 0 || at + 12L + size > png.Length)
            {
                break;
            }
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            chunks.Add(new Chunk(type, at, size));
            at += 12 + size;
            if (type == "IEND")
            {
                break;
            }
        }
        return chunks;
    }

    /// <summary>The TIFF block of the eXIf chunk (null: none; an "Exif" header some writers put first is left out).</summary>
    public static byte[]? ExifOf(byte[] png)
    {
        if (!IsPng(png) || Chunks(png).FirstOrDefault(c => c.Type == "eXIf") is not { Type: not null } chunk)
        {
            return null;
        }
        var data = png[(chunk.Offset + 8)..(chunk.Offset + 8 + chunk.Size)];
        return data.AsSpan().StartsWith("Exif\0\0"u8) ? data[6..] : data;
    }

    /// <summary>The XMP packet of the iTXt chunk "XML:com.adobe.xmp" (null: none, or one it cannot read).</summary>
    public static byte[]? XmpOf(byte[] png)
    {
        if (!IsPng(png))
        {
            return null;
        }
        foreach (var chunk in Chunks(png).Where(c => c.Type == "iTXt"))
        {
            var data = png.AsSpan(chunk.Offset + 8, chunk.Size);
            var keywordEnd = data.IndexOf((byte)0);
            if (keywordEnd < 0 || Encoding.Latin1.GetString(data[..keywordEnd]) != XmpKeyword || keywordEnd + 3 > data.Length)
            {
                continue;
            }
            var compressed = data[keywordEnd + 1] == 1;
            var rest = data[(keywordEnd + 3)..];
            var language = rest.IndexOf((byte)0);
            if (language < 0)
            {
                continue;
            }
            rest = rest[(language + 1)..];
            var translated = rest.IndexOf((byte)0);
            if (translated < 0)
            {
                continue;
            }
            var text = rest[(translated + 1)..].ToArray();
            if (!compressed)
            {
                return text;
            }
            try
            {
                using var input = new ZLibStream(new MemoryStream(text), CompressionMode.Decompress);
                using var output = new MemoryStream();
                var buffer = new byte[81920];
                int read;
                while ((read = input.Read(buffer)) > 0)
                {
                    if (output.Length + read > 16 * 1024 * 1024)
                    {
                        return null; // not a sensible XMP packet
                    }
                    output.Write(buffer, 0, read);
                }
                return output.ToArray();
            }
            catch (InvalidDataException)
            {
                return null;
            }
        }
        return null;
    }

    /// <summary><paramref name="png"/> without its eXIf chunk and XMP iTXt chunk (everything else byte for byte).</summary>
    public static byte[] WithoutPhotoData(byte[] png) => WithoutPhotoData(png, everything: false);

    /// <summary>
    /// <paramref name="png"/> without its EXIF and XMP; with <paramref name="everything"/> also without every text chunk
    /// (tEXt, zTXt, iTXt: author, comment, software ...) and its time (tIME): the personal data cleaning.
    /// </summary>
    public static byte[] WithoutPhotoData(byte[] png, bool everything)
    {
        if (!IsPng(png))
        {
            return png;
        }
        var chunks = Chunks(png);
        if (chunks.Count == 0)
        {
            return png;
        }
        using var result = new MemoryStream(png.Length);
        result.Write(png, 0, 8);
        foreach (var chunk in chunks)
        {
            var xmp = chunk.Type == "iTXt" && png.AsSpan(chunk.Offset + 8, chunk.Size).StartsWith(Encoding.Latin1.GetBytes(XmpKeyword + "\0"));
            var drop = chunk.Type == "eXIf" || xmp || (everything && chunk.Type is "tEXt" or "zTXt" or "iTXt" or "tIME");
            if (!drop)
            {
                result.Write(png, chunk.Offset, 12 + chunk.Size);
            }
        }
        var end = chunks[^1].Offset + 12 + chunks[^1].Size;
        result.Write(png, end, png.Length - end);
        return result.ToArray();
    }

    /// <summary>
    /// <paramref name="png"/> with an eXIf chunk (<paramref name="exif"/>) and an iTXt XMP chunk (<paramref name="xmp"/>)
    /// before its first IDAT; either may be null. The file as it was when it is not a PNG or has them already.
    /// </summary>
    public static byte[] AddMetadata(byte[] png, byte[]? exif, byte[]? xmp)
    {
        if (!IsPng(png) || (exif is null && xmp is null))
        {
            return png;
        }
        var chunks = Chunks(png);
        var idat = chunks.FirstOrDefault(c => c.Type == "IDAT");
        if (idat.Type is null)
        {
            return png;
        }
        // what the file holds already stays as it is
        if (chunks.Any(c => c.Type == "eXIf"))
        {
            exif = null;
        }
        if (XmpOf(png) is not null)
        {
            xmp = null;
        }
        if (exif is null && xmp is null)
        {
            return png;
        }
        using var result = new MemoryStream(png.Length + (exif?.Length ?? 0) + (xmp?.Length ?? 0) + 64);
        result.Write(png, 0, idat.Offset);
        if (exif is not null)
        {
            WriteChunk(result, "eXIf", exif);
        }
        if (xmp is not null)
        {
            // keyword, no compression, no language, no translated keyword, the packet as UTF-8
            var head = Encoding.Latin1.GetBytes(XmpKeyword);
            var data = new byte[head.Length + 5 + xmp.Length];
            head.CopyTo(data, 0);
            xmp.CopyTo(data, head.Length + 5);
            WriteChunk(result, "iTXt", data);
        }
        result.Write(png, idat.Offset, png.Length - idat.Offset);
        return result.ToArray();
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static readonly uint[] s_crcTable = MakeCrcTable();

    private static uint[] MakeCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }

    /// <summary>The CRC-32 a PNG chunk ends with (over its type and data).</summary>
    internal static uint Crc32(byte[] type, byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type)
        {
            c = s_crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        foreach (var b in data)
        {
            c = s_crcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        }
        return c ^ 0xFFFFFFFFu;
    }
}
