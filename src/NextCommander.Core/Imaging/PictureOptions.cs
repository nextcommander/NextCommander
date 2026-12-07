namespace NextCommander.Core.Imaging;

/// <summary>How the picture tool sizes the pictures.</summary>
public enum PictureResize
{
    /// <summary>The size stays ("Original").</summary>
    None,
    /// <summary>The longer side becomes <see cref="PictureOptions.Pixels"/>.</summary>
    LongestSide,
    /// <summary>The shorter side becomes <see cref="PictureOptions.Pixels"/>.</summary>
    ShortestSide,
    /// <summary>The width becomes <see cref="PictureOptions.Pixels"/>.</summary>
    Width,
    /// <summary>The height becomes <see cref="PictureOptions.Pixels"/>.</summary>
    Height,
    /// <summary><see cref="PictureOptions.Percent"/> of the size.</summary>
    Percent,
    /// <summary>The picture fits inside <see cref="PictureOptions.BoxWidth"/> × <see cref="PictureOptions.BoxHeight"/>.</summary>
    Fit,
}

/// <summary>The format the picture tool writes.</summary>
public enum PictureFormat
{
    /// <summary>The picture's own format (GIF and BMP are written as PNG: they cannot be written).</summary>
    Keep,
    Jpeg,
    Png,
    Webp,

    /// <summary>AVIF (7 December 2026): made as PNG, then turned into AVIF by a program of the system (sips, avifenc, ImageMagick).</summary>
    Avif,
}

/// <summary>A turn the picture tool applies (clockwise).</summary>
public enum PictureRotation
{
    None,
    /// <summary>90° clockwise.</summary>
    Right,
    Half,
    /// <summary>90° counterclockwise.</summary>
    Left,
    /// <summary>Any angle typed by the user (<see cref="PictureOptions.Angle"/>; user's request, 7 December 2026).</summary>
    Custom,
}

/// <summary>Where the picture tool writes.</summary>
public enum PictureOutput
{
    /// <summary>Into the other panel's folder, under the same name.</summary>
    OtherPanel,
    /// <summary>Next to the original, with <see cref="PictureOptions.Suffix"/> after the name.</summary>
    SameFolder,
    /// <summary>In place of the original (local originals go to the Recycle Bin).</summary>
    Replace,
}

/// <summary>What happens when the name a picture is written under is taken.</summary>
public enum PictureConflict
{
    /// <summary>"name (2).ext".</summary>
    Rename,
    Overwrite,
    Skip,
}

/// <summary>A size choice of the window: its name and the longest side it sets (0: the size stays).</summary>
public sealed record PicturePreset(string Key, string Name, int Pixels);

/// <summary>
/// The settings of the picture tool (Tools > Picture tool; user's request, 6 December 2026, the window after the user's
/// template): resize, convert, turn, the photo data, where the results go. Kept in the settings between uses.
/// </summary>
public sealed class PictureOptions
{
    public const int MinPixels = 16;
    public const int MaxPixelsValue = 20000;
    public const int MaxPercent = 400;

    /// <summary>The size chips: Original, 4K, Full HD, HD, Web (the longest side); others are "Custom".</summary>
    public static readonly IReadOnlyList<PicturePreset> Presets =
    [
        new("orig", "Original", 0),
        new("4k", "4K", 3840),
        new("fhd", "Full HD", 1920),
        new("hd", "HD", 1280),
        new("web", "Web", 1024),
    ];

    public PictureResize Resize { get; set; } = PictureResize.LongestSide;

    /// <summary>The pixels of the longest / shortest side, the width or the height.</summary>
    public int Pixels { get; set; } = 1920;

    public int Percent { get; set; } = 50;

    public int BoxWidth { get; set; } = 1920;

    public int BoxHeight { get; set; } = 1080;

    /// <summary>Smaller pictures are made bigger too (off: they keep their size).</summary>
    public bool Enlarge { get; set; }

    public PictureFormat Format { get; set; }

    /// <summary>JPEG / WebP quality, 40-100.</summary>
    public int Quality { get; set; } = 85;

    public PictureRotation Rotation { get; set; }

    /// <summary>The degrees of <see cref="PictureRotation.Custom"/>, clockwise; a negative angle turns to the left.</summary>
    public double Angle { get; set; } = 2;

    /// <summary>
    /// A picture turned by an angle that is not a right angle is cut to the largest upright rectangle inside it (no empty
    /// corners); off: the whole picture is kept and the corners are filled (white in a JPEG, transparent otherwise).
    /// </summary>
    public bool CropAngle { get; set; } = true;

    public const double MaxAngle = 360;

    /// <summary>Turns the picture the way the camera's orientation (EXIF) says, so it looks right everywhere.</summary>
    public bool AutoOrient { get; set; } = true;

    /// <summary>A JPEG / WebP written from a JPEG keeps its EXIF data (date taken, camera, settings).</summary>
    public bool KeepMetadata { get; set; } = true;

    /// <summary>The GPS place is taken out of the kept EXIF data (on by default: before sharing).</summary>
    public bool RemoveLocation { get; set; } = true;

    /// <summary>The author written into the new pictures' EXIF data (empty: the picture's own stays; user's request, 7 December 2026).</summary>
    public string Author { get; set; } = string.Empty;

    /// <summary>The copyright written into the new pictures' EXIF data (empty: the picture's own stays).</summary>
    public string Copyright { get; set; } = string.Empty;

    /// <summary>The description written into the new pictures (empty: the picture's own stays); not kept for the next time.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Description { get; set; } = string.Empty;

    /// <summary>
    /// Minutes added to the date taken (and the dates digitized and changed) of the new pictures, for a camera whose clock
    /// was wrong; <see cref="InvalidShift"/> when what was typed is not a shift. Not kept for the next time.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int DateShiftMinutes { get; set; }

    public const int InvalidShift = int.MinValue;

    /// <summary>The largest shift: ten years.</summary>
    public const int MaxShiftMinutes = 10 * 366 * 24 * 60;

    /// <summary>The photo data is changed in the new pictures.</summary>
    public bool ChangesData => Author.Trim().Length > 0 || Copyright.Trim().Length > 0 || Description.Trim().Length > 0
        || DateShiftMinutes is not 0 and not InvalidShift;

    /// <summary>
    /// A shift typed as hours ("+2", "-3"), hours and minutes ("1:30", "-0:45") or days, hours and minutes ("1d 2:00");
    /// empty: 0. Null when it cannot be read or is beyond <see cref="MaxShiftMinutes"/>.
    /// </summary>
    public static int? ParseShift(string? text)
    {
        var t = (text ?? string.Empty).Trim().Replace(" ", string.Empty, StringComparison.Ordinal);
        if (t.Length == 0)
        {
            return 0;
        }
        var sign = 1;
        if (t[0] is '+' or '-' or '\u2212')
        {
            sign = t[0] == '+' ? 1 : -1;
            t = t[1..];
        }
        long days = 0;
        var d = t.IndexOfAny(['d', 'D', 'g', 'G']);
        if (d >= 0)
        {
            if (!long.TryParse(t[..d], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out days))
            {
                return null;
            }
            t = t[(d + 1)..];
        }
        long hours = 0;
        long minutes = 0;
        if (t.Length > 0)
        {
            var parts = t.Split(':');
            if (parts.Length > 2 || !long.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out hours))
            {
                return null;
            }
            if (parts.Length == 2 && (!long.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out minutes) || minutes > 59))
            {
                return null;
            }
        }
        var total = (((days * 24) + hours) * 60) + minutes;
        return total > MaxShiftMinutes ? null : (int)(sign * total);
    }

    /// <summary>A shift as it is typed: "+1:30", "-2", "+1d 0:00".</summary>
    public static string ShiftText(int minutes)
    {
        if (minutes is 0 or InvalidShift)
        {
            return string.Empty;
        }
        var sign = minutes < 0 ? "-" : "+";
        var total = Math.Abs((long)minutes);
        var days = total / (24 * 60);
        var hours = total / 60 % 24;
        var rest = total % 60;
        var time = rest == 0 ? hours.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{hours}:{rest:00}";
        return days > 0 ? $"{sign}{days}d {(rest == 0 ? hours + ":00" : time)}" : sign + time;
    }

    public PictureOutput Output { get; set; }

    /// <summary>What <see cref="PictureOutput.SameFolder"/> puts after the name.</summary>
    public string Suffix { get; set; } = "_edited";

    public PictureConflict Conflict { get; set; }

    public PictureOptions Clone() => (PictureOptions)MemberwiseClone();

    /// <summary>The chip the settings show: a preset's key, or "custom".</summary>
    public string PresetKey => Resize == PictureResize.None ? "orig"
        : Resize == PictureResize.LongestSide && Presets.FirstOrDefault(p => p.Pixels == Pixels && p.Pixels > 0) is { } preset ? preset.Key
        : "custom";

    /// <summary>Chooses a preset (Original: the size stays; the others: the longest side).</summary>
    public void UsePreset(string key)
    {
        if (Presets.FirstOrDefault(p => p.Key == key) is not { } preset)
        {
            return;
        }
        if (preset.Pixels == 0)
        {
            Resize = PictureResize.None;
            return;
        }
        Resize = PictureResize.LongestSide;
        Pixels = preset.Pixels;
    }

    /// <summary>The format a picture of <paramref name="extension"/> is written in.</summary>
    public PictureFormat FormatFor(string extension) => Format != PictureFormat.Keep ? Format
        : FormatOf(extension) ?? (ReadAsJpeg(extension) ? PictureFormat.Jpeg : PictureFormat.Png);

    /// <summary>HEIC / HEIF / AVIF and camera RAW: read through a JPEG a program of the system makes, so kept as JPEG.</summary>
    public static bool ReadAsJpeg(string extension) => extension.ToLowerInvariant() is "heic" or "heif" or "hif" or "avif" || IsRaw(extension);

    /// <summary>The camera RAW files the picture tool reads (through a program of the system).</summary>
    public static readonly IReadOnlySet<string> RawExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "cr2", "cr3", "crw", "nef", "nrw", "arw", "srf", "sr2", "dng", "orf", "rw2", "raf", "pef", "srw", "3fr", "erf", "mrw", "rwl", "iiq", "x3f",
    };

    public static bool IsRaw(string extension) => RawExtensions.Contains(extension);

    /// <summary>Whether the pictures are written with a quality (JPEG / WebP / AVIF; PNG is lossless).</summary>
    public bool IsLossy(string extension) => FormatFor(extension) != PictureFormat.Png;

    /// <summary>The name a picture is written under: its new extension (the old spelling when the format stays), the suffix next to the original.</summary>
    public string TargetName(string sourceName)
    {
        var dot = sourceName.LastIndexOf('.');
        var baseName = dot > 0 ? sourceName[..dot] : sourceName;
        var extension = dot > 0 ? sourceName[(dot + 1)..] : string.Empty;
        var format = FormatFor(extension);
        var newExtension = FormatOf(extension) == format ? extension : ExtensionOf(format);
        if (Output == PictureOutput.SameFolder)
        {
            baseName += Suffix;
        }
        return baseName + "." + newExtension;
    }

    public static string ExtensionOf(PictureFormat format) => format switch
    {
        PictureFormat.Jpeg => "jpg",
        PictureFormat.Webp => "webp",
        PictureFormat.Avif => "avif",
        _ => "png",
    };

    /// <summary>The format of a file by its extension (null: one the tool writes in another format).</summary>
    public static PictureFormat? FormatOf(string extension) => extension.ToLowerInvariant() switch
    {
        "jpg" or "jpeg" or "jpe" or "jfif" => PictureFormat.Jpeg,
        "png" => PictureFormat.Png,
        "webp" => PictureFormat.Webp,
        _ => null,
    };

    /// <summary>
    /// The size a picture of <paramref name="width"/> × <paramref name="height"/> (already turned) gets; <c>Kept</c>
    /// when it would have to grow and <see cref="Enlarge"/> is off.
    /// </summary>
    public (int Width, int Height, bool Kept) TargetSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return (width, height, false);
        }
        var scale = Resize switch
        {
            PictureResize.LongestSide => (double)Math.Max(1, Pixels) / Math.Max(width, height),
            PictureResize.ShortestSide => (double)Math.Max(1, Pixels) / Math.Min(width, height),
            PictureResize.Width => (double)Math.Max(1, Pixels) / width,
            PictureResize.Height => (double)Math.Max(1, Pixels) / height,
            PictureResize.Percent => Math.Max(1, Percent) / 100.0,
            PictureResize.Fit => Math.Min((double)Math.Max(1, BoxWidth) / width, (double)Math.Max(1, BoxHeight) / height),
            _ => 1.0,
        };
        var kept = scale > 1 && !Enlarge;
        if (kept)
        {
            scale = 1;
        }
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)), kept);
    }

    /// <summary>The size of a picture after the camera's orientation and the turn (<paramref name="sideways"/>: the camera stored it turned by 90°).</summary>
    public (int Width, int Height) Upright(int width, int height, bool sideways)
    {
        if (AutoOrient && sideways)
        {
            (width, height) = (height, width);
        }
        if (Rotation is PictureRotation.Left or PictureRotation.Right)
        {
            (width, height) = (height, width);
        }
        else if (Rotation == PictureRotation.Custom)
        {
            (width, height) = AngleSize(width, height, Angle, CropAngle);
        }
        return (width, height);
    }

    /// <summary>The degrees of a turn the tool applies, from 0 up to 360 (0: none).</summary>
    public double TurnDegrees => Rotation switch
    {
        PictureRotation.Right => 90,
        PictureRotation.Half => 180,
        PictureRotation.Left => 270,
        PictureRotation.Custom => Normalize(Angle),
        _ => 0,
    };

    /// <summary><paramref name="degrees"/> as 0 up to 360 (−5 → 355).</summary>
    public static double Normalize(double degrees)
    {
        if (double.IsNaN(degrees) || double.IsInfinity(degrees))
        {
            return 0;
        }
        var d = degrees % 360;
        if (d < 0)
        {
            d += 360;
        }
        return Math.Abs(d - 360) < 1e-9 ? 0 : d;
    }

    /// <summary>Whether <paramref name="degrees"/> is a multiple of 90 (turned without resampling).</summary>
    public static bool IsRightAngle(double degrees) => Math.Abs(Normalize(degrees) % 90) < 1e-9;

    /// <summary>
    /// The size of a <paramref name="width"/> × <paramref name="height"/> picture turned by <paramref name="degrees"/>:
    /// the box around the turned picture, or with <paramref name="crop"/> the largest upright rectangle inside it.
    /// </summary>
    public static (int Width, int Height) AngleSize(int width, int height, double degrees, bool crop)
    {
        var d = Normalize(degrees);
        if (IsRightAngle(d))
        {
            return Math.Round(d) % 180 == 0 ? (width, height) : (height, width);
        }
        var (w, h) = crop ? CroppedSize(width, height, d) : BoundingSize(width, height, d);
        return (Math.Max(1, (int)Math.Floor(w + 1e-6)), Math.Max(1, (int)Math.Floor(h + 1e-6)));
    }

    /// <summary>The box around a <paramref name="width"/> × <paramref name="height"/> picture turned by <paramref name="degrees"/>.</summary>
    public static (double Width, double Height) BoundingSize(double width, double height, double degrees)
    {
        var a = degrees * Math.PI / 180;
        var sin = Math.Abs(Math.Sin(a));
        var cos = Math.Abs(Math.Cos(a));
        return (Math.Ceiling((width * cos) + (height * sin) - 1e-6), Math.Ceiling((width * sin) + (height * cos) - 1e-6));
    }

    /// <summary>
    /// The largest upright rectangle inside a <paramref name="width"/> × <paramref name="height"/> picture turned by
    /// <paramref name="degrees"/> (centered in it).
    /// </summary>
    public static (double Width, double Height) CroppedSize(double width, double height, double degrees)
    {
        if (width <= 0 || height <= 0)
        {
            return (0, 0);
        }
        var a = degrees * Math.PI / 180;
        var sin = Math.Abs(Math.Sin(a));
        var cos = Math.Abs(Math.Cos(a));
        var widthLonger = width >= height;
        var (longSide, shortSide) = widthLonger ? (width, height) : (height, width);
        if (shortSide <= 2 * sin * cos * longSide || Math.Abs(sin - cos) < 1e-10)
        {
            // half-constrained: two corners of the rectangle touch the longer sides
            var x = 0.5 * shortSide;
            return widthLonger ? (x / sin, x / cos) : (x / cos, x / sin);
        }
        // fully constrained: the rectangle touches all four sides
        var cos2 = (cos * cos) - (sin * sin);
        return (((width * cos) - (height * sin)) / cos2, ((height * cos) - (width * sin)) / cos2);
    }

    /// <summary>
    /// About how many bytes a picture becomes (shown as an estimate): bytes per pixel by the format and quality, never
    /// more than the original when the format stays.
    /// </summary>
    public long EstimateBytes(string extension, long sourceBytes, int sourceWidth, int sourceHeight, int width, int height)
    {
        var format = FormatFor(extension);
        var pixels = (double)width * height;
        var quality = Math.Pow(Math.Clamp(Quality, 1, 100) / 85.0, 2.4);
        var sourcePixels = Math.Max(1.0, (double)sourceWidth * sourceHeight);
        var perPixel = format switch
        {
            PictureFormat.Jpeg => 0.42 * quality,
            PictureFormat.Webp => 0.30 * quality,
            PictureFormat.Avif => 0.20 * quality,
            _ => FormatOf(extension) == PictureFormat.Png && sourceBytes / sourcePixels < 1.2 ? sourceBytes / sourcePixels : 2.6,
        };
        var estimate = pixels * perPixel;
        if (FormatOf(extension) == format)
        {
            estimate = Math.Min(estimate, sourceBytes * pixels / sourcePixels);
        }
        return (long)Math.Round(estimate);
    }

    /// <summary>What keeps the settings from being used (null: nothing): a size out of range, a suffix that cannot be in a name.</summary>
    public string? Problem
    {
        get
        {
            var sizeProblem = Resize switch
            {
                PictureResize.None => null,
                PictureResize.Percent when Percent is < 1 or > MaxPercent => "Enter a value from 1% to 400%.",
                PictureResize.Fit when BoxWidth is < MinPixels or > MaxPixelsValue || BoxHeight is < MinPixels or > MaxPixelsValue => "Enter a value from 16 to 20,000 pixels.",
                PictureResize.LongestSide or PictureResize.ShortestSide or PictureResize.Width or PictureResize.Height
                    when Pixels is < MinPixels or > MaxPixelsValue => "Enter a value from 16 to 20,000 pixels.",
                _ => null,
            };
            return sizeProblem ?? AngleProblem ?? ShiftProblem ?? SuffixProblem;
        }
    }

    /// <summary>What is wrong with the typed date shift (null: nothing).</summary>
    public string? ShiftProblem => DateShiftMinutes == InvalidShift ? "Write a shift such as +2, -1:30 or +1d 0:00 (at most ten years)." : null;

    /// <summary>What is wrong with the typed angle (null: nothing, or no typed angle).</summary>
    public string? AngleProblem => Rotation != PictureRotation.Custom ? null
        : double.IsNaN(Angle) || Angle is < -MaxAngle or > MaxAngle ? "Enter an angle from -360° to 360°."
        : null;

    /// <summary>What is wrong with the suffix next to the original (null: nothing, or not written next to it).</summary>
    public string? SuffixProblem => Output != PictureOutput.SameFolder ? null
        : Suffix.Length == 0 ? "Write a suffix, or the originals are written over."
        : Suffix.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) >= 0 ? "A suffix cannot contain \\ / : * ? \" < > |."
        : null;
}
