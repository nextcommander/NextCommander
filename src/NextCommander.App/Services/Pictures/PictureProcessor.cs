using NextCommander.Core.Imaging;
using SkiaSharp;

namespace NextCommander.App.Services.Pictures;

/// <summary>A picture the tool made: its bytes, format and size.</summary>
public sealed record PictureResult(byte[] Data, PictureFormat Format, int Width, int Height);

/// <summary>What the window shows of a picture before it is made: its stored size and the camera's orientation.</summary>
public sealed record PictureInfo(int Width, int Height, SKEncodedOrigin Origin)
{
    /// <summary>The camera stored it turned by 90° (EXIF 5-8).</summary>
    public bool Sideways => Origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;

    /// <summary>The camera stored it turned or mirrored at all.</summary>
    public bool Turned => Origin != SKEncodedOrigin.TopLeft;
}

/// <summary>
/// The picture tool's work on one picture (user's request, 6 December 2026), through SkiaSharp: decoded (an animated
/// GIF: its first frame), turned the way the camera's orientation says, turned as asked, resized with a Mitchell
/// filter, written as JPEG / PNG / WebP. The photo data (EXIF and XMP of a JPEG, PNG or WebP) goes into the new picture
/// whatever its format (<see cref="PhotoMetadata"/>), without the GPS place when asked.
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

    /// <summary>Whether the tool reads a file of <paramref name="extension"/> (HEIC and RAW only with a converter on this computer).</summary>
    public static bool CanRead(string extension) => Extensions.Contains(extension) || SystemPictureConverter.Available(extension);

    /// <summary>The stored size and the camera's orientation (null: not a picture SkiaSharp reads).</summary>
    public static PictureInfo? Info(byte[] data)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData);
        return codec is null ? null : new PictureInfo(codec.Info.Width, codec.Info.Height, codec.EncodedOrigin);
    }

    /// <summary>Makes the picture <paramref name="data"/> (a file of <paramref name="extension"/>) as <paramref name="options"/> say.</summary>
    /// <exception cref="InvalidDataException">Not a picture SkiaSharp can read, or too large.</exception>
    public static PictureResult Process(byte[] data, string extension, PictureOptions options)
    {
        var bitmap = Decode(data, maxSide: 0, out var origin);
        try
        {
            var turned = Turn(ref bitmap, origin, options, applied: true);
            var (width, height, _) = options.TargetSize(bitmap.Width, bitmap.Height);
            if (width != bitmap.Width || height != bitmap.Height)
            {
                var resized = bitmap.Resize(new SKImageInfo(width, height, bitmap.ColorType, bitmap.AlphaType), new SKSamplingOptions(SKCubicResampler.Mitchell))
                    ?? throw new InvalidDataException("The picture could not be resized.");
                Replace(ref bitmap, resized);
            }

            var format = options.FormatFor(extension);
            // AVIF: a PNG here (the photo data written into it), turned into AVIF by ProcessAsync
            var output = Encode(bitmap, format == PictureFormat.Avif ? PictureFormat.Png : format, options.Quality);
            // the EXIF says "upright" once the pixels were turned by it, and the new size
            var metadata = options.KeepMetadata && PhotoMetadata.Read(data) is { } read
                ? read.Prepared(resetOrientation: turned, options.RemoveLocation, bitmap.Width, bitmap.Height)
                : null;
            if (options.ChangesData)
            {
                // the author, copyright, description and dates asked for (without the picture's own data: only these)
                metadata = new PhotoMetadata(ExifEditor.Apply(metadata?.Exif, options), XmpEditor.Apply(metadata?.Xmp, options));
            }
            if (metadata is not null)
            {
                output = metadata.WriteInto(output, format == PictureFormat.Avif ? PictureFormat.Png : format);
            }
            return new PictureResult(output, format, bitmap.Width, bitmap.Height);
        }
        finally
        {
            bitmap.Dispose();
        }
    }

    /// <summary>
    /// <see cref="Process"/>, and for AVIF its PNG turned into AVIF by a program of the system (SkiaSharp 3.119 cannot
    /// write AVIF; 7 December 2026).
    /// </summary>
    public static async Task<PictureResult> ProcessAsync(byte[] data, string extension, PictureOptions options, CancellationToken cancellationToken)
    {
        var result = await Task.Run(() => Process(data, extension, options), cancellationToken).ConfigureAwait(false);
        return result.Format == PictureFormat.Avif
            ? result with { Data = await SystemPictureConverter.ToAvifAsync(result.Data, options.Quality, cancellationToken).ConfigureAwait(false) }
            : result;
    }

    /// <summary>
    /// A small picture for the window, at most <paramref name="maxSide"/> pixels: as the camera stored it, or with
    /// <paramref name="applied"/> turned as the settings say.
    /// </summary>
    public static SKBitmap Preview(byte[] data, int maxSide, PictureOptions options, bool applied)
    {
        var bitmap = Decode(data, maxSide, out var origin);
        Turn(ref bitmap, origin, options, applied);
        return bitmap;
    }

    /// <summary>A small picture already decoded, turned again as the settings say (the strip follows the settings without reading the files again).</summary>
    public static SKBitmap Turned(SKBitmap stored, SKEncodedOrigin origin, PictureOptions options)
    {
        var bitmap = stored.Copy();
        Turn(ref bitmap, origin, options, applied: true);
        return bitmap;
    }

    /// <summary>The picture decoded (scaled down while decoding when <paramref name="maxSide"/> &gt; 0 and the codec can).</summary>
    private static SKBitmap Decode(byte[] data, int maxSide, out SKEncodedOrigin origin)
    {
        using var skData = SKData.CreateCopy(data);
        using var codec = SKCodec.Create(skData) ?? throw new InvalidDataException("This is not a picture the tool can read.");
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            throw new InvalidDataException($"The picture is too large ({codec.Info.Width} × {codec.Info.Height}).");
        }
        origin = codec.EncodedOrigin;
        var size = codec.Info.Size;
        if (maxSide > 0 && Math.Max(size.Width, size.Height) > maxSide)
        {
            size = codec.GetScaledDimensions((float)maxSide / Math.Max(size.Width, size.Height)); // JPEG: 1/2, 1/4, 1/8 while decoding
        }
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888,
            codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        var decoded = codec.GetPixels(info, bitmap.GetPixels());
        if (decoded == SKCodecResult.InvalidScale)
        {
            bitmap.Dispose();
            info = info.WithSize(codec.Info.Width, codec.Info.Height);
            bitmap = new SKBitmap(info);
            decoded = codec.GetPixels(info, bitmap.GetPixels());
        }
        if (decoded is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            bitmap.Dispose();
            throw new InvalidDataException($"The picture could not be read ({decoded}).");
        }
        if (maxSide > 0 && Math.Max(bitmap.Width, bitmap.Height) > maxSide)
        {
            var scale = (double)maxSide / Math.Max(bitmap.Width, bitmap.Height);
            var smaller = bitmap.Resize(new SKImageInfo(Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)), bitmap.ColorType, bitmap.AlphaType),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (smaller is not null)
            {
                Replace(ref bitmap, smaller);
            }
        }
        return bitmap;
    }

    /// <summary>The camera's orientation (when straightening is on) and the turn asked for; true when the camera's was applied.</summary>
    private static bool Turn(ref SKBitmap bitmap, SKEncodedOrigin origin, PictureOptions options, bool applied)
    {
        if (!applied)
        {
            return false;
        }
        var turned = false;
        if (options.AutoOrient && origin != SKEncodedOrigin.TopLeft)
        {
            var (degrees, flip) = TurnOf(origin);
            Replace(ref bitmap, Transform(bitmap, degrees, flip));
            turned = true;
        }
        var extra = options.TurnDegrees;
        if (PictureOptions.IsRightAngle(extra))
        {
            var right = (int)Math.Round(extra) % 360;
            if (right != 0)
            {
                Replace(ref bitmap, Transform(bitmap, right, false));
            }
        }
        else
        {
            Replace(ref bitmap, Rotate(bitmap, extra, options.CropAngle));
        }
        return turned;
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

    /// <summary>
    /// The picture turned by any angle (clockwise), resampled: the whole picture in the box around it with transparent
    /// corners, or with <paramref name="crop"/> the largest upright rectangle inside it (the size
    /// <see cref="PictureOptions.AngleSize"/> gives).
    /// </summary>
    public static SKBitmap Rotate(SKBitmap source, double degrees, bool crop)
    {
        var (width, height) = PictureOptions.AngleSize(source.Width, source.Height, degrees, crop);
        var alpha = crop && source.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul;
        var result = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, alpha));
        using var canvas = new SKCanvas(result);
        canvas.Clear(crop ? SKColors.White : SKColors.Transparent);
        canvas.Translate(width / 2f, height / 2f);
        canvas.RotateDegrees((float)degrees);
        canvas.Translate(-source.Width / 2f, -source.Height / 2f);
        using var image = SKImage.FromBitmap(source);
        using var paint = new SKPaint { IsAntialias = true };
        canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
        return result;
    }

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
