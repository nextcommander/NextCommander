using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using NextCommander.Core.Compare;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Documents;

/// <summary>
/// The title of a document for the multi-rename tool's [DocTitle] (user's request, 20 December 2026): a PDF's Info
/// title, else its XMP dc:title, else the first line of its first page; Office Open XML's docProps/core.xml and
/// OpenDocument's meta.xml dc:title, else the first heading, else the first line of the text; text and Markdown files
/// their first heading or line. Cleaned for a name (<see cref="MultiRename.CleanValue"/>), 60 characters at most.
/// </summary>
public static partial class DocumentTitle
{
    /// <summary>The longest title given.</summary>
    public const int MaxLength = 60;

    /// <summary>The biggest PDF read (PDFium needs it whole in memory).</summary>
    public const long MaxPdfBytes = 64L * 1024 * 1024;

    /// <summary>How much of a text file is looked at.</summary>
    private const int TextBytes = 64 * 1024;

    private static readonly HashSet<string> s_text = new(StringComparer.OrdinalIgnoreCase) { "txt", "text", "md", "markdown" };

    private static readonly XNamespace s_dc = "http://purl.org/dc/elements/1.1/";

    /// <summary>Whether a title is looked for in a file of this extension.</summary>
    public static bool Supports(string extension) =>
        s_text.Contains(extension) || OfficeHtml.Supports(extension) || (extension.Equals("pdf", StringComparison.OrdinalIgnoreCase) && PdfDocument.IsAvailable);

    /// <summary>The title of the document in <paramref name="stream"/> (seekable); null when none is found or it cannot be read.</summary>
    public static string? Read(string extension, Stream stream)
    {
        try
        {
            var title = extension.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? Pdf(stream)
                : s_text.Contains(extension) ? PlainText(stream, extension)
                : OfficeHtml.Supports(extension) ? Office(extension, stream)
                : null;
            var clean = MultiRename.CleanValue(title, MaxLength);
            return clean.Length == 0 ? null : clean;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or XmlException or UnauthorizedAccessException or NotSupportedException
            or ArgumentException or InvalidOperationException or FormatException or OverflowException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>The title of an entry through its provider (null: not a document, no title, or it could not be read).</summary>
    public static async Task<string?> ReadAsync(VfsEntry entry, ProviderRegistry registry, CancellationToken cancellationToken)
    {
        if (entry.IsDirectory || !Supports(entry.Extension)
            || (entry.Extension.Equals("pdf", StringComparison.OrdinalIgnoreCase) && entry.Size > MaxPdfBytes))
        {
            return null;
        }
        try
        {
            await using var stream = await registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
            if (stream.CanSeek)
            {
                return await Task.Run(() => Read(entry.Extension, stream), cancellationToken).ConfigureAwait(false);
            }
            await using var copy = await Core.Text.SpooledCopy.CopyAsync(stream, cancellationToken).ConfigureAwait(false);
            return await Task.Run(() => Read(entry.Extension, copy), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? Pdf(Stream stream)
    {
        if (stream.Length > MaxPdfBytes)
        {
            return null;
        }
        var bytes = new byte[stream.Length];
        stream.Position = 0;
        stream.ReadExactly(bytes);
        using var pdf = PdfDocument.Open(bytes);
        if (pdf.MetaText("Title") is { } title && MultiRename.CleanValue(title).Length > 0)
        {
            return title;
        }
        if (XmpTitle(bytes) is { } xmp)
        {
            return xmp;
        }
        if (CompressedXmpTitle(bytes) is { } packed)
        {
            return packed;
        }
        return pdf.PageCount > 0 ? FirstLine(pdf.PageText(0).Split('\n')) : null;
    }

    /// <summary>The biggest metadata stream unpacked.</summary>
    private const int MaxXmpBytes = 1024 * 1024;

    /// <summary>
    /// The dc:title of an XMP packet in a Flate-compressed metadata stream (a stream whose dictionary says /Type /Metadata
    /// or /Subtype /XML; stream dictionaries are never inside object streams, so a scan finds them).
    /// </summary>
    internal static string? CompressedXmpTitle(byte[] bytes)
    {
        var span = bytes.AsSpan();
        var from = 0;
        for (var tries = 0; tries < 64; tries++)
        {
            var at = span[from..].IndexOf("/Metadata"u8);
            var xml = span[from..].IndexOf("/XML"u8);
            if (at < 0 && xml < 0)
            {
                return null;
            }
            at = from + (at < 0 ? xml : xml < 0 ? at : Math.Min(at, xml));
            from = at + 4;
            // the dictionary around it: back to its "<<", on to the "stream" keyword after its ">>"
            var open = span[..at].LastIndexOf("<<"u8);
            var keyword = span[at..].IndexOf("stream"u8);
            if (open < 0 || keyword < 0 || keyword > 4096)
            {
                continue;
            }
            var dictionary = span[open..(at + keyword)];
            if (dictionary.IndexOf("/FlateDecode"u8) < 0 || (dictionary.IndexOf("/Type"u8) < 0 && dictionary.IndexOf("/Subtype"u8) < 0))
            {
                continue;
            }
            var start = at + keyword + "stream".Length;
            if (start < span.Length && span[start] == '\r')
            {
                start++;
            }
            if (start < span.Length && span[start] == '\n')
            {
                start++;
            }
            var end = span[start..].IndexOf("endstream"u8);
            if (end < 0)
            {
                continue;
            }
            try
            {
                using var packed = new MemoryStream(bytes, start, end, writable: false);
                using var inflate = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionMode.Decompress);
                var plain = new byte[MaxXmpBytes];
                var read = inflate.ReadAtLeast(plain, plain.Length, throwOnEndOfStream: false);
                if (XmpTitle(plain[..read]) is { } title)
                {
                    return title;
                }
            }
            catch (InvalidDataException)
            {
            }
            from = start + end;
        }
        return null;
    }

    /// <summary>The dc:title of an XMP packet stored as plain text in a PDF (metadata streams are rarely compressed).</summary>
    internal static string? XmpTitle(byte[] bytes)
    {
        var start = bytes.AsSpan().IndexOf("<dc:title"u8);
        if (start < 0)
        {
            return null;
        }
        var rest = bytes.AsSpan(start);
        var end = rest.IndexOf("</dc:title>"u8);
        if (end < 0 || end > 16 * 1024)
        {
            return null;
        }
        var xml = Encoding.UTF8.GetString(rest[..end]);
        var li = XmpItem().Match(xml);
        var text = li.Success ? li.Groups[1].Value : Tags().Replace(xml, string.Empty);
        text = WebUtility.HtmlDecode(Tags().Replace(text, string.Empty)).Trim();
        return text.Length == 0 ? null : text;
    }

    private static string? Office(string extension, Stream stream)
    {
        stream.Position = 0;
        if (!OfficeHtml.IsLegacy(extension))
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var part = zip.GetEntry("docProps/core.xml") ?? zip.GetEntry("meta.xml");
            if (part is not null && part.Length < 1024 * 1024)
            {
                using var partStream = part.Open();
                var title = XDocument.Load(partStream).Descendants(s_dc + "title").FirstOrDefault()?.Value;
                if (!string.IsNullOrWhiteSpace(title))
                {
                    return title;
                }
            }
            stream.Position = 0;
        }
        else if (LegacyTitle(stream) is { } legacy)
        {
            return legacy;
        }
        stream.Position = 0;
        var html = OfficeHtml.ToHtml(extension, stream);
        var heading = Heading().Match(html);
        if (heading.Success && FirstLine(DocumentText.FromHtml(heading.Value)) is { } head)
        {
            return head;
        }
        return FirstLine(DocumentText.FromHtml(html));
    }

    /// <summary>An old binary Office file's title from its summary information (read in place, not copied whole).</summary>
    private static string? LegacyTitle(Stream stream)
    {
        stream.Position = 0;
        var compound = CompoundFile.Open(stream.Length, (offset, buffer) =>
        {
            stream.Position = offset;
            return stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        });
        return PropertySets.Title(compound);
    }

    private static string? PlainText(Stream stream, string extension)
    {
        stream.Position = 0;
        var buffer = new byte[(int)Math.Min(TextBytes, stream.Length)];
        stream.ReadExactly(buffer);
        using var reader = new StreamReader(new MemoryStream(buffer), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var lines = reader.ReadToEnd().Split('\n');
        if (!extension.Equals("txt", StringComparison.OrdinalIgnoreCase) && !extension.Equals("text", StringComparison.OrdinalIgnoreCase)
            && lines.FirstOrDefault(l => MarkdownHeading().IsMatch(l)) is { } heading)
        {
            return MarkdownHeading().Match(heading).Groups[1].Value;
        }
        return FirstLine(lines);
    }

    /// <summary>The first line that has letters or digits, its spaces at the ends left out.</summary>
    private static string? FirstLine(IEnumerable<string> lines) =>
        lines.Select(l => l.Trim().TrimStart('#').Trim()).FirstOrDefault(l => l.Any(char.IsLetterOrDigit));

    [GeneratedRegex(@"<h[1-6]\b[^>]*>.*?</h[1-6]>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"^\s{0,3}#{1,6}\s+(.+?)\s*#*\s*$")]
    private static partial Regex MarkdownHeading();

    [GeneratedRegex(@"<rdf:li\b[^>]*>(.*?)</rdf:li>", RegexOptions.Singleline)]
    private static partial Regex XmpItem();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex Tags();
}
