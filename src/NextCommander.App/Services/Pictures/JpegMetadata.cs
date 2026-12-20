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
    /// start (and after its JFIF segment, which comes first); the EXIF orientation set to 1 when
    /// <paramref name="resetOrientation"/>, the GPS place taken out (and XMP that holds one left out) when
    /// <paramref name="removeLocation"/>.
    /// </summary>
    public static byte[] CopySegments(byte[] source, byte[] target, bool resetOrientation, bool removeLocation = false)
    {
        return Insert(target, Prepared(source, resetOrientation, removeLocation));
    }

    /// <summary><paramref name="jpeg"/> without its EXIF and XMP APP1 segments (everything else byte for byte).</summary>
    public static byte[] WithoutPhotoData(byte[] jpeg) => WithoutPhotoData(jpeg, everything: false);

    /// <summary>
    /// <paramref name="jpeg"/> without its EXIF and XMP segments; with <paramref name="everything"/> also without every
    /// other APP1 segment (extended XMP), its IPTC / Photoshop segment (APP13) and its comments (COM): the personal data
    /// cleaning (user's request, 20 December 2026). The color profile (APP2) and the picture stay.
    /// </summary>
    public static byte[] WithoutPhotoData(byte[] jpeg, bool everything)
    {
        if (!IsJpeg(jpeg))
        {
            return jpeg;
        }
        using var result = new MemoryStream(jpeg.Length);
        result.Write(jpeg, 0, 2);
        var at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == Marker)
        {
            var marker = jpeg[at + 1];
            if (marker == Marker)
            {
                result.WriteByte(Marker);
                at++;
                continue;
            }
            if (marker == Sos || marker is >= 0xD0 and <= 0xD9)
            {
                break;
            }
            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            if (length < 2 || at + 2 + length > jpeg.Length)
            {
                break;
            }
            var segment = jpeg[at..(at + 2 + length)];
            var drop = everything ? marker is App1 or 0xED or 0xFE : marker == App1 && (IsExif(segment) || IsXmp(segment));
            if (!drop)
            {
                result.Write(segment);
            }
            at += 2 + length;
        }
        result.Write(jpeg, at, jpeg.Length - at); // the picture data and the rest as they are
        return result.ToArray();
    }

    /// <summary><paramref name="target"/> with <paramref name="segments"/> (marker and length included) after its start and its JFIF segment.</summary>
    public static byte[] Insert(byte[] target, IReadOnlyList<byte[]> segments)
    {
        if (segments.Count == 0 || !IsJpeg(target))
        {
            return target;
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

    /// <summary>The EXIF data of <paramref name="jpeg"/> as a TIFF block (what a WebP's EXIF chunk holds), prepared the same way; null: none.</summary>
    public static byte[]? ExifOf(byte[] jpeg, bool resetOrientation, bool removeLocation) =>
        Prepared(jpeg, resetOrientation, removeLocation).FirstOrDefault(IsExif) is { } segment ? segment[10..] : null;

    /// <summary>The APP1 segments to carry, changed as asked.</summary>
    private static List<byte[]> Prepared(byte[] source, bool resetOrientation, bool removeLocation)
    {
        var segments = new List<byte[]>();
        foreach (var segment in App1Segments(source))
        {
            if (removeLocation && IsXmp(segment) && System.Text.Encoding.UTF8.GetString(segment, 4, segment.Length - 4).Contains("GPS", StringComparison.Ordinal))
            {
                continue; // an XMP packet with a place: left out whole
            }
            if (resetOrientation)
            {
                SetOrientation(segment, 1);
            }
            if (removeLocation)
            {
                RemoveGps(segment);
            }
            segments.Add(segment);
        }
        return segments;
    }

    internal static bool IsExif(byte[] segment) =>
        segment.Length > 18 && segment[4] == 'E' && segment[5] == 'x' && segment[6] == 'i' && segment[7] == 'f' && segment[8] == 0;

    internal static bool IsXmp(byte[] segment) =>
        segment.Length > 33 && segment.AsSpan(4).StartsWith("http://ns.adobe.com/xap/1.0/"u8);

    /// <summary>Whether an EXIF segment still has a GPS place (its GPS directory has entries).</summary>
    public static bool HasGps(byte[] segment) => GpsDirectory(segment) is { Entries: > 0 };

    /// <summary>
    /// Takes the GPS place out of an EXIF segment in place: every value of its GPS directory is zeroed and the directory
    /// says it has no entries (the offsets of the rest stay valid, nothing moves).
    /// </summary>
    internal static void RemoveGps(byte[] segment)
    {
        if (GpsDirectory(segment) is not { } gps)
        {
            return;
        }
        var (at, entries, bigEndian) = gps;
        const int tiff = 10;
        uint U32(int i) => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(i)) : BinaryPrimitives.ReadUInt32LittleEndian(segment.AsSpan(i));
        ushort U16(int i) => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(i)) : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan(i));
        for (var i = 0; i < entries; i++)
        {
            var entry = at + 2 + (i * 12);
            if (entry + 12 > segment.Length)
            {
                break;
            }
            var size = TypeSize(U16(entry + 2)) * (long)U32(entry + 4);
            if (size > 4 && tiff + U32(entry + 8) is var offset && offset + size <= segment.Length)
            {
                segment.AsSpan((int)offset, (int)size).Clear();
            }
            segment.AsSpan(entry, 12).Clear();
        }
        segment.AsSpan(at, 2).Clear(); // no entries
    }

    /// <summary>
    /// Writes the picture's size into the Exif directory of an EXIF segment (PixelXDimension / PixelYDimension, where
    /// they are), so the data says the size the new picture has; a SHORT field too small for it is left.
    /// </summary>
    internal static void SetPixelSize(byte[] segment, int width, int height)
    {
        const int tiff = 10;
        if (!IsExif(segment))
        {
            return;
        }
        var bigEndian = segment[tiff] == 'M' && segment[tiff + 1] == 'M';
        if (!bigEndian && !(segment[tiff] == 'I' && segment[tiff + 1] == 'I'))
        {
            return;
        }
        uint U32(long i) => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan((int)i)) : BinaryPrimitives.ReadUInt32LittleEndian(segment.AsSpan((int)i));
        ushort U16(long i) => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan((int)i)) : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan((int)i));
        long Find(long ifd, ushort tag)
        {
            if (ifd + 2 > segment.Length)
            {
                return -1;
            }
            var count = U16(ifd);
            for (var i = 0; i < count; i++)
            {
                var entry = ifd + 2 + (i * 12);
                if (entry + 12 > segment.Length)
                {
                    break;
                }
                if (U16(entry) == tag)
                {
                    return entry;
                }
            }
            return -1;
        }
        var pointer = Find(tiff + (long)U32(tiff + 4), 0x8769);
        if (pointer < 0)
        {
            return;
        }
        var exifIfd = tiff + (long)U32(pointer + 8);
        foreach (var (tag, value) in new[] { ((ushort)0xA002, width), ((ushort)0xA003, height) })
        {
            var entry = Find(exifIfd, tag);
            if (entry < 0 || U32(entry + 4) != 1)
            {
                continue;
            }
            var span = segment.AsSpan((int)entry + 8);
            switch (U16(entry + 2))
            {
                case 3 when value <= ushort.MaxValue:
                    if (bigEndian)
                    {
                        BinaryPrimitives.WriteUInt16BigEndian(span, (ushort)value);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)value);
                    }
                    break;
                case 4:
                    if (bigEndian)
                    {
                        BinaryPrimitives.WriteUInt32BigEndian(span, (uint)value);
                    }
                    else
                    {
                        BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)value);
                    }
                    break;
            }
        }
    }

    private static int TypeSize(ushort type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 => 4,
        5 or 10 or 12 => 8,
        _ => 1,
    };

    /// <summary>Where the GPS directory of an EXIF segment is (tag 0x8825 of IFD0) and how many entries it has; null: none.</summary>
    private static (int At, int Entries, bool BigEndian)? GpsDirectory(byte[] segment)
    {
        const int tiff = 10;
        if (!IsExif(segment))
        {
            return null;
        }
        var bigEndian = segment[tiff] == 'M' && segment[tiff + 1] == 'M';
        if (!bigEndian && !(segment[tiff] == 'I' && segment[tiff + 1] == 'I'))
        {
            return null;
        }
        uint U32(int i) => bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(segment.AsSpan(i)) : BinaryPrimitives.ReadUInt32LittleEndian(segment.AsSpan(i));
        ushort U16(int i) => bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(i)) : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan(i));
        var ifd = tiff + (long)U32(tiff + 4);
        if (ifd + 2 > segment.Length)
        {
            return null;
        }
        var count = U16((int)ifd);
        for (var i = 0; i < count; i++)
        {
            var entry = (int)ifd + 2 + (i * 12);
            if (entry + 12 > segment.Length)
            {
                break;
            }
            if (U16(entry) == 0x8825)
            {
                var at = tiff + (long)U32(entry + 8);
                return at + 2 <= segment.Length ? ((int)at, U16((int)at), bigEndian) : null;
            }
        }
        return null;
    }

    /// <summary>The EXIF orientation of an APP1 segment (marker included); 0 when it has none.</summary>
    public static int OrientationOf(byte[] segment)
    {
        var (at, bigEndian) = FindOrientation(segment);
        return at <= 0 ? 0
            : bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(segment.AsSpan(at))
            : BinaryPrimitives.ReadUInt16LittleEndian(segment.AsSpan(at));
    }

    internal static void SetOrientation(byte[] segment, ushort value)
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
