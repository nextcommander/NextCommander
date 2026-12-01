using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace NextCommander.Core.Text;

/// <summary>Counts of a text (the editor's Statistics).</summary>
public sealed record TextStats(int Lines, int Words, int Characters, int CharactersWithoutSpaces, long Bytes);

/// <summary>
/// The content tools of the F4 editor (user's request, 1 December 2026): JSON / XML formatted or made compact,
/// Base64 and URL encoding, counts. Each throws <see cref="FormatException"/> with a readable message when the text
/// does not parse, so the editor can say so and leave the text alone.
/// </summary>
public static class TextTransforms
{
    private static readonly JsonDocumentOptions s_jsonRead = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>JSON written again with one value per line, <paramref name="indentSize"/> spaces deep; letters of every language kept as they are.</summary>
    public static string FormatJson(string text, int indentSize = 2) => WriteJson(text, indented: true, indentSize);

    /// <summary>JSON on one line without spaces.</summary>
    public static string MinifyJson(string text) => WriteJson(text, indented: false, 2);

    private static string WriteJson(string text, bool indented, int indentSize)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, s_jsonRead);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"This is not valid JSON (line {(ex.LineNumber ?? 0) + 1}): {ex.Message}", ex);
        }
        using (document)
        {
            using var memory = new MemoryStream();
            using (var writer = new Utf8JsonWriter(memory, new JsonWriterOptions
            {
                Indented = indented,
                IndentSize = Math.Clamp(indentSize, 1, 16),
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                document.WriteTo(writer);
            }
            return Encoding.UTF8.GetString(memory.ToArray());
        }
    }

    /// <summary>XML indented, one element per line; the declaration kept when there was one.</summary>
    public static string FormatXml(string text, int indentSize = 2)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(text, LoadOptions.None);
        }
        catch (XmlException ex)
        {
            throw new FormatException($"This is not valid XML (line {ex.LineNumber}): {ex.Message}", ex);
        }
        var settings = new XmlWriterSettings
        {
            Indent = true,
            IndentChars = new string(' ', Math.Clamp(indentSize, 1, 16)),
            OmitXmlDeclaration = document.Declaration is null,
            NewLineChars = "\n",
        };
        var result = new StringBuilder();
        using (var writer = XmlWriter.Create(new StringWriterWithEncoding(result, document.Declaration?.Encoding), settings))
        {
            document.Save(writer);
        }
        return result.ToString();
    }

    public static string Base64Encode(string text, Encoding encoding) => Convert.ToBase64String(encoding.GetBytes(text));

    public static string Base64Decode(string text, Encoding encoding)
    {
        try
        {
            return encoding.GetString(Convert.FromBase64String(string.Concat(text.Where(c => !char.IsWhiteSpace(c)))));
        }
        catch (FormatException ex)
        {
            throw new FormatException("This is not Base64 text.", ex);
        }
    }

    public static string UrlEncode(string text) => Uri.EscapeDataString(text);

    /// <summary>%XX escapes made characters again ("+" stays as it is: it is a space only in form data).</summary>
    public static string UrlDecode(string text) => Uri.UnescapeDataString(text);

    /// <summary>Lines, words (runs of letters / digits between spaces), characters with and without spaces, bytes in the file's encoding.</summary>
    public static TextStats Stats(string text, Encoding encoding)
    {
        var lines = text.Length == 0 ? 0 : 1;
        var words = 0;
        var nonSpace = 0;
        var inWord = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n' || (c == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')))
            {
                lines++;
            }
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
                continue;
            }
            nonSpace++;
            if (!inWord)
            {
                words++;
                inWord = true;
            }
        }
        if (text.EndsWith('\n') || text.EndsWith('\r'))
        {
            lines--; // the last line ending opens no new line
        }
        return new TextStats(lines, words, text.Length, nonSpace, encoding.GetByteCount(text));
    }

    /// <summary>A StringWriter that names the document's own encoding in the declaration (not UTF-16).</summary>
    private sealed class StringWriterWithEncoding(StringBuilder builder, string? encoding) : StringWriter(builder, System.Globalization.CultureInfo.InvariantCulture)
    {
        public override Encoding Encoding => encoding is { Length: > 0 } name && TryGet(name) is { } e ? e : new UTF8Encoding(false);

        private static Encoding? TryGet(string name)
        {
            try
            {
                return Encoding.GetEncoding(name);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
