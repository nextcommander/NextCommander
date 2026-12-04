using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Search;

/// <summary>Plain text of zip-based documents (Office XML, OpenDocument, EPUB) for content search.</summary>
public static partial class OfficeText
{
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "docx", "docm", "dotx", "xlsx", "xlsm", "pptx", "pptm", "odt", "ods", "odp", "odg", "ott", "epub",
    };

    public static bool IsSupported(string extension) => Extensions.Contains(extension);

    /// <summary>The most text taken from one document (characters); content search finds nothing beyond it.</summary>
    public const int MaxText = 32 * 1024 * 1024;

    /// <summary>
    /// Extracted text, or null when the file is not a readable zip. The parts are read as XML streams, the text kept
    /// only (memory audit, 4 December 2026: each part was read whole into a string and copied twice by the tag regexes,
    /// with up to 8 files at a time).
    /// </summary>
    public static async Task<string?> ExtractAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var sb = new StringBuilder();
            foreach (var entry in zip.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (sb.Length >= MaxText)
                {
                    break;
                }
                if (!IsTextPart(entry.FullName) || entry.Length > 64 * 1024 * 1024)
                {
                    continue;
                }
                var start = sb.Length;
                try
                {
                    await using var part = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    await AppendXmlTextAsync(part, sb, cancellationToken).ConfigureAwait(false);
                }
                catch (System.Xml.XmlException)
                {
                    // an HTML part that is no XML: its tags taken out as before
                    sb.Length = start;
                    await using var part = await entry.OpenAsync(cancellationToken).ConfigureAwait(false);
                    using var reader = new StreamReader(part, Encoding.UTF8);
                    sb.Append(XmlToText(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false)));
                }
                sb.Append('\n');
            }
            if (sb.Length > MaxText)
            {
                sb.Length = MaxText;
            }
            return sb.ToString();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>The elements whose end is a line break (paragraphs, headings, cells, rows, list items).</summary>
    private static readonly HashSet<string> s_breakAfter = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "h", "div", "li", "h1", "h2", "h3", "h4", "h5", "h6", "si", "c", "row", "tr", "td",
    };

    /// <summary>The elements that are a line break themselves (line breaks, tabs, spaces of OpenDocument).</summary>
    private static readonly HashSet<string> s_breaks = new(StringComparer.OrdinalIgnoreCase) { "br", "tab", "s", "line-break" };

    private static async Task AppendXmlTextAsync(Stream part, StringBuilder sb, CancellationToken cancellationToken)
    {
        var settings = new System.Xml.XmlReaderSettings
        {
            Async = true,
            DtdProcessing = System.Xml.DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        };
        using var xml = System.Xml.XmlReader.Create(part, settings);
        while (await xml.ReadAsync().ConfigureAwait(false))
        {
            switch (xml.NodeType)
            {
                case System.Xml.XmlNodeType.Text or System.Xml.XmlNodeType.CDATA or System.Xml.XmlNodeType.SignificantWhitespace or System.Xml.XmlNodeType.Whitespace:
                    sb.Append(xml.Value);
                    break;
                case System.Xml.XmlNodeType.Element when s_breaks.Contains(xml.LocalName):
                    sb.Append('\n');
                    break;
                case System.Xml.XmlNodeType.EndElement when s_breakAfter.Contains(xml.LocalName):
                    sb.Append('\n');
                    break;
            }
            if (sb.Length >= MaxText)
            {
                return;
            }
            if ((sb.Length & 0xFFF) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
        }
    }

    private static bool IsTextPart(string name)
    {
        if (name.Contains("_rels/", StringComparison.Ordinal) || name.StartsWith('['))
        {
            return false;
        }
        var lower = name.ToLowerInvariant();
        if (lower.EndsWith(".xhtml", StringComparison.Ordinal) || lower.EndsWith(".html", StringComparison.Ordinal) || lower.EndsWith(".htm", StringComparison.Ordinal))
        {
            return true;
        }
        if (!lower.EndsWith(".xml", StringComparison.Ordinal))
        {
            return false;
        }
        // Skip styles, settings, themes, metadata: only parts with document text.
        return lower is "content.xml" or "word/document.xml" or "xl/sharedstrings.xml"
            || lower.StartsWith("word/header", StringComparison.Ordinal) || lower.StartsWith("word/footer", StringComparison.Ordinal)
            || lower.StartsWith("word/footnotes", StringComparison.Ordinal) || lower.StartsWith("word/endnotes", StringComparison.Ordinal)
            || lower.StartsWith("word/comments", StringComparison.Ordinal)
            || lower.StartsWith("xl/worksheets/sheet", StringComparison.Ordinal)
            || lower.StartsWith("ppt/slides/slide", StringComparison.Ordinal) || lower.StartsWith("ppt/notesslides/", StringComparison.Ordinal);
    }

    /// <summary>Strips tags; paragraph-like closing tags become line breaks so words of different paragraphs don't join.</summary>
    public static string XmlToText(string xml)
    {
        var withBreaks = BreakTags().Replace(xml, "\n");
        var noTags = AnyTag().Replace(withBreaks, string.Empty);
        return WebUtility.HtmlDecode(noTags);
    }

    [GeneratedRegex(@"</(?:w:p|a:p|text:p|text:h|p|div|li|h[1-6]|si|c|row|tr|td)>|<(?:w:br|w:tab|text:tab|text:s|text:line-break|br)\b[^>]*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTags();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AnyTag();
}
