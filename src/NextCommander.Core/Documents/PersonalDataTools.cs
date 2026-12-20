namespace NextCommander.Core.Documents;

/// <summary>
/// The programs the personal data cleaning hands what it cannot do itself to (user's request, 20 December 2026):
/// exiftool for HEIC / HEIF / AVIF / TIFF photos and camera RAW files, qpdf to unpack a PDF whose data sits in a
/// compressed part (then cleaned as usual and packed again). Only the arguments are made here; the job runs them.
/// </summary>
public static class PersonalDataTools
{
    /// <summary>Photos read and written by exiftool only.</summary>
    private static readonly HashSet<string> s_toolPhotos = new(StringComparer.OrdinalIgnoreCase)
    {
        "heic", "heif", "hif", "avif", "tif", "tiff",
    };

    /// <summary>Camera RAW files (exiftool; only the data that names people and places is taken out of them).</summary>
    private static readonly HashSet<string> s_raw = new(StringComparer.OrdinalIgnoreCase)
    {
        "dng", "cr2", "cr3", "crw", "nef", "nrw", "arw", "srf", "sr2", "orf", "rw2", "raf", "pef", "srw", "x3f", "3fr",
        "erf", "kdc", "mrw", "rwl", "iiq", "gpr",
    };

    /// <summary>The tags naming a place besides the GPS ones (IPTC and XMP; exiftool's names, every group).</summary>
    private static readonly string[] s_placeTags =
    [
        "City", "State", "Province-State", "Country", "CountryCode", "Country-PrimaryLocationName", "Country-PrimaryLocationCode",
        "Sub-location", "Location", "LocationCreated", "LocationShown",
    ];

    /// <summary>The tags of a RAW file that name people or a camera's owner.</summary>
    private static readonly string[] s_rawPeopleTags =
    [
        "Artist", "Copyright", "OwnerName", "CameraOwnerName", "SerialNumber", "BodySerialNumber", "LensSerialNumber",
        "InternalSerialNumber", "UserComment", "ImageDescription",
    ];

    /// <summary>Whether a photo of this extension (without the dot) is cleaned through exiftool.</summary>
    public static bool NeedsExifTool(string extension) => s_toolPhotos.Contains(extension) || s_raw.Contains(extension);

    /// <summary>Whether the extension is a camera RAW file's.</summary>
    public static bool IsRaw(string extension) => s_raw.Contains(extension);

    /// <summary>
    /// exiftool's arguments writing <paramref name="source"/> cleaned into <paramref name="target"/> (a new file): the
    /// place only, or everything but the orientation and the color profile; a RAW file keeps its camera data (a raw
    /// converter needs it) and loses the people, serial numbers, XMP, IPTC and place.
    /// </summary>
    public static IReadOnlyList<string> ExifToolArguments(string source, string target, PersonalDataScope scope)
    {
        var args = new List<string> { "-q", "-q", "-m", "-P" };
        var extension = Path.GetExtension(source).TrimStart('.');
        if (scope == PersonalDataScope.Location)
        {
            args.Add("-gps:all=");
            args.Add("-xmp:gps*=");
            args.AddRange(s_placeTags.Select(t => "-" + t + "="));
        }
        else if (IsRaw(extension))
        {
            args.AddRange(["-gps:all=", "-xmp:all=", "-iptc:all="]);
            args.AddRange(s_rawPeopleTags.Concat(s_placeTags).Select(t => "-" + t + "="));
        }
        else
        {
            args.AddRange(["-all=", "-tagsfromfile", "@", "-Orientation", "-ICC_Profile"]);
        }
        args.AddRange(["-o", target, source]);
        return args;
    }

    /// <summary>qpdf's arguments writing <paramref name="source"/> with its parts unpacked into <paramref name="target"/>.</summary>
    public static IReadOnlyList<string> QpdfUnpack(string source, string target) =>
        ["--stream-data=uncompress", "--object-streams=disable", source, target];

    /// <summary>qpdf's arguments packing <paramref name="source"/> again into <paramref name="target"/>.</summary>
    public static IReadOnlyList<string> QpdfPack(string source, string target) =>
        ["--compress-streams=y", "--recompress-flate", "--object-streams=generate", source, target];

    /// <summary>Whether qpdf's exit code means the file was written (3: with warnings).</summary>
    public static bool QpdfWrote(int exitCode) => exitCode is 0 or 3;
}
