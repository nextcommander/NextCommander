using System.Buffers.Binary;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// Carries the APP1 segments (EXIF, XMP) of a JPEG into one SkiaSharp wrote, which has none: the camera, the date taken
/// and the place stay with a resized or turned photo. The orientation can be set back to "upright" when the pixels were
/// turned by it.
/// </summary>
public static class JpegMetadata
{
    private const byte Marker = 0xFF;
    private const byte Soi = 0xD8;
    private const byte Sos = 0xDA;
    private const byte App0 = 0xE0;
    private const byte App1 = 0xE1;

    public static bool IsJpeg(ReadOnlySpan<byte> data) => data.Length > 3 && data[0] == Marker && data[1] == Soi;

    /// <summary>The APP1 segments of <paramref name="jpeg"/> (each with its marker and length), in their order.</summary>
    public static IReadOnlyList<byte[]> App1Segments(byte[] jpeg)
    {
        var segments = new List<byte[]>();
        if (!IsJpeg(jpeg))
        {
            return segments;
        }
        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == Marker)
        {
            var marker = jpeg[at + 1];
            if (marker == Marker)
            {
                at++; // fill byte
                continue;
            }
            if (marker == Sos || marker is >= 0xD0 and <= 0xD9)
            {
                break; // the picture data starts: no more header segments
            }
            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            if (length < 2 || at + 2 + length > jpeg.Length)
            {
                break;
            }
            if (marker == App1)
            {
                segments.Add(jpeg[at..(at + 2 + length)]);
            }
            at += 2 + length;
        }
        return segments;
    }

    /// <summary>
    /// <paramref name="target"/> (a JPEG without EXIF) with the APP1 segments of <paramref name="source"/> after its
    /// start (and after its JFIF segment, which comes first); the EXIF orientation set to 1 when <paramref name="resetOrientation"/>.
    /// </summary>
    public static byte[] CopySegments(byte[] source, byte[] target, bool resetOrientation)
    {
        var segments = App1Segments(source);
        if (segments.Count == 0 || !IsJpeg(target))
        {
            return target;
        }
        if (resetOrientation)
        {
            foreach (var segment in segments)
            {
                SetOrientation(segment, 1);
            }
        }
        var insertAt = 2;
        if (target.Length > 6 && target[2] == Marker && target[3] == App0)
        {
            insertAt = 4 + BinaryPrimitives.ReadUInt16BigEndian(target.AsSpan(4));
        }
        // the target's own APP1 segments (none from SkiaSharp) would stay; ours go first
        using var result = new MemoryStream(target.Length + segments.Sum(s => s.Length));
        result.Write(target, 0, insertAt);
        foreach (var segment in segments)
        {
            result.Write(segment);
        }
        result.Write(target, insertAt, target.Length - insertAt);
        return result.ToArray();
    }

    /// <summary>The EXIF orientation of an APP1 segment (marker included); 0 when it has none.</summary>
    public static int OrientationOf(byte[] segment)
    {
        var (at, bigEndian) = FindOrientation(segment);
        return at <= 0 ? 0
            : bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(at))
            : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan(at));
    }

    private static void SetOrientation(byte[] segment, ushort value)
    {
        var (at, bigEndian) = FindOrientation(segment);
        if (at <= 0)
        {
            return;
        }
        if (bigEndian)
        {
            BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(at), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16LittleEndian(segment.AsSpan(at), value);
        }
    }

    /// <summary>Where the orientation value (tag 0x0112 of IFD0) is in an EXIF APP1 segment; 0 when it has none.</summary>
    private static (int At, bool BigEndian) FindOrientation(byte[] segment)
    {
        // FF E1, length (2), "Exif\0\0", then the TIFF header
        const int tiff = 10;
        if (segment.Length < tiff + 8 || segment[4] != 'E' || segment[5] != 'x' || segment[6] != 'i' || segment[7] != 'f' || segment[8] != 0)
        {
            return (0, false);
        }
        var bigEndian = segment[tiff] == 'M' && segment[tiff + 1] == 'M';
        if (!bigEndian && !(segment[tiff] == 'I' && segment[tiff + 1] == 'I'))
        {
            return (0, false);
        }
        uint U32(int at) => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(at)) : BinaryPrimitives.ReadUInt32LittleEndian(segment.AsSpan(at));
        ushort U16(int at) => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(at)) : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan(at));
        var ifd = tiff + U32(tiff + 4);
        if (ifd + 2 > segment.Length)
        {
            return (0, false);
        }
        var count = U16((int)ifd);
        for (var i = 0; i < count; i++)
        {
            var entry = (int)ifd + 2 + (i * 12);
            if (entry + 12 > segment.Length)
            {
                break;
            }
            if (U16(entry) == 0x0112 && U16(entry + 2) == 3)
            {
                return (entry + 8, bigEndian);
            }
        }
        return (0, false);
    }
}
