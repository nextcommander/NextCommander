using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.Columns;

/// <summary>Where and when a photo was taken (either may be missing).</summary>
public sealed record PhotoPlace(GeoPoint? Location, DateTime? Taken);

/// <summary>
/// The GPS place of a photo from its EXIF data (MetadataExtractor), with its date taken, for the map of photos (user's
/// request, 6 December 2026). A place of 0, 0 counts as none (cameras without a fix write it).
/// </summary>
public static class PhotoLocations
{
    /// <summary>The place and date taken of the picture in <paramref name="stream"/> (null: not a picture it can read).</summary>
    public static PhotoPlace? Read(Stream stream)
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
        GeoPoint? location = null;
        foreach (var gps in directories.OfType<GpsDirectory>())
        {
            if (gps.TryGetGeoLocation(out var place) && new GeoPoint(place.Latitude, place.Longitude) is { IsValid: true } point)
            {
                location = point;
                break;
            }
        }
        DateTime? taken = null;
        foreach (var sub in directories.OfType<ExifSubIfdDirectory>())
        {
            if (sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var time))
            {
                taken = time;
                break;
            }
        }
        return new PhotoPlace(location, taken);
    }

    /// <summary>The place of an entry through its provider (null: not a picture read here, or it could not be read).</summary>
    public static Task<PhotoPlace?> ReadAsync(VfsEntry entry, ProviderRegistry registry, CancellationToken cancellationToken) =>
        PhotoDates.ReadWithAsync(entry, registry, Read, cancellationToken);
}
