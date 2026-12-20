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

    [Fact]
    public void Custom_properties_user_fields_and_embedded_documents_are_cleaned()
    {
        var inner = Package(("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\" xmlns:dc=\"d\"><dc:creator>Jane Doe</dc:creator></cp:coreProperties>"));
        byte[] outer;
        using (var stream = new MemoryStream())
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("docProps/custom.xml").Open()))
                {
                    w.Write("<Properties xmlns:vt=\"v\"><property fmtid=\"x\" pid=\"2\" name=\"Client\"><vt:lpwstr>Acme, John Roe</vt:lpwstr></property></Properties>");
                }
                using var e = zip.CreateEntry("word/embeddings/Microsoft_Excel_Worksheet.xlsx").Open();
                e.Write(inner);
            }
            outer = stream.ToArray();
        }
        using var target = new MemoryStream();
        Assert.True(PersonalData.CleanPackage(new MemoryStream(outer), target, PersonalDataKind.Office));
        using var cleaned = new ZipArchive(new MemoryStream(target.ToArray()), ZipArchiveMode.Read);
        using (var r = new StreamReader(cleaned.GetEntry("docProps/custom.xml")!.Open()))
        {
            var custom = r.ReadToEnd();
            Assert.DoesNotContain("John", custom, StringComparison.Ordinal);
            Assert.Contains("<Properties", custom, StringComparison.Ordinal);
        }
        using var embedded = new MemoryStream();
        cleaned.GetEntry("word/embeddings/Microsoft_Excel_Worksheet.xlsx")!.Open().CopyTo(embedded);
        Assert.DoesNotContain("Jane", Parts(embedded.ToArray())["docProps/core.xml"], StringComparison.Ordinal);

        var odt = Package(
            ("meta.xml", "<office:meta xmlns:meta=\"m\"><meta:user-defined meta:name=\"Client\">John Roe</meta:user-defined></office:meta>"),
            ("Object 1/meta.xml", "<office:meta xmlns:meta=\"m\"><meta:initial-creator>Jane Doe</meta:initial-creator></office:meta>"));
        var (changed, parts) = Clean(odt, PersonalDataKind.OpenDocument);
        Assert.True(changed);
        Assert.DoesNotContain("John", parts["meta.xml"], StringComparison.Ordinal);
        Assert.DoesNotContain("Jane", parts["Object 1/meta.xml"], StringComparison.Ordinal);
    }

    /// <summary>A property set stream (MS-OLEPS) of one section with VT_LPSTR values.</summary>
    internal static byte[] PropertySet(Guid format, params (uint Id, string Text)[] values)
    {
        var body = new MemoryStream();
        var offsets = new List<int>();
        var start = 8 + values.Length * 8;
        foreach (var (_, text) in values)
        {
            offsets.Add(start + (int)body.Length);
            var bytes = Encoding.ASCII.GetBytes(text + "\0");
            body.Write(BitConverter.GetBytes(0x1E));
            body.Write(BitConverter.GetBytes(bytes.Length));
            body.Write(bytes);
            while (body.Length % 4 != 0)
            {
                body.WriteByte(0);
            }
        }
        var stream = new MemoryStream();
        stream.Write([0xFE, 0xFF, 0, 0, 0, 0, 0, 0]);
        stream.Write(new byte[16]); // the class id
        stream.Write(BitConverter.GetBytes(1));
        stream.Write(format.ToByteArray());
        stream.Write(BitConverter.GetBytes(48));
        stream.Write(BitConverter.GetBytes(start + (int)body.Length));
        stream.Write(BitConverter.GetBytes(values.Length));
        for (var i = 0; i < values.Length; i++)
        {
            stream.Write(BitConverter.GetBytes(values[i].Id));
            stream.Write(BitConverter.GetBytes(offsets[i]));
        }
        body.WriteTo(stream);
        return stream.ToArray();
    }

    [Fact]
    public void Old_binary_objects_lose_their_people_in_place()
    {
        var summary = PropertySet(new Guid("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), (2, "Budget"), (4, "Jane Doe"), (8, "John Roe"));
        // a big one (past the mini stream's 4,096 bytes): the company in sectors of their own
        var document = PropertySet(new Guid("D5CDD502-2E9C-101B-9397-08002B2CF9AE"), (14, "Mary Major"), (15, "Acme " + new string('x', 5000)));
        var ole = NextCommander.Tests.Shared.TestDocuments.CompoundFile(("\u0005SummaryInformation", summary), ("\u0005DocumentSummaryInformation", document),
            ("Contents", Encoding.ASCII.GetBytes("the object itself")));
        byte[] outer;
        using (var stream = new MemoryStream())
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                using var e = zip.CreateEntry("word/embeddings/oleObject1.bin").Open();
                e.Write(ole);
            }
            outer = stream.ToArray();
        }
        using var target = new MemoryStream();
        Assert.True(PersonalData.CleanPackage(new MemoryStream(outer), target, PersonalDataKind.Office));
        using var cleaned = new ZipArchive(new MemoryStream(target.ToArray()), ZipArchiveMode.Read);
        using var embedded = new MemoryStream();
        cleaned.GetEntry("word/embeddings/oleObject1.bin")!.Open().CopyTo(embedded);
        var bytes = embedded.ToArray();
        Assert.Equal(ole.Length, bytes.Length); // in place: the same layout
        var text = Encoding.ASCII.GetString(bytes);
        Assert.DoesNotContain("Jane", text, StringComparison.Ordinal);
        Assert.DoesNotContain("John", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Mary", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme", text, StringComparison.Ordinal);
        Assert.Contains("Budget", text, StringComparison.Ordinal); // the title stays, as in PDFs
        var compound = CompoundFile.Open(bytes);
        Assert.Equal("the object itself", Encoding.ASCII.GetString(compound.Read("Contents")!));
        Assert.Equal(summary.Length, compound.Read("\u0005SummaryInformation")!.Length);

        // nothing to take out: unchanged
        Assert.False(PersonalData.CleanCompoundProperties(bytes));
    }

    /// <summary>A place of another kind ("far://") kept in a local folder.</summary>
    private sealed class FarPlace(string folder) : IFileSystemProvider
    {
        public string Scheme => "far";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read | ProviderCapabilities.Write | ProviderCapabilities.SetTimes;

        public int Writes { get; private set; }

        private string Local(VfsPath path) => Path.Combine(folder, path.Name);

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<VfsEntry?>(File.Exists(Local(path))
                ? new VfsEntry { Name = path.Name, Path = path, Size = new FileInfo(Local(path)).Length, LastWriteTime = File.GetLastWriteTimeUtc(Local(path)) }
                : null);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Task.FromResult<Stream>(File.OpenRead(Local(path)));

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken)
        {
            Writes++;
            return Task.FromResult<Stream>(new FileStream(Local(path), overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write));
        }

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken)
        {
            File.SetLastWriteTimeUtc(Local(path), lastWriteTime!.Value);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Files_of_other_places_are_cleaned_through_a_copy_and_undone()
    {
        var far = Path.Combine(_dir.Root, "far");
        Directory.CreateDirectory(far);
        var original = Package(("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\" xmlns:dc=\"d\"><dc:creator>Jane Doe</dc:creator></cp:coreProperties>"));
        File.WriteAllBytes(Path.Combine(far, "plan.docx"), original);
        File.WriteAllBytes(Path.Combine(far, "clean.docx"), Package(("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"c\"/>")));
        var time = new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(far, "plan.docx"), time);
        var place = new FarPlace(far);
        var registry = new ProviderRegistry([place]);
        var plan = VfsPath.Create("far", "host", "/plan.docx");
        var clean = VfsPath.Create("far", "host", "/clean.docx");

        var job = new RemotePersonalDataJob(registry, [plan, clean], PersonalDataScope.Everything);
        await job.RunAsync();

        Assert.Equal([plan], job.Cleaned.Select(c => c.Path));
        Assert.Equal([clean], job.Unchanged);
        Assert.Equal(1, place.Writes);
        Assert.DoesNotContain("Jane", string.Concat(Parts(File.ReadAllBytes(Path.Combine(far, "plan.docx"))).Values), StringComparison.Ordinal);
        Assert.Equal(time, File.GetLastWriteTimeUtc(Path.Combine(far, "plan.docx")));

        await job.UndoEdits().RunAsync();
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(far, "plan.docx")));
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

        Assert.Equal([photo, docx], job.Cleaned.Order(StringComparer.Ordinal));
        Assert.Equal([clean], job.Unchanged);
        Assert.Equal(locked, Assert.Single(job.NotCleaned).Path);
        Assert.Equal([photo, docx], trash.Moved.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Jane", string.Concat(Parts(File.ReadAllBytes(docx)).Values), StringComparison.Ordinal);
        Assert.Equal(time, File.GetLastWriteTimeUtc(docx));
        Assert.Equal([9, 9], File.ReadAllBytes(photo));
        Assert.Equal(4, Directory.GetFiles(_dir.Root).Length); // no temp file left behind
        Assert.Equal([photo, docx], ((NextCommander.Core.Operations.IFileMakingJob)job).Made.Order(StringComparer.Ordinal));
    }

    /// <summary>A fake exiftool / qpdf: the calls made, and what each writes.</summary>
    private sealed class FakeTools
    {
        public List<(string Program, IReadOnlyList<string> Arguments)> Calls { get; } = [];

        public Func<string, IReadOnlyList<string>, int> Answer { get; set; } = (_, _) => 0;

        public Task<(int ExitCode, string Output)> RunAsync(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Calls.Add((program, arguments));
            return Task.FromResult((Answer(program, arguments), "done"));
        }
    }

    [Fact]
    public async Task Heic_and_raw_photos_go_through_exiftool()
    {
        var heic = Path.Combine(_dir.Root, "photo.heic");
        var raw = Path.Combine(_dir.Root, "photo.NEF");
        var same = Path.Combine(_dir.Root, "same.heic");
        File.WriteAllBytes(heic, [1, 2, 3]);
        File.WriteAllBytes(raw, [4, 5, 6]);
        File.WriteAllBytes(same, [7]);
        var tools = new FakeTools();
        tools.Answer = (_, args) =>
        {
            // exiftool -o target source: the target written, "cleaned" unless the photo had nothing
            var target = args[^2];
            var source = args[^1];
            var bytes = File.ReadAllBytes(source);
            File.WriteAllBytes(target, source.EndsWith("same.heic", StringComparison.Ordinal) ? bytes : [.. bytes, 0]);
            return 0;
        };
        var trash = new FolderTrash(Path.Combine(_dir.Root, "trash"));
        var job = new PersonalDataJob([heic, raw, same], PersonalDataScope.Everything, trash) { ExifTool = "exiftool", Run = tools.RunAsync };
        await job.RunAsync();

        Assert.Equal([heic, raw], job.Cleaned.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal([same], job.Unchanged);
        Assert.Equal([1, 2, 3, 0], File.ReadAllBytes(heic));
        var heicArgs = tools.Calls.Single(c => c.Arguments[^1] == heic).Arguments;
        Assert.Contains("-all=", heicArgs); // everything but the orientation and the color profile
        Assert.Contains("-Orientation", heicArgs);
        var rawArgs = tools.Calls.Single(c => c.Arguments[^1] == raw).Arguments;
        Assert.DoesNotContain("-all=", rawArgs); // a RAW file keeps its camera data
        Assert.Contains("-SerialNumber=", rawArgs);
        Assert.Contains("-gps:all=", rawArgs);
        Assert.Equal(5, Directory.GetFiles(_dir.Root).Length + Directory.GetFiles(Path.Combine(_dir.Root, "trash")).Length);

        // the place only
        var location = PersonalDataTools.ExifToolArguments(heic, "out.heic", PersonalDataScope.Location);
        Assert.Contains("-gps:all=", location);
        Assert.DoesNotContain("-all=", location);
    }

    [Fact]
    public async Task Without_exiftool_such_photos_are_left_with_a_note()
    {
        var heic = Path.Combine(_dir.Root, "photo.heic");
        File.WriteAllBytes(heic, [1, 2, 3]);
        var job = new PersonalDataJob([heic], PersonalDataScope.Location, new FolderTrash(Path.Combine(_dir.Root, "trash")));
        await job.RunAsync();
        Assert.Contains("exiftool", Assert.Single(job.NotCleaned).Reason, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(heic));
    }

    /// <summary>A PDF 1.5 whose Info dictionary sits in a compressed object stream (out of the in-place cleaner's reach).</summary>
    private static byte[] PdfWithCompressedInfo()
    {
        var body = new System.Text.StringBuilder("%PDF-1.5\n");
        var offsets = new long[7];
        void Obj(int number, string text)
        {
            offsets[number] = Encoding.Latin1.GetByteCount(body.ToString());
            body.Append(number).Append(" 0 obj\n").Append(text).Append("\nendobj\n");
        }
        Obj(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Obj(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Obj(3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] >>");
        var inside = "<< /Title (Plan) /Author (Jane Doe) /Creator (Writer) >>";
        var header = "6 0 ";
        var packed = Deflate(Encoding.Latin1.GetBytes(header + inside));
        offsets[4] = Encoding.Latin1.GetByteCount(body.ToString());
        body.Append("4 0 obj\n<< /Type /ObjStm /N 1 /First ").Append(header.Length).Append(" /Filter /FlateDecode /Length ").Append(packed.Length).Append(" >>\nstream\n");
        var head = Encoding.Latin1.GetBytes(body.ToString());
        var afterStream = "\nendstream\nendobj\n";
        var xrefAt = head.Length + packed.Length + afterStream.Length;
        // the cross-reference stream: 0 free, 1-4 plain, 5 itself, 6 in object stream 4
        var rows = new List<byte>();
        void Row(int type, long field2, int field3)
        {
            rows.Add((byte)type);
            rows.AddRange([(byte)(field2 >> 24), (byte)(field2 >> 16), (byte)(field2 >> 8), (byte)field2]);
            rows.AddRange([(byte)(field3 >> 8), (byte)field3]);
        }
        Row(0, 0, 0xFFFF);
        for (var i = 1; i <= 4; i++)
        {
            Row(1, offsets[i], 0);
        }
        Row(1, xrefAt, 0);
        Row(2, 4, 0);
        var xref = Deflate([.. rows]);
        var tail = Encoding.Latin1.GetBytes(afterStream + "5 0 obj\n<< /Type /XRef /Size 7 /W [1 4 2] /Root 1 0 R /Info 6 0 R /Filter /FlateDecode /Length "
            + xref.Length + " >>\nstream\n");
        var end = Encoding.Latin1.GetBytes("\nendstream\nendobj\nstartxref\n" + xrefAt + "\n%%EOF\n");
        return [.. head, .. packed, .. tail, .. xref, .. end];
    }

    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            z.Write(data);
        }
        return output.ToArray();
    }

    [Fact]
    public async Task A_pdf_with_its_data_in_a_compressed_part_is_unpacked_by_qpdf()
    {
        if (!PdfDocument.IsAvailable)
        {
            return;
        }
        var pdf = Path.Combine(_dir.Root, "plan.pdf");
        File.WriteAllBytes(pdf, PdfWithCompressedInfo());
        using (var check = PdfDocument.Open(File.ReadAllBytes(pdf)))
        {
            Assert.Equal("Jane Doe", check.MetaText("Author")); // PDFium reads it
        }

        // without qpdf: refused, as before
        var refused = new PersonalDataJob([pdf], PersonalDataScope.Everything, new FolderTrash(Path.Combine(_dir.Root, "trash")));
        await refused.RunAsync();
        Assert.Contains("qpdf", Assert.Single(refused.NotCleaned).Reason, StringComparison.Ordinal);

        // a fake qpdf: unpacking gives the same PDF written plainly, packing copies
        var tools = new FakeTools
        {
            Answer = (_, args) =>
            {
                var (source, target) = (args[^2], args[^1]);
                File.WriteAllBytes(target, args.Contains("--stream-data=uncompress")
                    ? PdfWithInfo("/Author (Jane Doe) /Creator (Writer)")
                    : File.ReadAllBytes(source));
                return 0;
            },
        };
        var job = new PersonalDataJob([pdf], PersonalDataScope.Everything, new FolderTrash(Path.Combine(_dir.Root, "trash")))
        {
            Qpdf = "qpdf",
            Run = tools.RunAsync,
        };
        await job.RunAsync();
        Assert.Equal([pdf], job.Cleaned);
        Assert.Equal(2, tools.Calls.Count);
        using var document = PdfDocument.Open(File.ReadAllBytes(pdf));
        Assert.Null(document.MetaText("Author"));
        Assert.Equal("Plan", document.MetaText("Title"));
        Assert.Single(Directory.GetFiles(_dir.Root)); // no work file left behind
    }
}
