using System.IO.Compression;
using System.Text;
using NextCommander.Core.Search;

namespace NextCommander.Core.Tests;

/// <summary>The text of zip-based documents for content search, read as XML streams (memory audit, 4 December 2026).</summary>
public sealed class OfficeTextTests
{
    private static MemoryStream Zip(params (string Name, string Text)[] parts)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task Paragraphs_cells_and_breaks_become_lines()
    {
        using var docx = Zip(
            ("word/document.xml", """
                <?xml version="1.0" encoding="UTF-8"?>
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>
                <w:p><w:r><w:t>Çağrı &amp; şurada</w:t></w:r></w:p><w:p><w:r><w:t>ikinci</w:t><w:br/><w:t>satır</w:t></w:r></w:p>
                </w:body></w:document>
                """),
            ("word/styles.xml", "<styles><name>Heading</name></styles>"),
            ("xl/sharedStrings.xml", "<sst><si><t>hücre bir</t></si><si><t>hücre iki</t></si></sst>"),
            ("OEBPS/chapter.html", "<html><body><p>not xml<br>at all</body></html>"));
        var text = await OfficeText.ExtractAsync(docx, CancellationToken.None);
        var lines = text!.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        Assert.Contains("Çağrı & şurada", lines);
        Assert.Contains("ikinci", lines);
        Assert.Contains("satır", lines);
        Assert.Contains("hücre bir", lines);
        Assert.Contains("hücre iki", lines);
        Assert.DoesNotContain("Heading", text, StringComparison.Ordinal); // styles are no document text
        Assert.Contains("not xml", text, StringComparison.Ordinal); // an HTML part that is no XML: its tags taken out
        Assert.Contains("at all", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Not_a_zip_is_null()
    {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes("plain text"));
        Assert.Null(await OfficeText.ExtractAsync(stream, CancellationToken.None));
    }
}
