using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using NextCommander.Core.Vfs;

namespace NextCommander.Columns;

/// <summary>
/// When a photo was taken, from its EXIF data (MetadataExtractor: JPEG, TIFF, HEIF, PNG, WebP, RAW ...): the original
/// time, else the digitized one, else IFD0's date and time. For renaming by the date taken (user's request,
/// 6 December 2026).
/// </summary>
public static class PhotoDates
{
    /// <summary>The kinds of files a date taken is looked for in (others are not read).</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "jpe", "png", "webp", "tif", "tiff", "heic", "heif", "avif",
        "cr2", "cr3", "nef", "arw", "dng", "orf", "rw2", "raf", "pef", "srw",
    };

    /// <summary>The date taken of the picture in <paramref name="stream"/> (null: none, or not a picture it can read).</summary>
    public static DateTime? Read(Stream stream)
    {
        IReadOnlyList<MetadataExtractor.Directory> directories;
        try
        {
            directories = ImageMetadataReader.ReadMetadata(stream);
        }
        catch (Exception ex) when (ex is ImageProcessingException or MetadataException or IOException or ArgumentException)
        {
            return null;
        }
        foreach (var sub in directories.OfType<ExifSubIfdDirectory>())
        {
            if (sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken)
                || sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeDigitized, out taken))
            {
                return taken;
            }
        }
        foreach (var ifd0 in directories.OfType<ExifIfd0Directory>())
        {
            if (ifd0.TryGetDateTime(ExifDirectoryBase.TagDateTime, out var time))
            {
                return time;
            }
        }
        return null;
    }

    /// <summary>The date taken of an entry through its provider (null: no picture, no date, or it could not be read).</summary>
    public static Task<DateTime?> ReadAsync(VfsEntry entry, ProviderRegistry registry, CancellationToken cancellationToken) =>
        ReadWithAsync(entry, registry, Read, cancellationToken);

    /// <summary>
    /// <paramref name="read"/> on the picture of an entry through its provider (null: not a kind of picture read here, or
    /// it could not be read); a stream that cannot seek (a server, an archive) is copied first.
    /// </summary>
    internal static async Task<T?> ReadWithAsync<T>(VfsEntry entry, ProviderRegistry registry, Func<Stream, T?> read, CancellationToken cancellationToken)
    {
        if (entry.IsDirectory || !Extensions.Contains(entry.Extension))
        {
            return default;
        }
        try
        {
            await using var stream = await registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
            if (stream.CanSeek)
            {
                return await Task.Run(() => read(stream), cancellationToken).ConfigureAwait(false);
            }
            await using var copy = await Core.Text.SpooledCopy.CopyAsync(stream, cancellationToken).ConfigureAwait(false);
            return await Task.Run(() => read(copy), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return default;
        }
    }
}
