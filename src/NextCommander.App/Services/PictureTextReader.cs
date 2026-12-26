using System.Runtime.InteropServices;
using NextCommander.Core.Documents;
using NextCommander.Core.Search;
using NextCommander.Platform;
using SkiaSharp;

namespace NextCommander.App.Services;

/// <summary>
/// Offline OCR (user's request, 19 December 2026): the text of a picture through <see cref="TextRecognition"/>, and of a
/// PDF page by page (its own text where it has some, a scanned page drawn at <see cref="PdfDpi"/> and read like a
/// picture). Set as <see cref="PictureText.Recognizer"/> at the start when the system can read text.
/// </summary>
internal static class PictureTextReader
{
    /// <summary>A scanned PDF page is drawn at this resolution for reading.</summary>
    public const int PdfDpi = 200;

    /// <summary>The pages of a PDF read at most.</summary>
    public const int MaxPdfPages = 50;

    /// <summary>PDFs larger than this are not read.</summary>
    public const long MaxPdfBytes = 200L << 20;

    /// <summary>Sets <see cref="PictureText.Recognizer"/> in the background (finding tesseract / loading Vision takes a moment).</summary>
    public static void Start() => _ = Task.Run(() =>
    {
        if (TextRecognition.Available)
        {
            PictureText.Recognizer = ReadAsync;
        }
    });

    /// <summary>The text of a local picture or PDF; null when it cannot be read.</summary>
    public static Task<string?> ReadAsync(string path, CancellationToken cancellationToken) =>
        Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)
            ? Task.Run(() => ReadPdfAsync(path, cancellationToken), cancellationToken)
            : TextRecognition.RecognizeAsync(path, cancellationToken);

    /// <summary>
    /// Reads the text of the pictures / PDFs and shows it in a Lister window ("name.txt" of the temp folder; more than
    /// one file: each under its name); the message when none has text.
    /// </summary>
    public static async Task ShowAsync(IReadOnlyList<string> paths, ToolContext tools)
    {
        var parts = new List<string>();
        foreach (var path in paths.Where(p => PictureText.Supports(Path.GetExtension(p))))
        {
            if (await PictureText.ReadAsync(path, CancellationToken.None) is { Length: > 0 } text)
            {
                parts.Add(paths.Count == 1 ? text : "== " + Path.GetFileName(path) + " ==\n" + text);
            }
        }
        if (parts.Count == 0)
        {
            await tools.Dialogs.ShowMessageAsync("Text in the picture", paths.Count == 1
                ? string.Format(System.Globalization.CultureInfo.CurrentCulture, "No text was found in {0}.", Path.GetFileName(paths[0]))
                : "No text was found in the selected files.");
            return;
        }
        var folder = Path.Combine(Core.Config.PrivateTemp.Root, "NextCommander", "ocr-texts");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, (paths.Count == 1 ? Path.GetFileNameWithoutExtension(paths[0]) : "pictures") + ".txt");
        await File.WriteAllTextAsync(file, string.Join("\n\n", parts));
        var info = new FileInfo(file);
        var entry = new Core.Vfs.VfsEntry { Name = info.Name, Path = Core.Vfs.VfsPath.Local(file), Size = info.Length, LastWriteTime = info.LastWriteTime };
        tools.Dialogs.ShowLister(new ListerRequest([entry], 0, tools));
    }

    private static async Task<string?> ReadPdfAsync(string path, CancellationToken cancellationToken)
    {
        if (new FileInfo(path) is not { Exists: true } info || info.Length > MaxPdfBytes)
        {
            return null;
        }
        PdfDocument document;
        try
        {
            document = PdfDocument.Open(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false));
        }
        catch (IOException)
        {
            return null;
        }
        using (document)
        {
            var pages = new List<string>();
            var folder = Path.Combine(Core.Config.PrivateTemp.Root, "NextCommander", "ocr");
            Directory.CreateDirectory(folder);
            for (var i = 0; i < Math.Min(document.PageCount, MaxPdfPages); i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var own = document.PageText(i).Trim();
                if (own.Length >= 20)
                {
                    pages.Add(own);
                    continue;
                }
                var picture = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
                try
                {
                    var (width, height) = document.PageSize(i);
                    WritePng(document, i, (int)(width * PdfDpi / 72), (int)(height * PdfDpi / 72), picture);
                    if (await TextRecognition.RecognizeAsync(picture, cancellationToken).ConfigureAwait(false) is { Length: > 0 } read)
                    {
                        pages.Add(read);
                    }
                    else if (own.Length > 0)
                    {
                        pages.Add(own);
                    }
                }
                catch (IOException)
                {
                }
                finally
                {
                    File.Delete(picture);
                }
            }
            return string.Join("\n\n", pages);
        }
    }

    private static void WritePng(PdfDocument document, int page, int width, int height, string path)
    {
        var pixels = document.Render(page, width, height);
        width = Math.Clamp(width, 1, 16384);
        height = Math.Clamp(height, 1, 16384);
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var file = File.Create(path);
        data.SaveTo(file);
    }
}
