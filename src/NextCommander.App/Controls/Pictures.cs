using Avalonia;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace NextCommander.App.Controls;

/// <summary>Pictures decoded for viewing, no bigger than needed (memory audit, 4 December 2026).</summary>
public static class Pictures
{
    /// <summary>
    /// The most pixels a viewed picture is decoded to (16 MP, 64 MB): a 50 MP photo decoded whole took ~200 MB, again at
    /// every cursor stop in Quick View.
    /// </summary>
    public const long MaxPixels = 16L * 1000 * 1000;

    /// <summary>
    /// The picture of <paramref name="stream"/> (seekable), scaled down to <see cref="MaxPixels"/> when it is bigger;
    /// <paramref name="size"/> is its own size.
    /// </summary>
    public static Bitmap Decode(Stream stream, out PixelSize size, long maxPixels = MaxPixels)
    {
        var start = stream.Position;
        size = default;
        try
        {
            using var codec = SKCodec.Create(new SKManagedStream(stream, disposeManagedStream: false));
            if (codec is not null)
            {
                size = new PixelSize(codec.Info.Width, codec.Info.Height);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidOperationException)
        {
            // Avalonia says why below
        }
        stream.Position = start;
        if (size.Width <= 0 || size.Height <= 0 || (long)size.Width * size.Height <= maxPixels)
        {
            var bitmap = new Bitmap(stream);
            size = bitmap.PixelSize;
            return bitmap;
        }
        var scale = Math.Sqrt((double)maxPixels / ((long)size.Width * size.Height));
        return size.Width >= size.Height
            ? Bitmap.DecodeToWidth(stream, Math.Max(1, (int)(size.Width * scale)), BitmapInterpolationMode.HighQuality)
            : Bitmap.DecodeToHeight(stream, Math.Max(1, (int)(size.Height * scale)), BitmapInterpolationMode.HighQuality);
    }
}
