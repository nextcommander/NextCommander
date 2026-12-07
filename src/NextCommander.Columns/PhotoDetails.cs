using System.Globalization;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Xmp;

namespace NextCommander.Columns;

/// <summary>A line of a picture's data: what it is (English, translated by the window) and its value.</summary>
public sealed record PhotoFact(string Label, string Value);

/// <summary>A tag of a picture's data as MetadataExtractor names it: its group (directory), name and value.</summary>
public sealed record PhotoTag(string Group, string Name, string Value);

/// <summary>
/// What a picture's data says, for the picture tool (user's request, 7 December 2026): the lines people look for
/// (camera, lens, date taken, exposure, place, program, author, copyright, description) and every tag, through
/// MetadataExtractor.
/// </summary>
public sealed record PhotoDetails(IReadOnlyList<PhotoFact> Summary, IReadOnlyList<PhotoTag> Tags, bool HasExif, bool HasXmp)
{
    /// <summary>The most tags kept (a picture with a huge maker note would fill the window).</summary>
    public const int MaxTags = 400;

    public static readonly PhotoDetails Empty = new([], [], false, false);

    /// <summary>The data of the picture in <paramref name="stream"/> (<see cref="Empty"/>: none, or not a picture it reads).</summary>
    public static PhotoDetails Read(Stream stream)
    {
        IReadOnlyList<MetadataExtractor.Directory> directories;
        try
        {
            directories = ImageMetadataReader.ReadMetadata(stream);
        }
        catch (Exception ex) when (ex is ImageProcessingException or MetadataException or IOException or ArgumentException or NotSupportedException)
        {
            return Empty;
        }

        var ifd0 = directories.OfType<ExifIfd0Directory>().FirstOrDefault();
        var sub = directories.OfType<ExifSubIfdDirectory>().FirstOrDefault();
        var summary = new List<PhotoFact>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                summary.Add(new PhotoFact(label, value.Trim()));
            }
        }
        string? Text(MetadataExtractor.Directory? directory, int tag) => directory?.GetDescription(tag);

        var make = Text(ifd0, ExifDirectoryBase.TagMake)?.Trim();
        var model = Text(ifd0, ExifDirectoryBase.TagModel)?.Trim();
        // a model that already names the maker ("Canon EOS R5") is shown alone
        Add("Camera", make is null ? model : model is null ? make : model.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? model : make + " " + model);
        Add("Lens", Text(sub, ExifDirectoryBase.TagLensModel));
        if (sub is not null && sub.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var taken))
        {
            Add("Date taken", taken.ToString("g", CultureInfo.CurrentCulture));
        }
        var exposure = new[]
        {
            Text(sub, ExifDirectoryBase.TagFNumber),
            Text(sub, ExifDirectoryBase.TagExposureTime),
            Text(sub, ExifDirectoryBase.TagIsoEquivalent) is { } iso ? "ISO " + iso : null,
            Text(sub, ExifDirectoryBase.TagFocalLength),
        }.Where(v => !string.IsNullOrWhiteSpace(v)).ToList();
        Add("Exposure", exposure.Count == 0 ? null : string.Join(" · ", exposure));
        foreach (var gps in directories.OfType<GpsDirectory>())
        {
            if (gps.TryGetGeoLocation(out var place) && !(place.Latitude == 0 && place.Longitude == 0))
            {
                Add("Location", string.Create(CultureInfo.InvariantCulture, $"{place.Latitude:0.00000}, {place.Longitude:0.00000}"));
                break;
            }
        }
        Add("Orientation", ifd0?.TryGetInt32(ExifDirectoryBase.TagOrientation, out var orientation) == true && orientation != 1 ? Text(ifd0, ExifDirectoryBase.TagOrientation) : null);
        Add("Program", Text(ifd0, ExifDirectoryBase.TagSoftware));
        // the EXIF fields, else the XMP ones (macOS's sips moves the author of an AVIF it writes into the XMP)
        var xmpProperties = directories.OfType<XmpDirectory>().FirstOrDefault()?.GetXmpProperties();
        string? FromXmp(string property) =>
            xmpProperties?.FirstOrDefault(p => p.Key.StartsWith(property, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(p.Value)).Value;
        Add("Author", Text(ifd0, ExifDirectoryBase.TagArtist) ?? FromXmp("dc:creator"));
        Add("Copyright", Text(ifd0, ExifDirectoryBase.TagCopyright) ?? FromXmp("dc:rights"));
        Add("Description", Text(ifd0, ExifDirectoryBase.TagImageDescription) ?? FromXmp("dc:description"));

        var tags = new List<PhotoTag>();
        foreach (var directory in directories)
        {
            if (directory is MetadataExtractor.Formats.FileSystem.FileMetadataDirectory or MetadataExtractor.Formats.FileType.FileTypeDirectory)
            {
                continue; // the file's own name, size and time: not the picture's data
            }
            if (directory is XmpDirectory xmp)
            {
                // the XMP properties themselves (MetadataExtractor's own tags only count them): "dc:creator[1]" = "…"
                foreach (var (path, value) in xmp.GetXmpProperties().OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (tags.Count >= MaxTags || string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }
                    tags.Add(new PhotoTag(directory.Name, path, value.Length > 200 ? value[..200] + "…" : value));
                }
                continue;
            }
            foreach (var tag in directory.Tags)
            {
                if (tags.Count >= MaxTags)
                {
                    break;
                }
                var value = tag.Description;
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }
                if (value.Length > 200)
                {
                    value = value[..200] + "…";
                }
                tags.Add(new PhotoTag(directory.Name, tag.Name, value));
            }
        }
        var hasExif = directories.Any(d => d is ExifDirectoryBase or GpsDirectory);
        var hasXmp = directories.OfType<XmpDirectory>().Any();
        return new PhotoDetails(summary, tags, hasExif, hasXmp);
    }
}
