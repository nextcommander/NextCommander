using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using NextCommander.Core.Imaging;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The photo data a picture carries, whatever its format (user's request, 7 December 2026): the EXIF data as a TIFF
/// block and the XMP packet, read from a JPEG (APP1), a PNG (eXIf, iTXt) or a WebP (EXIF, XMP chunks), prepared for the
/// new picture (orientation upright once the pixels were turned by it, the place taken out when asked, the new pixel
/// size) and written into a JPEG, PNG or WebP SkiaSharp made.
/// </summary>
public sealed partial record PhotoMetadata(byte[]? Exif, byte[]? Xmp)
{
    /// <summary>The longest TIFF block a JPEG's APP1 segment holds (after its length and "Exif\0\0").</summary>
    private const int MaxJpegExif = ushort.MaxValue - 2 - 6;

    private static readonly byte[] s_xmpHeader = Encoding.ASCII.GetBytes("http://ns.adobe.com/xap/1.0/\0");

    public bool IsEmpty => Exif is null && Xmp is null;

    /// <summary>The photo data of a JPEG, PNG or WebP (null: none, or another format).</summary>
    public static PhotoMetadata? Read(byte[] data)
    {
        byte[]? exif = null;
        byte[]? xmp = null;
        if (JpegMetadata.IsJpeg(data))
        {
            foreach (var segment in JpegMetadata.App1Segments(data))
            {
                if (exif is null && JpegMetadata.IsExif(segment))
                {
                    exif = segment[10..];
                }
                else if (xmp is null && JpegMetadata.IsXmp(segment) && segment.Length > 4 + s_xmpHeader.Length)
                {
                    xmp = segment[(4 + s_xmpHeader.Length)..];
                }
            }
        }
        else if (PngMetadata.IsPng(data))
        {
            exif = PngMetadata.ExifOf(data);
            xmp = PngMetadata.XmpOf(data);
        }
        else if (WebpMetadata.IsWebp(data))
        {
            exif = WebpMetadata.ExifOf(data);
            xmp = WebpMetadata.XmpOf(data);
        }
        if (exif is { Length: < 8 })
        {
            exif = null;
        }
        return exif is null && xmp is null ? null : new PhotoMetadata(exif, xmp);
    }

    /// <summary>
    /// The data for the new picture: the orientation set upright when <paramref name="resetOrientation"/>, the GPS place
    /// taken out (and an XMP packet holding one left out) when <paramref name="removeLocation"/>, the new pixel size.
    /// </summary>
    public PhotoMetadata Prepared(bool resetOrientation, bool removeLocation, int width, int height)
    {
        byte[]? exif = null;
        if (Exif is not null)
        {
            // the TIFF block in an APP1 segment's shape, so the segment helpers work on it (the length is not read)
            var segment = new byte[10 + Exif.Length];
            segment[0] = 0xFF;
            segment[1] = 0xE1;
            "Exif\0\0"u8.CopyTo(segment.AsSpan(4));
            Exif.CopyTo(segment, 10);
            if (resetOrientation)
            {
                JpegMetadata.SetOrientation(segment, 1);
            }
            if (removeLocation)
            {
                JpegMetadata.RemoveGps(segment);
            }
            JpegMetadata.SetPixelSize(segment, width, height);
            exif = segment[10..];
        }
        byte[]? xmp = null;
        if (Xmp is not null)
        {
            var text = Encoding.UTF8.GetString(Xmp);
            if (!(removeLocation && text.Contains("GPS", StringComparison.Ordinal)))
            {
                if (resetOrientation)
                {
                    text = OrientationAttribute().Replace(text, "${1}1${2}");
                    text = OrientationElement().Replace(text, "${1}1${2}");
                }
                text = SizeAttribute().Replace(text, m => m.Groups[1].Value + (m.Groups[2].Value == "X" ? width : height) + m.Groups[3].Value);
                xmp = Encoding.UTF8.GetBytes(text);
            }
        }
        return new PhotoMetadata(exif, xmp);
    }

    /// <summary>
    /// <paramref name="picture"/> (a JPEG, PNG or WebP file) with its photo data changed as <paramref name="options"/>
    /// say, its picture untouched (user's request, 7 December 2026: no new encoding, nothing lost); null when it is
    /// another format or nothing changes.
    /// </summary>
    public static byte[]? ChangeInPlace(byte[] picture, PictureOptions options)
    {
        var format = JpegMetadata.IsJpeg(picture) ? PictureFormat.Jpeg
            : PngMetadata.IsPng(picture) ? PictureFormat.Png
            : WebpMetadata.IsWebp(picture) ? PictureFormat.Webp
            : (PictureFormat?)null;
        if (format is null || !options.ChangesData)
        {
            return null;
        }
        var own = Read(picture);
        var changed = new PhotoMetadata(ExifEditor.Apply(own?.Exif, options), XmpEditor.Apply(own?.Xmp, options));
        var bare = format switch
        {
            PictureFormat.Jpeg => JpegMetadata.WithoutPhotoData(picture),
            PictureFormat.Png => PngMetadata.WithoutPhotoData(picture),
            _ => WebpMetadata.WithoutPhotoData(picture),
        };
        return changed.WriteInto(bare, format.Value);
    }

    /// <summary><paramref name="encoded"/> (a picture of <paramref name="format"/> SkiaSharp wrote) with this data in it.</summary>
    public byte[] WriteInto(byte[] encoded, PictureFormat format)
    {
        if (IsEmpty)
        {
            return encoded;
        }
        switch (format)
        {
            case PictureFormat.Jpeg:
                var segments = new List<byte[]>();
                if (Exif is { Length: <= MaxJpegExif })
                {
                    segments.Add(Segment("Exif\0\0"u8.ToArray(), Exif));
                }
                if (Xmp is { } xmp && xmp.Length + s_xmpHeader.Length <= ushort.MaxValue - 2)
                {
                    segments.Add(Segment(s_xmpHeader, xmp));
                }
                return JpegMetadata.Insert(encoded, segments);
            case PictureFormat.Png:
                return PngMetadata.AddMetadata(encoded, Exif, Xmp);
            case PictureFormat.Webp:
                return WebpMetadata.AddMetadata(encoded, Exif, Xmp);
            default:
                return encoded;
        }
    }

    private static byte[] Segment(byte[] header, byte[] body)
    {
        var segment = new byte[4 + header.Length + body.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(2 + header.Length + body.Length));
        header.CopyTo(segment, 4);
        body.CopyTo(segment, 4 + header.Length);
        return segment;
    }

    [GeneratedRegex("""(tiff:Orientation=["'])\d(["'])""")]
    private static partial Regex OrientationAttribute();

    [GeneratedRegex("""(<tiff:Orientation>)\d(</tiff:Orientation>)""")]
    private static partial Regex OrientationElement();

    [GeneratedRegex("""(exif:Pixel([XY])Dimension=["'])\d+(["'])""")]
    private static partial Regex SizeAttribute();
}
