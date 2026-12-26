using System.Buffers.Binary;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// A JPEG turned by 90° without loss (the gallery's R / Shift+R, user's request 20 December 2026): only the EXIF
/// orientation value is changed in place (one is added to a JPEG without EXIF data), the picture's bytes stay as they are.
/// </summary>
public static class JpegOrientation
{
    // the orientation after a turn of 90° clockwise, by the orientation before (1-8; 2, 4, 5, 7 are mirrored)
    private static readonly int[] s_clockwise = [0, 6, 7, 8, 5, 2, 3, 4, 1];

    private static readonly int[] s_counterclockwise = [0, 8, 5, 6, 7, 4, 1, 2, 3];

    /// <summary>The EXIF orientation of a picture of <paramref name="orientation"/> turned once more.</summary>
    public static int Turned(int orientation, bool clockwise) =>
        orientation is < 1 or > 8 ? orientation : (clockwise ? s_clockwise : s_counterclockwise)[orientation];

    /// <summary>
    /// Turns the local JPEG <paramref name="path"/> by 90° without touching the picture's bytes: its EXIF orientation is
    /// changed in place, or, in a JPEG without EXIF data, an EXIF segment holding only the orientation is put in after
    /// the JFIF header (20 December 2026; the file is written again, the same file so its tags and rights stay).
    /// Throws an <see cref="IOException"/> saying why it cannot be turned.
    /// </summary>
    public static void Turn(string path, bool clockwise)
    {
        long insertAt;
        using (var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
        {
            Span<byte> head = stackalloc byte[4];
            if (file.Read(head[..2]) != 2 || head[0] != 0xFF || head[1] != 0xD8)
            {
                throw new IOException(Core.Localization.Localizer.T("This file is not a JPEG picture."));
            }
            insertAt = 2;
            var sawExif = false;
            for (var segments = 0; ; segments++)
            {
                var start = file.Position;
                if (segments >= 64 || file.Read(head) != 4 || head[0] != 0xFF)
                {
                    break;
                }
                var marker = head[1];
                var length = (head[2] << 8) | head[3];
                if (marker is 0xDA or 0xD9 || length < 2)
                {
                    break; // the picture data starts
                }
                if (marker == 0xE0 && segments == 0)
                {
                    insertAt = start + 2 + length; // JFIF stays the first segment
                }
                if (marker != 0xE1)
                {
                    file.Position = start + 2 + length;
                    continue;
                }
                var segment = new byte[length + 2];
                head.CopyTo(segment);
                if (file.Read(segment, 4, length - 2) != length - 2)
                {
                    break;
                }
                sawExif |= segment.AsSpan(4).StartsWith("Exif\0\0"u8);
                var orientation = JpegMetadata.OrientationOf(segment);
                if (orientation is < 1 or > 8)
                {
                    file.Position = start + 2 + length; // an XMP segment, or EXIF without an orientation
                    continue;
                }
                JpegMetadata.SetOrientation(segment, (ushort)Turned(orientation, clockwise));
                file.Position = start;
                file.Write(segment);
                return;
            }
            if (sawExif)
            {
                throw new IOException(Core.Localization.Localizer.T("Its EXIF data has no orientation value to change."));
            }
        }
        InsertSegment(path, insertAt, OrientationSegment((ushort)Turned(1, clockwise)));
    }

    /// <summary>An APP1 segment of EXIF data holding only the orientation (a little-endian TIFF block with one IFD0 entry).</summary>
    internal static byte[] OrientationSegment(ushort orientation)
    {
        var segment = new byte[2 + 2 + 6 + 8 + 2 + 12 + 4];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(segment.Length - 2));
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        var tiff = segment.AsSpan(10);
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[2..], 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff[4..], 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[8..], 1); // one entry
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[10..], 0x0112); // Orientation
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[12..], 3); // SHORT
        BinaryPrimitives.WriteUInt32LittleEndian(tiff[14..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff[18..], orientation);
        // the next IFD's offset stays 0
        return segment;
    }

    /// <summary>
    /// <paramref name="segment"/> put into the file at <paramref name="at"/>: the new bytes made in a temp file beside it,
    /// then copied over the same file (a crash in between leaves the temp file whole).
    /// </summary>
    private static void InsertSegment(string path, long at, byte[] segment)
    {
        var temp = path + ".nc-turn";
        try
        {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var output = new FileStream(temp, FileMode.Create, FileAccess.Write);
            var buffer = new byte[81920];
            var left = at;
            while (left > 0)
            {
                var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                if (read <= 0)
                {
                    throw new EndOfStreamException();
                }
                output.Write(buffer, 0, read);
                left -= read;
            }
            output.Write(segment);
            source.CopyTo(output);
        }
        catch
        {
            File.Delete(temp); // the picture is untouched
            throw;
        }
        // from here on the temp file holds the whole turned picture: it is kept when copying it back fails
        using (var source = new FileStream(temp, FileMode.Open, FileAccess.Read))
        using (var output = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read))
        {
            source.CopyTo(output);
            output.SetLength(output.Position);
        }
        File.Delete(temp);
    }
}
