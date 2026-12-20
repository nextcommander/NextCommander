using NextCommander.Core.Imaging;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using SkiaSharp;

namespace NextCommander.App.Services.Pictures;

/// <summary>
/// The gallery's look at a picture (user's request, 20 December 2026): one decoding scaled down to
/// <see cref="Sharpness.AnalysisSide"/>, upright, as gray, gives both its perceptual hash (bursts) and its sharpness
/// (blur); kept in <see cref="Cache"/> by path, size and time while the program runs.
/// </summary>
public static class PictureQualityReader
{
    /// <summary>The pictures measured so far (shared by every gallery).</summary>
    public static PictureQualityCache Cache { get; } = new();

    /// <summary>The quality of the picture; <see cref="PictureQuality.Unreadable"/> when it cannot be read as one.</summary>
    public static async Task<PictureQuality> ReadAsync(ProviderRegistry registry, VfsEntry entry, CancellationToken cancellationToken)
    {
        var key = entry.Path.ToString();
        if (Cache.Get(key, entry.Size, entry.LastWriteTime) is { } kept)
        {
            return kept;
        }
        var quality = await MeasureAsync(registry, entry, cancellationToken).ConfigureAwait(false);
        if (quality is { } made)
        {
            Cache.Set(key, entry.Size, entry.LastWriteTime, made);
        }
        return quality ?? PictureQuality.Unreadable;
    }

    /// <summary>The quality of an encoded picture; null when SkiaSharp cannot read it.</summary>
    public static PictureQuality? FromBytes(byte[] data)
    {
        if (PictureProcessor.Info(data) is not { } info)
        {
            return null;
        }
        SKBitmap bitmap;
        try
        {
            bitmap = PictureProcessor.Preview(data, Sharpness.AnalysisSide, new PictureOptions { AutoOrient = true }, applied: true);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        using (bitmap)
        {
            var gray = PictureFingerprints.Gray(bitmap);
            var hash = PerceptualHash.DHash(gray, bitmap.Width, bitmap.Height);
            var sharpness = Sharpness.Measure(gray, bitmap.Width, bitmap.Height);
            var fingerprint = info.Sideways ? new PictureFingerprint(hash, info.Height, info.Width) : new PictureFingerprint(hash, info.Width, info.Height);
            return new PictureQuality(fingerprint, sharpness);
        }
    }

    private static async Task<PictureQuality?> MeasureAsync(ProviderRegistry registry, VfsEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Size > PictureProcessor.MaxFileBytes || !PictureProcessor.CanRead(entry.Extension))
        {
            return PictureQuality.Unreadable;
        }
        try
        {
            byte[] data;
            await using (var stream = await registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false))
            {
                data = await LimitedRead.ReadAllAsync(stream, PictureProcessor.MaxFileBytes, entry.Name, cancellationToken).ConfigureAwait(false);
            }
            if (SystemPictureConverter.Handles(entry.Extension))
            {
                if (!SystemPictureConverter.Available(entry.Extension))
                {
                    return PictureQuality.Unreadable;
                }
                data = await SystemPictureConverter.ToJpegAsync(data, entry.Extension, cancellationToken).ConfigureAwait(false);
            }
            return FromBytes(data) ?? PictureQuality.Unreadable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return null; // not kept: may be readable another time
        }
    }
}
