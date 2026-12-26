using NextCommander.Core.Imaging;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using SkiaSharp;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The perceptual hash of a picture file for the similar-pictures search (<see cref="PerceptualHash"/>): decoded
/// scaled down by SkiaSharp (a JPEG at 1/8 while decoding), turned upright by the camera's orientation, as gray; HEIC
/// and camera RAW through <see cref="SystemPictureConverter"/> when this computer has a converter.
/// </summary>
public static class PictureFingerprints
{
    /// <summary>The longest side decoded: enough for a 9 × 8 grid, small enough to be quick.</summary>
    private const int DecodeSide = 256;

    /// <summary>Whether the search reads this file (the kinds the picture tool reads).</summary>
    public static bool Handles(VfsEntry entry) => !entry.IsDirectory && entry.Extension.Length > 0 && PictureProcessor.CanRead(entry.Extension);

    /// <summary>The fingerprint of the file; null when it is not a picture that can be read.</summary>
    public static async Task<PictureFingerprint?> ReadAsync(ProviderRegistry registry, VfsEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Size > PictureProcessor.MaxFileBytes)
        {
            return null;
        }
        byte[] data;
        await using (var stream = await registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false))
        {
            data = await LimitedRead.ReadAllAsync(stream, PictureProcessor.MaxFileBytes, entry.Name, cancellationToken).ConfigureAwait(false);
        }
        if (SystemPictureConverter.Handles(entry.Extension))
        {
            if (!SystemPictureConverter.Available(entry.Extension))
            {
                return null;
            }
            data = await SystemPictureConverter.ToJpegAsync(data, entry.Extension, cancellationToken).ConfigureAwait(false);
        }
        return FromBytes(data);
    }

    /// <summary>The fingerprint of an encoded picture; null when SkiaSharp cannot read it.</summary>
    public static PictureFingerprint? FromBytes(byte[] data)
    {
        if (PictureProcessor.Info(data) is not { } info)
        {
            return null;
        }
        SKBitmap bitmap;
        try
        {
            bitmap = PictureProcessor.Preview(data, DecodeSide, new PictureOptions { AutoOrient = true }, applied: true);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        using (bitmap)
        {
            var hash = PerceptualHash.DHash(Gray(bitmap), bitmap.Width, bitmap.Height);
            return info.Sideways ? new PictureFingerprint(hash, info.Height, info.Width) : new PictureFingerprint(hash, info.Width, info.Height);
        }
    }

    /// <summary>The brightness of each pixel (transparent parts as white, as a viewer shows them on a light page).</summary>
    internal static byte[] Gray(SKBitmap bitmap)
    {
        var gray = new byte[bitmap.Width * bitmap.Height];
        var pixels = bitmap.Pixels; // unpremultiplied SKColor
        for (var i = 0; i < gray.Length; i++)
        {
            var c = pixels[i];
            var luma = (299 * c.Red + 587 * c.Green + 114 * c.Blue) / 1000;
            gray[i] = (byte)((luma * c.Alpha + 255 * (255 - c.Alpha)) / 255);
        }
        return gray;
    }
}
