using NextCommander.Core.Imaging;
using SkiaSharp;

namespace NextCommander.App.Services.Pictures;

/// <summary>A picture the tool made: its bytes, extension and size.</summary>
public sealed record PictureResult(byte[] Data, PictureFormat Format, int Width, int Height);

/// <summary>
/// The picture tool's work on one picture (user's request, 6 December 2026), through SkiaSharp: decoded (an animated
/// GIF: its first frame), turned the way the camera's orientation says, turned / mirrored as asked, resized with a
/// Mitchell filter, written as JPEG / PNG / WebP. A JPEG written from a JPEG keeps its EXIF (and XMP) segments.
/// </summary>
public static class PictureProcessor
{
    /// <summary>The kinds of pictures the tool reads.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "jfif", "png", "webp", "gif", "bmp",
    };

    /// <summary>The largest picture file read (a bigger one is refused with a message, not read into memory).</summary>
    public const long MaxFileBytes = 512L * 1024 * 1024;

    /// <summary>The most pixels a picture may have (a bigger one would need gigabytes to decode).</summary>
    public const long MaxPixels = 300L * 1000 * 1000;

    public static bool CanRead(string extension) => Extensions.Contains(extension);

    /// <summary>Makes the picture <paramref name="data"/> (a file of <paramref name="extension"/>) as <paramref name="options"/> say.</summary>
    /// <exception cref="InvalidDataException">Not a picture SkiaSharp can read, or too large.</exception>
    public static PictureResult Process(byte[] data, string extension, PictureOptions options)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData) ?? throw new InvalidDataException("This is not a picture the tool can read.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            throw new InvalidDataException($"The picture is too large ({codec.Info.Width} × {codec.Info.Height}).");
        }
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888,
            codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        try
        {
            var decoded = codec.GetPixels(info, bitmap.GetPixels());
            if (decoded is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                throw new InvalidDataException($"The picture could not be read ({decoded}).");
            }

            // the camera's orientation first, then the turn asked for
            var origin = codec.EncodedOrigin;
            var turned = false;
            if (options.AutoOrient && origin != SKEncodedOrigin.TopLeft)
            {
                var (degrees, flip) = TurnOf(origin);
                Replace(ref bitmap, Transform(bitmap, degrees, flip));
                turned = true;
            }
            if (options.Rotation != PictureRotation.None)
            {
                var (degrees, flip) = TurnOf(options.Rotation);
                Replace(ref bitmap, Transform(bitmap, degrees, flip));
            }

            var (width, height) = options.TargetSize(bitmap.Width, bitmap.Height);
            if (width != bitmap.Width || height != bitmap.Height)
            {
                var resized = bitmap.Resize(new SKImageInfo(width, height, bitmap.ColorType, bitmap.AlphaType), new SKSamplingOptions(SKCubicResampler.Mitchell))
                    ?? throw new InvalidDataException("The picture could not be resized.");
                Replace(ref bitmap, resized);
            }

            var format = options.FormatFor(extension);
            var output = Encode(bitmap, format, options.Quality);
            if (format == PictureFormat.Jpeg && options.KeepMetadata && JpegMetadata.IsJpeg(data))
            {
                // the EXIF says "upright" once the pixels were turned by it
                output = JpegMetadata.CopySegments(data, output, resetOrientation: turned);
            }
            return new PictureResult(output, format, bitmap.Width, bitmap.Height);
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    private static void Replace(ref SKBitmap bitmap, SKBitmap next)
    {
        bitmap.Dispose();
        bitmap = next;
    }

    /// <summary>The bytes of <paramref name="bitmap"/> as <paramref name="format"/>; a JPEG of a picture with transparency is put on white.</summary>
    private static byte[] Encode(SKBitmap bitmap, PictureFormat format, int quality)
    {
        quality = Math.Clamp(quality, 1, 100);
        using var image = format == PictureFormat.Jpeg && bitmap.AlphaType != SKAlphaType.Opaque ? OnWhite(bitmap) : SKImage.FromBitmap(bitmap);
        var skFormat = format switch
        {
            PictureFormat.Jpeg => SKEncodedImageFormat.Jpeg,
            PictureFormat.Webp => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png,
        };
        using var encoded = image.Encode(skFormat, format == PictureFormat.Png ? 100 : quality)
            ?? throw new InvalidDataException($"The picture could not be written as {format}.");
        return encoded.ToArray();
    }

    private static SKImage OnWhite(SKBitmap bitmap)
    {
        using var surface = SKSurface.Create(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawBitmap(bitmap, 0, 0);
        return surface.Snapshot();
    }

    /// <summary>
    /// The turn (clockwise) and then mirror that shows a picture of EXIF orientation <paramref name="origin"/> upright
    /// (2: mirror, 3: 180°, 4: 180° + mirror, 5: 90° + mirror, 6: 90°, 7: 270° + mirror, 8: 270°).
    /// </summary>
    public static (int Degrees, bool Flip) TurnOf(SKEncodedOrigin origin) => origin switch
    {
        SKEncodedOrigin.TopRight => (0, true),
        SKEncodedOrigin.BottomRight => (180, false),
        SKEncodedOrigin.BottomLeft => (180, true),
        SKEncodedOrigin.LeftTop => (90, true),
        SKEncodedOrigin.RightTop => (90, false),
        SKEncodedOrigin.RightBottom => (270, true),
        SKEncodedOrigin.LeftBottom => (270, false),
        _ => (0, false),
    };

    private static (int Degrees, bool Flip) TurnOf(PictureRotation rotation) => rotation switch
    {
        PictureRotation.Right => (90, false),
        PictureRotation.Half => (180, false),
        PictureRotation.Left => (270, false),
        PictureRotation.FlipHorizontal => (0, true),
        PictureRotation.FlipVertical => (180, true),
        _ => (0, false),
    };

    /// <summary>The picture turned <paramref name="degrees"/> clockwise (a multiple of 90), then mirrored left to right.</summary>
    public static SKBitmap Transform(SKBitmap source, int degrees, bool flip)
    {
        var (width, height) = degrees % 180 == 0 ? (source.Width, source.Height) : (source.Height, source.Width);
        var result = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        // the calls apply to the drawing last first: centered, turned, put in the middle, then mirrored
        if (flip)
        {
            canvas.Translate(width, 0);
            canvas.Scale(-1, 1);
        }
        canvas.Translate(width / 2f, height / 2f);
        canvas.RotateDegrees(degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        canvas.DrawBitmap(source, 0, 0);
        return result;
    }
}
