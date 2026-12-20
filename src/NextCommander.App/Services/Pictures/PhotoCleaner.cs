using System.Buffers.Binary;
using System.Text;
using NextCommander.Core.Documents;
using NextCommander.Core.Imaging;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The personal data of a JPEG, PNG or WebP taken out without touching its picture (user's request, 20 December 2026;
/// <see cref="PersonalDataJob"/>): only the place (the EXIF GPS directory, an XMP packet naming one), or everything
/// (EXIF, XMP, IPTC, comments, text chunks); the orientation is written back alone so the picture still stands upright,
/// and the color profile stays.
/// </summary>
public static class PhotoCleaner
{
    /// <summary>The cleaned picture; null when it is another format or has nothing to take out.</summary>
    public static byte[]? Clean(byte[] picture, PersonalDataScope scope)
    {
        var format = JpegMetadata.IsJpeg(picture) ? PictureFormat.Jpeg
            : PngMetadata.IsPng(picture) ? PictureFormat.Png
            : WebpMetadata.IsWebp(picture) ? PictureFormat.Webp
            : (PictureFormat?)null;
        if (format is not { } kind)
        {
            return null;
        }
        var own = PhotoMetadata.Read(picture);
        byte[] result;
        if (scope == PersonalDataScope.Location)
        {
            if (own is null)
            {
                return null;
            }
            var exif = own.Exif;
            var changed = false;
            if (exif is not null && Segment(exif) is var segment && JpegMetadata.HasGps(segment))
            {
                JpegMetadata.RemoveGps(segment);
                exif = segment[10..];
                changed = true;
            }
            var xmp = own.Xmp;
            if (xmp is not null && Encoding.UTF8.GetString(xmp).Contains("GPS", StringComparison.Ordinal))
            {
                xmp = null; // as the picture tool does: a packet naming a place is left out
                changed = true;
            }
            if (!changed)
            {
                return null;
            }
            result = new PhotoMetadata(exif, xmp).WriteInto(Bare(picture, kind, everything: false), kind);
        }
        else
        {
            var orientation = own?.Exif is { } tiff ? JpegMetadata.OrientationOf(Segment(tiff)) : 0;
            var kept = orientation is > 1 and <= 8 ? new PhotoMetadata(OrientationOnly((ushort)orientation), null) : new PhotoMetadata(null, null);
            result = kept.WriteInto(Bare(picture, kind, everything: true), kind);
        }
        return result.AsSpan().SequenceEqual(picture) ? null : result;
    }

    private static byte[] Bare(byte[] picture, PictureFormat format, bool everything) => format switch
    {
        PictureFormat.Jpeg => JpegMetadata.WithoutPhotoData(picture, everything),
        PictureFormat.Png => PngMetadata.WithoutPhotoData(picture, everything),
        _ => WebpMetadata.WithoutPhotoData(picture),
    };

    /// <summary>A TIFF block in an APP1 segment's shape, so the segment helpers work on it.</summary>
    private static byte[] Segment(byte[] tiff)
    {
        var segment = new byte[10 + tiff.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
        tiff.CopyTo(segment, 10);
        return segment;
    }

    /// <summary>A little-endian TIFF block whose IFD0 holds only the orientation.</summary>
    internal static byte[] OrientationOnly(ushort orientation)
    {
        var block = new byte[8 + 2 + 12 + 4];
        "II"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(8), 1); // one entry
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(10), 0x0112); // Orientation
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(12), 3); // SHORT
        BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(14), 1); // one value
        BinaryPrimitives.WriteUInt16LittleEndian(block.AsSpan(18), orientation);
        // the next IFD's offset: 0 (the last four bytes)
        return block;
    }
}
