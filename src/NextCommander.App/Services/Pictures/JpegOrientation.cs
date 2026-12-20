namespace NextCommander.App.Services.Pictures;

/// <summary>
/// A JPEG turned by 90° without loss (the gallery's R / Shift+R, user's request 20 December 2026): only the EXIF
/// orientation value is changed in place, the picture's bytes stay as they are; a JPEG without that value is not turned.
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
    /// Turns the local JPEG <paramref name="path"/> by 90°; false when it has no EXIF orientation to change (nothing
    /// written then).
    /// </summary>
    public static bool TryTurn(string path, bool clockwise)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Span<byte> head = stackalloc byte[4];
        if (file.Read(head[..2]) != 2 || head[0] != 0xFF || head[1] != 0xD8)
        {
            return false;
        }
        for (var segments = 0; segments < 64; segments++)
        {
            var start = file.Position;
            if (file.Read(head) != 4 || head[0] != 0xFF)
            {
                return false;
            }
            var marker = head[1];
            var length = (head[2] << 8) | head[3];
            if (marker is 0xDA or 0xD9 || length < 2)
            {
                return false; // the picture data starts: no EXIF before it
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
                return false;
            }
            var orientation = JpegMetadata.OrientationOf(segment);
            if (orientation is < 1 or > 8)
            {
                file.Position = start + 2 + length; // an XMP segment, or EXIF without an orientation
                continue;
            }
            JpegMetadata.SetOrientation(segment, (ushort)Turned(orientation, clockwise));
            file.Position = start;
            file.Write(segment);
            return true;
        }
        return false;
    }
}
