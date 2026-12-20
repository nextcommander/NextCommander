using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Documents;

/// <summary>What the personal data cleaning takes out.</summary>
public enum PersonalDataScope
{
    /// <summary>Only the place photos were taken at (GPS).</summary>
    Location,

    /// <summary>
    /// Everything that tells who made a file and with what: a photo's data (camera, dates, author, place; its orientation
    /// and color profile stay), the people of Office and OpenDocument files (author, last editor, company, manager, the
    /// authors of comments and changes), a PDF's author, creator, producer, subject and keywords.
    /// </summary>
    Everything,
}

/// <summary>The kinds of files the cleaning knows.</summary>
public enum PersonalDataKind
{
    None,
    Photo,
    Office,
    OpenDocument,
    Pdf,
}

/// <summary>
/// The personal data in files (user's request, 20 December 2026): which files have some the program can take out, and
/// the cleaners of Office / OpenDocument packages and PDFs (photos are cleaned by the App's photo code). Every cleaner
/// keeps the content as it is: only the data about the file changes.
/// </summary>
public static partial class PersonalData
{
    /// <summary>The name the authors of comments and changes get (as Office's own inspector does).</summary>
    public const string Anonymous = "Author";

    private static readonly HashSet<string> s_photos = new(StringComparer.OrdinalIgnoreCase) { "jpg", "jpeg", "jpe", "jfif", "png", "webp" };

    private static readonly HashSet<string> s_office = new(StringComparer.OrdinalIgnoreCase)
    {
        "docx", "docm", "dotx", "dotm", "xlsx", "xlsm", "xltx", "xltm", "pptx", "pptm", "potx", "potm", "ppsx", "ppsm",
    };

    private static readonly HashSet<string> s_openDocument = new(StringComparer.OrdinalIgnoreCase) { "odt", "ott", "ods", "ots", "odp", "otp", "odg", "otg" };

    /// <summary>The kind of a file by its extension (with or without the dot).</summary>
    public static PersonalDataKind KindOf(string extension) => KindOfBare(extension.TrimStart('.'));

    private static PersonalDataKind KindOfBare(string extension) =>
        s_photos.Contains(extension) || PersonalDataTools.NeedsExifTool(extension) ? PersonalDataKind.Photo
        : s_office.Contains(extension) ? PersonalDataKind.Office
        : s_openDocument.Contains(extension) ? PersonalDataKind.OpenDocument
        : extension.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? PersonalDataKind.Pdf
        : PersonalDataKind.None;

    /// <summary>Whether <paramref name="scope"/> touches files of <paramref name="kind"/> (only photos have a place).</summary>
    public static bool Handles(PersonalDataKind kind, PersonalDataScope scope) =>
        kind != PersonalDataKind.None && (scope == PersonalDataScope.Everything || kind == PersonalDataKind.Photo);

    // ---------------------------------------------------------------- Office and OpenDocument

    /// <summary>
    /// Copies the package <paramref name="source"/> to <paramref name="target"/> with its people taken out; whether
    /// anything changed (when not, <paramref name="target"/> holds the same entries and can be thrown away).
    /// </summary>
    public static bool CleanPackage(Stream source, Stream target, PersonalDataKind kind)
    {
        using var input = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        using var output = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        var changed = false;
        foreach (var entry in input.Entries)
        {
            var name = entry.FullName;
            // OpenDocument's "mimetype" must stay first and stored
            var level = name == "mimetype" ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
            var copy = output.CreateEntry(name, level);
            copy.LastWriteTime = entry.LastWriteTime;
            using var from = entry.Open();
            using var to = copy.Open();
            if (EmbeddedKindOf(kind, name, entry.Length) is { } inner)
            {
                // an Office document embedded in this one (a chart's workbook, a pasted document) has its own people
                using var whole = new MemoryStream();
                from.CopyTo(whole);
                whole.Position = 0;
                using var cleaned = new MemoryStream();
                bool innerChanged;
                try
                {
                    innerChanged = CleanPackage(whole, cleaned, inner);
                }
                catch (InvalidDataException)
                {
                    innerChanged = false; // not a package after all: copied as it is
                }
                changed |= innerChanged;
                (innerChanged ? cleaned : whole).WriteTo(to);
            }
            else if (kind == PersonalDataKind.Office && name.Contains("/embeddings/", StringComparison.Ordinal) && entry.Length is > 512 and <= MaxEmbeddedBytes)
            {
                // an old binary object (oleObject1.bin, a Word 97 document ...): a compound file whose property sets
                // name its author, its last editor, its manager and company
                using var whole = new MemoryStream();
                from.CopyTo(whole);
                var bytes = whole.ToArray();
                var oleChanged = false;
                try
                {
                    oleChanged = CompoundFile.IsCompoundFile(bytes) && CleanCompoundProperties(bytes);
                }
                catch (InvalidDataException)
                {
                    oleChanged = false; // damaged: copied as it is
                    bytes = whole.ToArray();
                }
                changed |= oleChanged;
                to.Write(bytes);
            }
            else if (CleanerOf(kind, name) is { } clean)
            {
                using var reader = new StreamReader(from, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                var text = reader.ReadToEnd();
                var cleaned = clean(text);
                changed |= !string.Equals(cleaned, text, StringComparison.Ordinal);
                var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(cleaned);
                to.Write(bytes);
            }
            else
            {
                from.CopyTo(to);
            }
        }
        return changed;
    }

    /// <summary>Embedded packages larger than this are copied as they are (they are read into memory).</summary>
    internal const long MaxEmbeddedBytes = 64L * 1024 * 1024;

    private const string SummaryInformation = "\u0005SummaryInformation";
    private const string DocumentSummaryInformation = "\u0005DocumentSummaryInformation";

    /// <summary>The summary section: author (4) and last author (8); the title is kept, as in PDFs.</summary>
    private static readonly Guid s_summarySection = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9");

    /// <summary>The document summary section: manager (14) and company (15).</summary>
    private static readonly Guid s_documentSection = new("D5CDD502-2E9C-101B-9397-08002B2CF9AE");

    /// <summary>The user's own properties: every text taken out (as docProps/custom.xml).</summary>
    private static readonly Guid s_customSection = new("D5CDD505-2E9C-101B-9397-08002B2CF9AE");

    /// <summary>
    /// A compound file's (an old binary Office object's) property sets cleaned in place, the file's length and layout
    /// unchanged: the texts naming people (author, last author, manager, company) and every custom property's text
    /// become zero bytes of the same length (20 December 2026). Whether anything changed.
    /// </summary>
    internal static bool CleanCompoundProperties(byte[] file)
    {
        var compound = CompoundFile.Open(file);
        var changed = false;
        foreach (var name in new[] { SummaryInformation, DocumentSummaryInformation })
        {
            foreach (var (parts, size) in compound.FileExtents(name))
            {
                // the stream's bytes gathered, cleaned, and put back where they came from
                var stream = new byte[size];
                var at = 0;
                foreach (var (offset, length) in parts)
                {
                    var take = (int)Math.Min(length, size - at);
                    if (take <= 0)
                    {
                        break;
                    }
                    if (offset + take > file.Length)
                    {
                        throw new InvalidDataException("The compound file is damaged.");
                    }
                    file.AsSpan((int)offset, take).CopyTo(stream.AsSpan(at));
                    at += take;
                }
                if (!CleanPropertySet(stream))
                {
                    continue;
                }
                changed = true;
                at = 0;
                foreach (var (offset, length) in parts)
                {
                    var take = (int)Math.Min(length, size - at);
                    if (take <= 0)
                    {
                        break;
                    }
                    stream.AsSpan(at, take).CopyTo(file.AsSpan((int)offset));
                    at += take;
                }
            }
        }
        return changed;
    }

    /// <summary>A property set stream (MS-OLEPS) with its people's texts zeroed in place; whether anything changed.</summary>
    internal static bool CleanPropertySet(byte[] stream)
    {
        if (stream.Length < 48 || BinaryPrimitives.ReadUInt16LittleEndian(stream) != 0xFFFE)
        {
            return false;
        }
        var sets = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(24));
        var changed = false;
        for (var i = 0; i < Math.Min(sets, 4); i++)
        {
            var at = 28 + i * 20;
            if (at + 20 > stream.Length)
            {
                break;
            }
            var format = new Guid(stream.AsSpan(at, 16));
            var section = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(at + 16));
            Func<uint, bool>? wanted = format == s_summarySection ? id => id is 4 or 8
                : format == s_documentSection ? id => id is 14 or 15
                : format == s_customSection ? id => id > 1 // 0 = the names' dictionary, 1 = the code page
                : null;
            if (wanted is null || section < 0 || section + 8 > stream.Length)
            {
                continue;
            }
            var count = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(section + 4));
            for (var p = 0; p < Math.Min(count, 4096); p++)
            {
                var pair = section + 8 + p * 8;
                if (pair + 8 > stream.Length)
                {
                    break;
                }
                var id = BinaryPrimitives.ReadUInt32LittleEndian(stream.AsSpan(pair));
                var value = section + BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(pair + 4));
                if (!wanted(id) || value < 0 || value + 8 > stream.Length)
                {
                    continue;
                }
                var type = BinaryPrimitives.ReadUInt16LittleEndian(stream.AsSpan(value));
                var length = BinaryPrimitives.ReadInt32LittleEndian(stream.AsSpan(value + 4));
                var bytes = type switch
                {
                    0x1E => length, // VT_LPSTR: bytes
                    0x1F => length * 2L, // VT_LPWSTR: characters
                    _ => -1L,
                };
                if (bytes <= 0 || value + 8 + bytes > stream.Length)
                {
                    continue;
                }
                var text = stream.AsSpan(value + 8, (int)bytes);
                if (text.ContainsAnyExcept((byte)0))
                {
                    text.Clear();
                    changed = true;
                }
            }
        }
        return changed;
    }

    /// <summary>The kind of an embedded Office / OpenDocument package at <paramref name="part"/>, or null.</summary>
    private static PersonalDataKind? EmbeddedKindOf(PersonalDataKind kind, string part, long length)
    {
        if (length > MaxEmbeddedBytes)
        {
            return null;
        }
        // OpenDocument keeps its objects as folders of the same package ("Object 1/meta.xml"), cleaned as parts
        if (kind == PersonalDataKind.OpenDocument || !part.Contains("/embeddings/", StringComparison.Ordinal))
        {
            return null;
        }
        var inner = KindOf(Path.GetExtension(part));
        return inner is PersonalDataKind.Office or PersonalDataKind.OpenDocument ? inner : null;
    }

    /// <summary>The cleaning of a package part, or null for parts left as they are.</summary>
    private static Func<string, string>? CleanerOf(PersonalDataKind kind, string part)
    {
        if (!part.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        if (kind == PersonalDataKind.OpenDocument)
        {
            if (part.StartsWith("Object ", StringComparison.Ordinal) && part.IndexOf('/', StringComparison.Ordinal) is > 0 and var slash)
            {
                part = part[(slash + 1)..]; // an embedded object's own content / meta
            }
            return part switch
            {
                "meta.xml" => CleanOpenDocumentMeta,
                "content.xml" or "styles.xml" => CleanOpenDocumentContent,
                _ => null,
            };
        }
        return part switch
        {
            "docProps/core.xml" => CleanCoreProperties,
            "docProps/app.xml" => CleanAppProperties,
            "docProps/custom.xml" => CleanCustomProperties,
            _ when part.StartsWith("word/", StringComparison.Ordinal) => CleanWordAuthors,
            _ when part.StartsWith("xl/comments", StringComparison.Ordinal) => CleanSheetCommentAuthors,
            _ when part.StartsWith("xl/persons/", StringComparison.Ordinal) || part is "ppt/authors.xml" || part.StartsWith("word/people", StringComparison.Ordinal) => CleanPeople,
            "ppt/commentAuthors.xml" => CleanPeople,
            _ => null,
        };
    }

    /// <summary>docProps/core.xml: the author and the last editor emptied, the last printing time taken out.</summary>
    internal static string CleanCoreProperties(string xml)
    {
        xml = EmptyElement(xml, "creator");
        xml = EmptyElement(xml, "lastModifiedBy");
        return LastPrinted().Replace(xml, string.Empty);
    }

    /// <summary>docProps/app.xml: the company and the manager emptied.</summary>
    internal static string CleanAppProperties(string xml) => EmptyElement(EmptyElement(xml, "Company"), "Manager");

    /// <summary>docProps/custom.xml: every custom property taken out (they are free text: names, clients, numbers).</summary>
    internal static string CleanCustomProperties(string xml) =>
        Regex.Replace(xml, @"<(?:[\w.-]+:)?property\b[^>]*?(?:/>|>[\s\S]*?</(?:[\w.-]+:)?property>)", string.Empty,
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    /// <summary>Word's parts: the authors and initials of comments and tracked changes.</summary>
    internal static string CleanWordAuthors(string xml) => CleanPeople(xml);

    /// <summary>Excel's notes: their authors.</summary>
    internal static string CleanSheetCommentAuthors(string xml) => SheetAuthor().Replace(xml, "${1}" + Anonymous + "${2}");

    /// <summary>People lists (Word's people.xml, Excel's persons, PowerPoint's comment authors) and author attributes.</summary>
    internal static string CleanPeople(string xml)
    {
        xml = Attribute(xml, "author", Anonymous);
        xml = Attribute(xml, "initials", "A");
        xml = Attribute(xml, "displayName", Anonymous);
        xml = Attribute(xml, "name", Anonymous, onlyIn: "cmAuthor");
        xml = Attribute(xml, "name", Anonymous, onlyIn: "author");
        xml = Attribute(xml, "userId", Anonymous);
        return Attribute(xml, "providerId", "None");
    }

    /// <summary>OpenDocument's meta.xml: the first and last author and who printed it.</summary>
    internal static string CleanOpenDocumentMeta(string xml) =>
        EmptyElement(EmptyElement(EmptyElement(EmptyElement(xml, "initial-creator"), "creator"), "printed-by"), "user-defined");

    /// <summary>OpenDocument's content: the authors of comments and tracked changes.</summary>
    internal static string CleanOpenDocumentContent(string xml) => CreatorElement().Replace(xml, "${1}" + Anonymous + "${2}");

    /// <summary>Every element of that local name (any prefix) emptied; a self-closed one stays.</summary>
    private static string EmptyElement(string xml, string localName) =>
        Regex.Replace(xml, $@"(<(?:[\w.-]+:)?{Regex.Escape(localName)}\b[^>]*?(?<!/)>)[\s\S]*?(</(?:[\w.-]+:)?{Regex.Escape(localName)}>)", "$1$2",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));

    /// <summary>Every attribute of that local name (any prefix) set to <paramref name="value"/>; only in elements named <paramref name="onlyIn"/> when given.</summary>
    private static string Attribute(string xml, string localName, string value, string? onlyIn = null)
    {
        var attribute = $@"(\s(?:[\w.-]+:)?{Regex.Escape(localName)}=)(""[^""]*""|'[^']*')";
        if (onlyIn is null)
        {
            return Regex.Replace(xml, attribute, m => m.Groups[1].Value + m.Groups[2].Value[0] + value + m.Groups[2].Value[0],
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
        }
        return Regex.Replace(xml, $@"<(?:[\w.-]+:)?{Regex.Escape(onlyIn)}\b[^>]*>",
            tag => Regex.Replace(tag.Value, attribute, m => m.Groups[1].Value + m.Groups[2].Value[0] + value + m.Groups[2].Value[0], RegexOptions.CultureInvariant),
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(5));
    }

    [GeneratedRegex(@"<(?:[\w.-]+:)?lastPrinted\b[^>]*?(?:/>|>[\s\S]*?</(?:[\w.-]+:)?lastPrinted>)", RegexOptions.CultureInvariant)]
    private static partial Regex LastPrinted();

    [GeneratedRegex(@"(<(?:[\w.-]+:)?author\b[^>/]*>)[^<]*(</(?:[\w.-]+:)?author>)", RegexOptions.CultureInvariant)]
    private static partial Regex SheetAuthor();

    [GeneratedRegex(@"(<dc:creator\b[^>/]*>)[^<]*(</dc:creator>)", RegexOptions.CultureInvariant)]
    private static partial Regex CreatorElement();

    // ---------------------------------------------------------------- PDF

    private static readonly string[] s_pdfKeys = ["Author", "Creator", "Producer", "Subject", "Keywords"];

    /// <summary>The Info values the PDF cleaning empties (checked again through PDFium after it).</summary>
    public static IReadOnlyList<string> PdfKeys => s_pdfKeys;

    private static readonly string[] s_xmpElements = ["dc:creator", "dc:subject", "dc:description", "pdf:Producer", "pdf:Keywords", "xmp:CreatorTool", "pdf:Author"];

    /// <summary>
    /// A PDF with the values of its document information (<see cref="PdfKeys"/>) and the same fields of its plain XMP
    /// packets overwritten with spaces in place: no byte moves, so its cross-reference table stays right and every
    /// revision of the file is cleaned. Null when it has none or is protected (its strings are encrypted). Data kept in
    /// compressed parts is not reached: callers check the result (<see cref="PdfDocument.MetaText"/>).
    /// </summary>
    public static byte[]? CleanPdf(byte[] pdf)
    {
        if (IndexOf(pdf, "/Encrypt"u8, 0) >= 0)
        {
            return null;
        }
        var result = (byte[])pdf.Clone();
        var changed = false;
        foreach (var key in s_pdfKeys)
        {
            var name = Encoding.ASCII.GetBytes("/" + key);
            for (var at = IndexOf(result, name, 0); at >= 0; at = IndexOf(result, name, at + name.Length))
            {
                var after = at + name.Length;
                // a whole name (not /AuthorX), then a string value
                if (after < result.Length && !IsDelimiter(result[after]) && !IsSpace(result[after]))
                {
                    continue;
                }
                var value = after;
                while (value < result.Length && IsSpace(result[value]))
                {
                    value++;
                }
                if (value < result.Length && result[value] == '(')
                {
                    changed |= BlankLiteral(result, value);
                }
                else if (value + 1 < result.Length && result[value] == '<' && result[value + 1] != '<')
                {
                    changed |= BlankHex(result, value);
                }
            }
        }
        changed |= BlankXmp(result);
        return changed ? result : null;
    }

    /// <summary>The inside of a literal string at <paramref name="open"/> ('(') replaced with spaces; whether any was not.</summary>
    private static bool BlankLiteral(byte[] data, int open)
    {
        var depth = 0;
        var changed = false;
        for (var i = open; i < data.Length; i++)
        {
            var b = data[i];
            if (i > open && depth >= 1 && b == '\\' && i + 1 < data.Length)
            {
                changed |= data[i] != ' ' || data[i + 1] != ' ';
                data[i] = (byte)' ';
                data[i + 1] = (byte)' ';
                i++;
                continue;
            }
            if (b == '(')
            {
                depth++;
                if (depth > 1)
                {
                    data[i] = (byte)' ';
                    changed = true;
                }
                continue;
            }
            if (b == ')')
            {
                depth--;
                if (depth == 0)
                {
                    return changed;
                }
                data[i] = (byte)' ';
                changed = true;
                continue;
            }
            if (b != ' ')
            {
                data[i] = (byte)' ';
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>A hex string at <paramref name="open"/> ('&lt;') made all spaces (UTF-16 ones keep their mark).</summary>
    private static bool BlankHex(byte[] data, int open)
    {
        var end = Array.IndexOf(data, (byte)'>', open + 1);
        if (end < 0)
        {
            return false;
        }
        var digits = new List<int>();
        for (var i = open + 1; i < end; i++)
        {
            if (Uri.IsHexDigit((char)data[i]))
            {
                digits.Add(i);
            }
            else if (!IsSpace(data[i]))
            {
                return false; // not a hex string
            }
        }
        var utf16 = digits.Count >= 4 && Encoding.ASCII.GetString([.. digits.Take(4).Select(i => data[i])]).Equals("FEFF", StringComparison.OrdinalIgnoreCase);
        var pattern = utf16 ? "0020" : "20";
        var changed = false;
        for (var k = utf16 ? 4 : 0; k < digits.Count; k++)
        {
            var digit = (byte)pattern[(k - (utf16 ? 4 : 0)) % pattern.Length];
            changed |= data[digits[k]] != digit;
            data[digits[k]] = digit;
        }
        return changed;
    }

    /// <summary>The people and programs in the plain XMP packets (element text and attributes) replaced with spaces.</summary>
    private static bool BlankXmp(byte[] data)
    {
        var changed = false;
        for (var start = IndexOf(data, "<x:xmpmeta"u8, 0); start >= 0; start = IndexOf(data, "<x:xmpmeta"u8, start + 1))
        {
            var end = IndexOf(data, "</x:xmpmeta>"u8, start);
            if (end < 0)
            {
                break;
            }
            foreach (var element in s_xmpElements)
            {
                var open = Encoding.ASCII.GetBytes("<" + element);
                var close = Encoding.ASCII.GetBytes("</" + element + ">");
                for (var at = IndexOf(data, open, start); at >= 0 && at < end; at = IndexOf(data, open, at + 1))
                {
                    var tagEnd = Array.IndexOf(data, (byte)'>', at);
                    var closeAt = IndexOf(data, close, at);
                    if (tagEnd < 0 || data[tagEnd - 1] == '/' || closeAt < 0 || closeAt > end)
                    {
                        continue;
                    }
                    changed |= BlankText(data, tagEnd + 1, closeAt);
                }
                // the attribute form: pdf:Producer="..."
                var attribute = Encoding.ASCII.GetBytes(element + "=");
                for (var at = IndexOf(data, attribute, start); at >= 0 && at < end; at = IndexOf(data, attribute, at + 1))
                {
                    var quote = at + attribute.Length;
                    if (quote < data.Length && data[quote] is (byte)'"' or (byte)'\'')
                    {
                        var closing = Array.IndexOf(data, data[quote], quote + 1);
                        if (closing > quote && closing < end)
                        {
                            changed |= BlankText(data, quote + 1, closing);
                        }
                    }
                }
            }
            start = end;
        }
        return changed;
    }

    /// <summary>The text between <paramref name="from"/> and <paramref name="to"/> made spaces, the tags inside kept.</summary>
    private static bool BlankText(byte[] data, int from, int to)
    {
        var changed = false;
        var inTag = false;
        for (var i = from; i < to; i++)
        {
            if (data[i] == '<')
            {
                inTag = true;
            }
            else if (data[i] == '>')
            {
                inTag = false;
            }
            else if (!inTag && !IsSpace(data[i]))
            {
                data[i] = (byte)' ';
                changed = true;
            }
        }
        return changed;
    }

    private static bool IsSpace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'\f' or 0;

    private static bool IsDelimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    private static int IndexOf(byte[] data, ReadOnlySpan<byte> value, int from) =>
        from >= data.Length ? -1 : data.AsSpan(from).IndexOf(value) is var i and >= 0 ? from + i : -1;
}
