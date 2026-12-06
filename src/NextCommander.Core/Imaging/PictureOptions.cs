namespace NextCommander.Core.Imaging;

/// <summary>How the picture tool sizes the pictures.</summary>
public enum PictureResize
{
    /// <summary>The size stays.</summary>
    None,
    /// <summary>The longer side becomes <see cref="PictureOptions.LongestSide"/> pixels.</summary>
    LongestSide,
    /// <summary>The picture fits inside <see cref="PictureOptions.Width"/> × <see cref="PictureOptions.Height"/>, its proportions kept.</summary>
    Fit,
    /// <summary><see cref="PictureOptions.Percent"/> of the size.</summary>
    Percent,
}

/// <summary>The format the picture tool writes.</summary>
public enum PictureFormat
{
    /// <summary>The picture's own format (GIF and BMP are written as PNG: they cannot be written).</summary>
    Keep,
    Jpeg,
    Png,
    Webp,
}

/// <summary>A turn or mirror the picture tool applies.</summary>
public enum PictureRotation
{
    None,
    /// <summary>90° clockwise.</summary>
    Right,
    Half,
    /// <summary>90° counterclockwise.</summary>
    Left,
    FlipHorizontal,
    FlipVertical,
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

/// <summary>
/// The settings of the picture tool (Tools > Picture tool; user's request, 6 December 2026): resize, convert, rotate,
/// and where the results go. Kept in the settings between uses.
/// </summary>
public sealed class PictureOptions
{
    public PictureResize Resize { get; set; } = PictureResize.LongestSide;

    public int LongestSide { get; set; } = 1920;

    public int Width { get; set; } = 1920;

    public int Height { get; set; } = 1080;

    public int Percent { get; set; } = 50;

    /// <summary>Smaller pictures are made bigger too (off: they keep their size).</summary>
    public bool Enlarge { get; set; }

    public PictureFormat Format { get; set; }

    /// <summary>JPEG / WebP quality, 1-100.</summary>
    public int Quality { get; set; } = 85;

    public PictureRotation Rotation { get; set; }

    /// <summary>Turns the picture the way the camera's orientation (EXIF) says, so it looks right everywhere.</summary>
    public bool AutoOrient { get; set; } = true;

    /// <summary>A JPEG written from a JPEG keeps its EXIF data (camera, date taken, place).</summary>
    public bool KeepMetadata { get; set; } = true;

    public PictureOutput Output { get; set; }

    /// <summary>What <see cref="PictureOutput.SameFolder"/> puts after the name.</summary>
    public string Suffix { get; set; } = "_edited";

    public PictureOptions Clone() => (PictureOptions)MemberwiseClone();

    /// <summary>The format a picture of <paramref name="extension"/> is written in.</summary>
    public PictureFormat FormatFor(string extension) => Format != PictureFormat.Keep ? Format
        : extension.ToLowerInvariant() switch
        {
            "jpg" or "jpeg" or "jpe" or "jfif" => PictureFormat.Jpeg,
            "webp" => PictureFormat.Webp,
            _ => PictureFormat.Png,
        };

    /// <summary>The name a picture is written under: its new extension (the old spelling when the format stays), the suffix next to the original.</summary>
    public string TargetName(string sourceName)
    {
        var dot = sourceName.LastIndexOf('.');
        var baseName = dot > 0 ? sourceName[..dot] : sourceName;
        var extension = dot > 0 ? sourceName[(dot + 1)..] : string.Empty;
        var format = FormatFor(extension);
        var newExtension = FormatOf(extension) == format ? extension : format switch
        {
            PictureFormat.Jpeg => "jpg",
            PictureFormat.Webp => "webp",
            _ => "png",
        };
        if (Output == PictureOutput.SameFolder)
        {
            baseName += Suffix;
        }
        return baseName + "." + newExtension;
    }

    /// <summary>The format of a file by its extension (null: one the tool writes in another format).</summary>
    private static PictureFormat? FormatOf(string extension) => extension.ToLowerInvariant() switch
    {
        "jpg" or "jpeg" or "jpe" or "jfif" => PictureFormat.Jpeg,
        "png" => PictureFormat.Png,
        "webp" => PictureFormat.Webp,
        _ => null,
    };

    /// <summary>The size a picture of <paramref name="width"/> × <paramref name="height"/> (already turned) gets.</summary>
    public (int Width, int Height) TargetSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return (width, height);
        }
        var scale = Resize switch
        {
            PictureResize.LongestSide => (double)Math.Max(1, LongestSide) / Math.Max(width, height),
            PictureResize.Fit => Math.Min((double)Math.Max(1, Width) / width, (double)Math.Max(1, Height) / height),
            PictureResize.Percent => Math.Max(1, Percent) / 100.0,
            _ => 1.0,
        };
        if (scale > 1 && !Enlarge)
        {
            scale = 1;
        }
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    /// <summary>Whether the settings change anything (else there is nothing to do).</summary>
    public bool ChangesSomething => Resize != PictureResize.None || Format != PictureFormat.Keep || Rotation != PictureRotation.None || AutoOrient;
}
