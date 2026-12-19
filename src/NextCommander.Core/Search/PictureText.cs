using System.Collections.Concurrent;

namespace NextCommander.Core.Search;

/// <summary>
/// The text in pictures (offline OCR; user's request, 19 December 2026): the program sets <see cref="Recognizer"/>
/// (macOS' Vision, else tesseract when it is installed; a PDF page by page, a scanned page read like a picture); Find
/// files' "Text in pictures", nc_PictureText and the Lister read it from here.
/// What a picture says is kept by path, size and time, <see cref="MaxKept"/> pictures at most.
/// </summary>
public static class PictureText
{
    /// <summary>Reads the text of a local picture (null: it could not be read). Null while no recognizer is there.</summary>
    public static Func<string, CancellationToken, Task<string?>>? Recognizer { get; set; }

    public static bool Available => Recognizer is not null;

    public const int MaxKept = 2_000;

    private static readonly ConcurrentDictionary<(string Path, long Size, DateTime Time), string> s_kept = new();

    private static readonly HashSet<string> s_extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "jpg", "jpeg", "png", "heic", "heif", "tif", "tiff", "bmp", "gif", "webp", "pdf",
    };

    /// <summary>A picture whose text can be read (by its extension, without the dot).</summary>
    public static bool Supports(string extension) => Available && s_extensions.Contains(extension.TrimStart('.'));

    /// <summary>The text of a local picture; null when it cannot be read.</summary>
    public static async Task<string?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (Recognizer is not { } recognize)
        {
            return null;
        }
        FileInfo info;
        try
        {
            info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
        var key = (path, info.Length, info.LastWriteTimeUtc);
        if (s_kept.TryGetValue(key, out var kept))
        {
            return kept;
        }
        var text = await recognize(path, cancellationToken).ConfigureAwait(false);
        if (text is not null)
        {
            if (s_kept.Count >= MaxKept)
            {
                s_kept.Clear();
            }
            s_kept[key] = text;
        }
        return text;
    }

    /// <summary>Tests: forgets what was read.</summary>
    public static void Forget() => s_kept.Clear();
}
