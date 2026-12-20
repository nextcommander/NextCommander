using System.IO.Compression;
using System.Text;
using NextCommander.Core.Documents;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>Removing personal data (user's request, 20 December 2026): Office and OpenDocument packages, PDFs, the job.</summary>
public sealed class PersonalDataTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private sealed class FolderTrash(string folder) : ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N")));
            Moved.Add(nativePath);
            return Task.CompletedTask;
        }
    }

    private static byte[] Package(params (string Name, string Text)[] parts)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in parts)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return stream.ToArray();
    }

    private static Dictionary<string, string> Parts(byte[] package)
    {
        using var zip = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var reader = new StreamReader(e.Open());
            return reader.ReadToEnd();
        });
    }

    private static (bool Changed, Dictionary<string, string> Parts) Clean(byte[] package, PersonalDataKind kind)
    {
        using var target = new MemoryStream();
        var changed = PersonalData.CleanPackage(new MemoryStream(package), target, kind);
        return (changed, Parts(target.ToArray()));
    }

    [Fact]
    public void Kinds_and_scopes_are_known_by_the_extension()
    {
        Assert.Equal(PersonalDataKind.Photo, PersonalData.KindOf(".JPG"));
        Assert.Equal(PersonalDataKind.Office, PersonalData.KindOf(".docx"));
        Assert.Equal(PersonalDataKind.OpenDocument, PersonalData.KindOf(".odt"));
        Assert.Equal(PersonalDataKind.Pdf, PersonalData.KindOf(".pdf"));
        Assert.Equal(PersonalDataKind.None, PersonalData.KindOf(".txt"));
        Assert.True(PersonalData.Handles(PersonalDataKind.Photo, PersonalDataScope.Location));
        Assert.False(PersonalData.Handles(PersonalDataKind.Pdf, PersonalDataScope.Location));
        Assert.True(PersonalData.Handles(PersonalDataKind.Pdf, PersonalDataScope.Everything));
    }

    [Fact]
    public void An_office_document_loses_its_people_and_keeps_its_text()
    {
        const string body = "<w:document xmlns:w=\"w\"><w:body><w:p><w:ins w:id=\"1\" w:author=\"Jane Doe\" w:date=\"2026-01-01\"><w:r><w:t>Hello</w:t></w:r></w:ins></w:p></w:body></w:document>";
        var docx = Package(
            ("[Content_Types].xml", "<Types/>"),
            ("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\" xmlns:dc=\"d\"><dc:title>Plan</dc:title><dc:creator>Jane Doe</dc:creator><cp:lastModifiedBy>John Roe</cp:lastModifiedBy><cp:lastPrinted>2026-02-02T10:00:00Z</cp:lastPrinted></cp:coreProperties>"),
            ("docProps/app.xml", "<Properties><Company>Acme</Company><Manager>Boss</Manager><Pages>1</Pages></Properties>"),
            ("word/document.xml", body),
            ("word/comments.xml", "<w:comments xmlns:w=\"w\"><w:comment w:id=\"0\" w:author=\"Jane Doe\" w:initials=\"JD\"><w:p/></w:comment></w:comments>"),
            ("word/people.xml", "<w15:people xmlns:w15=\"x\"><w15:person w15:author=\"Jane Doe\"><w15:presenceInfo w15:providerId=\"AD\" w15:userId=\"jane@example.com\"/></w15:person></w15:people>"));
        var (changed, parts) = Clean(docx, PersonalDataKind.Office);
        Assert.True(changed);
        var all = string.Concat(parts.Values);
        Assert.DoesNotContain("Jane", all, StringComparison.Ordinal);
        Assert.DoesNotContain("John", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme", all, StringComparison.Ordinal);
        Assert.DoesNotContain("Boss", all, StringComparison.Ordinal);
        Assert.DoesNotContain("jane@example.com", all, StringComparison.Ordinal);
        Assert.DoesNotContain("lastPrinted", all, StringComparison.Ordinal);
        Assert.Contains("<dc:title>Plan</dc:title>", parts["docProps/core.xml"], StringComparison.Ordinal);
        Assert.Contains("<w:t>Hello</w:t>", parts["word/document.xml"], StringComparison.Ordinal);
        Assert.Contains("w:author=\"Author\"", parts["word/document.xml"], StringComparison.Ordinal);
        Assert.Contains("<Pages>1</Pages>", parts["docProps/app.xml"], StringComparison.Ordinal);
        Assert.Equal(6, parts.Count);

        // a cleaned document has nothing more to take
        var (again, _) = Clean(Package([.. parts.Select(p => (p.Key, p.Value))]), PersonalDataKind.Office);
        Assert.False(again);
    }

    [Fact]
    public void Sheet_notes_and_slide_comment_authors_are_made_anonymous()
    {
        var xlsx = Package(("xl/comments1.xml", "<comments><authors><author>Jane Doe</author></authors></comments>"));
        Assert.DoesNotContain("Jane", Clean(xlsx, PersonalDataKind.Office).Parts["xl/comments1.xml"], StringComparison.Ordinal);
        var pptx = Package(("ppt/commentAuthors.xml", "<p:cmAuthorLst xmlns:p=\"p\"><p:cmAuthor id=\"1\" name=\"Jane Doe\" initials=\"JD\"/></p:cmAuthorLst>"));
        var slides = Clean(pptx, PersonalDataKind.Office).Parts["ppt/commentAuthors.xml"];
        Assert.DoesNotContain("Jane", slides, StringComparison.Ordinal);
        Assert.DoesNotContain("JD", slides, StringComparison.Ordinal);
    }

    [Fact]
    public void An_opendocument_file_loses_its_people_and_keeps_its_mimetype_first_and_stored()
    {
        var odt = Package(
            ("mimetype", "application/vnd.oasis.opendocument.text"),
            ("meta.xml", "<office:meta xmlns:meta=\"m\" xmlns:dc=\"d\"><meta:initial-creator>Jane Doe</meta:initial-creator><dc:creator>John Roe</dc:creator><meta:printed-by>Jane Doe</meta:printed-by><dc:title>Plan</dc:title></office:meta>"),
            ("content.xml", "<office:annotation><dc:creator>Jane Doe</dc:creator><text:p>Note</text:p></office:annotation>"));
        using var target = new MemoryStream();
        Assert.True(PersonalData.CleanPackage(new MemoryStream(odt), target, PersonalDataKind.OpenDocument));
        using var zip = new ZipArchive(new MemoryStream(target.ToArray()), ZipArchiveMode.Read);
        Assert.Equal("mimetype", zip.Entries[0].FullName);
        Assert.Equal(zip.Entries[0].Length, zip.Entries[0].CompressedLength);
        var parts = Parts(target.ToArray());
        Assert.DoesNotContain("Jane", parts["meta.xml"] + parts["content.xml"], StringComparison.Ordinal);
        Assert.DoesNotContain("John", parts["meta.xml"], StringComparison.Ordinal);
        Assert.Contains("<dc:title>Plan</dc:title>", parts["meta.xml"], StringComparison.Ordinal);
        Assert.Contains("<text:p>Note</text:p>", parts["content.xml"], StringComparison.Ordinal);
    }

    private static byte[] PdfWithInfo(string info)
    {
        var pdf = NextCommander.Tests.Shared.TestDocuments.Pdf(1, title: "Plan");
        // the Info dictionary written for the title, widened in place by the same number of bytes elsewhere would move
        // the offsets: put the values into the title's own object, which is the last one before the cross-references
        var text = Encoding.Latin1.GetString(pdf);
        var title = "<< /Title (Plan) >>";
        var padded = "<< /Title (Plan) " + info + " >>";
        var shift = padded.Length - title.Length;
        var at = text.IndexOf(title, StringComparison.Ordinal);
        text = text.Replace(title, padded, StringComparison.Ordinal);
        var startxref = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + "startxref\n".Length;
        var end = text.IndexOf('\n', startxref);
        var xref = long.Parse(text[startxref..end], System.Globalization.CultureInfo.InvariantCulture) + shift;
        text = text[..startxref] + xref.ToString(System.Globalization.CultureInfo.InvariantCulture) + text[end..];
        Assert.True(at > 0);
        return Encoding.Latin1.GetBytes(text);
    }

    [Fact]
    public void A_pdf_loses_its_author_and_creator_in_place_and_keeps_its_title()
    {
        var pdf = PdfWithInfo("/Author (Jane \\(JD\\) Doe) /Creator <FEFF004A0061006E0065> /Producer (Writer) /Keywords (secret)");
        var cleaned = PersonalData.CleanPdf(pdf);
        Assert.NotNull(cleaned);
        Assert.Equal(pdf.Length, cleaned.Length);
        var text = Encoding.Latin1.GetString(cleaned);
        Assert.DoesNotContain("Jane", text, StringComparison.Ordinal);
        Assert.DoesNotContain("004A", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.Contains("/Title (Plan)", text, StringComparison.Ordinal);
        Assert.Null(PersonalData.CleanPdf(cleaned));
        if (PdfDocument.IsAvailable)
        {
            using var document = PdfDocument.Open(cleaned);
            Assert.Equal(1, document.PageCount);
            Assert.Equal("Plan", document.MetaText("Title"));
            Assert.All(PersonalData.PdfKeys, k => Assert.Null(document.MetaText(k)));
        }
    }

    [Fact]
    public void A_protected_pdf_is_not_touched()
    {
        var pdf = NextCommander.Tests.Shared.TestDocuments.Pdf(1, password: "pw");
        Assert.Null(PersonalData.CleanPdf(pdf));
    }

    [Fact]
    public async Task The_job_cleans_in_place_sends_the_originals_to_the_trash_and_leaves_the_rest()
    {
        var docx = Path.Combine(_dir.Root, "plan.docx");
        File.WriteAllBytes(docx, Package(("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\" xmlns:dc=\"d\"><dc:creator>Jane Doe</dc:creator></cp:coreProperties>")));
        var time = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(docx, time);
        var clean = Path.Combine(_dir.Root, "clean.docx");
        File.WriteAllBytes(clean, Package(("docProps/app.xml", "<Properties><Pages>1</Pages></Properties>")));
        var locked = Path.Combine(_dir.Root, "locked.pdf");
        File.WriteAllBytes(locked, NextCommander.Tests.Shared.TestDocuments.Pdf(1, password: "pw"));
        var photo = Path.Combine(_dir.Root, "photo.jpg");
        File.WriteAllBytes(photo, [1, 2, 3]);

        var trash = new FolderTrash(Path.Combine(_dir.Root, "trash"));
        var job = new PersonalDataJob([docx, clean, locked, photo], PersonalDataScope.Everything, trash)
        {
            CleanPhoto = (bytes, scope) => scope == PersonalDataScope.Everything ? [9, 9] : null,
        };
        await job.RunAsync();

        Assert.Equal([docx, photo], job.Cleaned.Order(StringComparer.Ordinal));
        Assert.Equal([clean], job.Unchanged);
        Assert.Equal(locked, Assert.Single(job.NotCleaned).Path);
        Assert.Equal([docx, photo], trash.Moved.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Jane", string.Concat(Parts(File.ReadAllBytes(docx)).Values), StringComparison.Ordinal);
        Assert.Equal(time, File.GetLastWriteTimeUtc(docx));
        Assert.Equal([9, 9], File.ReadAllBytes(photo));
        Assert.Equal(4, Directory.GetFiles(_dir.Root).Length); // no temp file left behind
        Assert.Equal([docx, photo], ((NextCommander.Core.Operations.IFileMakingJob)job).Made.Order(StringComparer.Ordinal));
    }
}
