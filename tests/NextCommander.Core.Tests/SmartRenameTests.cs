using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using NextCommander.Columns;
using NextCommander.Core.Documents;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using NextCommander.Tests.Shared;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>The smart presets of the multi-rename tool: the field placeholders, same names numbered, the readers of tags and titles.</summary>
public sealed class SmartRenameTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly LocalFileSystemProvider _local = new();
    private readonly ProviderRegistry _registry;

    public SmartRenameTests() => _registry = new ProviderRegistry([_local]);

    public void Dispose() => _tmp.Dispose();

    private static VfsEntry E(string name, DateTime? time = null) => new()
    {
        Name = name,
        Path = VfsPath.Create("mem", "", "/x/Files/" + name),
        Size = 10,
        LastWriteTime = time ?? new DateTime(2024, 3, 9, 14, 5, 7),
    };

    private async Task<VfsEntry> Write(string name, byte[] data)
    {
        File.WriteAllBytes(Path.Combine(_tmp.Root, name), data);
        return (await _local.GetEntryAsync(_tmp.VPath(name), CancellationToken.None))!;
    }

    // ---------------------------------------------------------------- the placeholders and the plan

    [Fact]
    public void Field_placeholders_fill_names_and_missing_values_are_marked()
    {
        var tags = new Dictionary<string, (string? Artist, string? Title, string? Track)>
        {
            ["a.mp3"] = ("AC/DC", "Back: In Black", "6/10"),
            ["b.mp3"] = ("Queen", null, "1"),
        };
        var options = SmartRenamePresets.All.Single(p => p.Id == "musictrack").Create();
        options.FieldValue = (entry, field) => tags.TryGetValue(entry.Name, out var t)
            ? field switch { RenameField.Artist => t.Artist, RenameField.Title => t.Title, RenameField.Track => t.Track, _ => null }
            : null;
        var plan = MultiRename.Plan([E("a.mp3"), E("b.mp3"), E("notes.txt")], options);

        // the folder separator and the colon of a tag never make a folder or a bad name
        Assert.Equal("06 AC DC - Back - In Black.mp3", plan[0].NewName);
        Assert.Equal(RenameIssue.None, plan[0].Issue);
        Assert.Equal(RenameIssue.NoValue, plan[1].Issue); // no title: not renamed
        Assert.Equal(RenameIssue.NoValue, plan[2].Issue); // not a song
        Assert.Equal(["Artist", "Title", "Track"], MultiRename.FieldsUsed(options).Select(f => f.ToString()));

        // the old placeholders keep working beside the new ones: [A] is still the whole name, [E1-2] a part of the extension
        options.NameMask = "[A]-[E1-2]-[Track]";
        Assert.Equal("a.mp3-mp-6.mp3", MultiRename.NewName(E("a.mp3"), options));
    }

    [Fact]
    public void Exif_date_uses_the_date_taken_else_the_last_change()
    {
        var taken = new DateTime(2026, 12, 20, 14, 30, 5);
        var options = SmartRenamePresets.All.Single(p => p.Id == "photodate").Create();
        options.TakenDate = e => e.Name == "a.jpg" ? taken : null;
        Assert.Equal("2026-12-20 14.30.05.jpg", MultiRename.NewName(E("a.jpg"), options));
        Assert.Equal("2024-03-09 14.05.07.jpg", MultiRename.NewName(E("b.jpg"), options));
        options.NameMask = "[ExifDate:yyyy/MM/dd]"; // a separator in the format does not make folders
        Assert.Equal("2026 12 20.jpg", MultiRename.NewName(E("a.jpg"), options));
    }

    [Fact]
    public void Same_names_get_a_number_or_a_counter_per_name()
    {
        var day1 = new DateTime(2026, 12, 20, 10, 0, 0);
        var day2 = new DateTime(2026, 12, 21, 9, 0, 0);
        var entries = new[] { E("1.jpg", day1), E("2.jpg", day1), E("3.jpg", day2), E("4.jpg", day1) };

        var number = SmartRenamePresets.All.Single(p => p.Id == "photodate").Create();
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MultiRename.Key(entries[0], "2026-12-21 09.00.00.jpg") };
        var plan = MultiRename.Plan(entries, number, existing);
        Assert.Equal(["2026-12-20 10.00.00.jpg", "2026-12-20 10.00.00 (2).jpg", "2026-12-21 09.00.00 (2).jpg", "2026-12-20 10.00.00 (3).jpg"],
            plan.Select(p => p.NewName));
        Assert.All(plan, p => Assert.Equal(RenameIssue.None, p.Issue));

        var counter = SmartRenamePresets.All.Single(p => p.Id == "photoday").Create();
        plan = MultiRename.Plan(entries, counter);
        Assert.Equal(["2026-12-20_001.jpg", "2026-12-20_002.jpg", "2026-12-21_001.jpg", "2026-12-20_003.jpg"], plan.Select(p => p.NewName));

        // without numbering the rows are marked as before
        counter.Duplicates = RenameDuplicates.Mark;
        Assert.Equal(RenameIssue.Duplicate, MultiRename.Plan(entries, counter)[0].Issue);
    }

    [Fact]
    public void Clean_up_presets_tidy_spaces_and_set_the_case()
    {
        var tidy = SmartRenamePresets.All.Single(p => p.Id == "tidytitle").Create();
        Assert.Equal("My Holiday Photo.jpg", MultiRename.NewName(E("  my_holiday..PHOTO  .JPG"), tidy));
        var lower = SmartRenamePresets.All.Single(p => p.Id == "tidylower").Create();
        Assert.Equal("a b c.txt", MultiRename.NewName(E("A__B . C.txt"), lower));
        Assert.Equal("Report final v2.pdf", MultiRename.NewName(E("Report_final.v2.pdf"), SmartRenamePresets.All.Single(p => p.Id == "tidy").Create()));
    }

    [Fact]
    public void Values_are_cleaned_for_names()
    {
        Assert.Equal("Part 1 - The \u00E7ok uzun", MultiRename.CleanValue("Part 1: The\t\u00E7ok   uzun.."));
        Assert.Equal(string.Empty, MultiRename.CleanValue(" ... "));
        var cut = MultiRename.CleanValue(string.Join(' ', Enumerable.Repeat("word", 30)), 60);
        Assert.True(cut.Length <= 60);
        Assert.EndsWith("word", cut, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------- the readers

    [Fact]
    public async Task Date_taken_is_read_from_a_jpeg()
    {
        var entry = await Write("p.jpg", Jpeg(new DateTime(2025, 7, 1, 8, 9, 10)));
        Assert.Equal(new DateTime(2025, 7, 1, 8, 9, 10), await PhotoDates.ReadAsync(entry, _registry, CancellationToken.None));
    }

    [Fact]
    public async Task Song_tags_are_read_from_id3_and_vorbis_comments()
    {
        var mp3 = await MediaTags.ReadAsync(await Write("s.mp3", Mp3("Innuendo", "Queen", "Innuendo (Album)", "3/12")), _registry, CancellationToken.None);
        Assert.Equal(new AudioTags("Queen", "Innuendo", "Innuendo (Album)", 3), mp3);

        var flac = await MediaTags.ReadAsync(await Write("s.flac", Flac(("TITLE", "Hey Jude"), ("ARTIST", "The Beatles"), ("ALBUM", "1"), ("TRACKNUMBER", "21"))),
            _registry, CancellationToken.None);
        Assert.Equal(new AudioTags("The Beatles", "Hey Jude", "1", 21), flac);

        Assert.Null(await MediaTags.ReadAsync(await Write("n.txt", "x"u8.ToArray()), _registry, CancellationToken.None));
        Assert.Null((await MediaTags.ReadAsync(await Write("broken.mp3", "not a song"u8.ToArray()), _registry, CancellationToken.None))?.Title);
    }

    [Fact]
    public async Task Document_titles_come_from_properties_else_the_first_heading_or_line()
    {
        Assert.Equal("Annual Report - 2026", await Title("a.docx", Docx("Annual Report: 2026", "Body text")));
        Assert.Equal("First paragraph", await Title("b.docx", Docx(null, "First paragraph")));
        Assert.Equal("Planning notes", await Title("c.odt", Odt("Planning notes")));
        Assert.Equal("Notes - week 51", await Title("d.md", Encoding.UTF8.GetBytes("\n\nsome intro\n# Notes: week 51\n")));
        Assert.Equal("Shopping list", await Title("e.txt", Encoding.UTF8.GetBytes("\uFEFF\n   \nShopping list\nmilk\n")));
        Assert.Null(await Title("f.txt", Encoding.UTF8.GetBytes("\n \n")));
        Assert.Null(await Title("g.bin", [1, 2, 3]));
        if (PdfDocument.IsAvailable)
        {
            Assert.Equal("Quarterly figures", await Title("h.pdf", TestDocuments.Pdf(1, title: "Quarterly figures")));
            Assert.Equal("Hello there", await Title("i.pdf", TestDocuments.Pdf(1, text: _ => "Hello there")));
        }
        Assert.Equal("A & B", DocumentTitle.XmpTitle(Encoding.UTF8.GetBytes(
            "<x:xmpmeta><dc:title><rdf:Alt><rdf:li xml:lang=\"x-default\">A &amp; B</rdf:li></rdf:Alt></dc:title></x:xmpmeta>")));
    }

    private async Task<string?> Title(string name, byte[] data) => await DocumentTitle.ReadAsync(await Write(name, data), _registry, CancellationToken.None);

    // ---------------------------------------------------------------- files made for the tests

    /// <summary>A JPEG of only its markers: SOI, an EXIF APP1 with DateTimeOriginal, EOI.</summary>
    private static byte[] Jpeg(DateTime taken)
    {
        var tiff = new byte[64];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 1); // IFD0: one entry, the Exif IFD
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(10), 0x8769);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(14), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(18), 26);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(26), 1); // Exif IFD: DateTimeOriginal
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(28), 0x9003);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(30), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(32), 20);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(36), 44);
        Encoding.ASCII.GetBytes(taken.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture)).CopyTo(tiff, 44);
        var app1 = new byte[2 + 2 + 6 + tiff.Length];
        app1[0] = 0xFF;
        app1[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(app1.AsSpan(2), (ushort)(app1.Length - 2));
        "Exif\0\0"u8.CopyTo(app1.AsSpan(4));
        tiff.CopyTo(app1, 10);
        return [0xFF, 0xD8, .. app1, 0xFF, 0xD9];
    }

    /// <summary>An MP3 of an ID3v2.3 tag (TIT2, TPE1, TALB, TRCK) and a few silent MPEG frames.</summary>
    private static byte[] Mp3(string title, string artist, string album, string track)
    {
        static byte[] Frame(string id, string text)
        {
            var body = new byte[] { 0 }.Concat(Encoding.Latin1.GetBytes(text)).ToArray(); // ISO-8859-1
            var frame = new byte[10 + body.Length];
            Encoding.ASCII.GetBytes(id).CopyTo(frame, 0);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(4), body.Length);
            body.CopyTo(frame, 10);
            return frame;
        }
        byte[] frames = [.. Frame("TIT2", title), .. Frame("TPE1", artist), .. Frame("TALB", album), .. Frame("TRCK", track)];
        var size = frames.Length;
        byte[] header = [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F)];
        // MPEG-1 Layer III, 128 kbps, 44.1 kHz: 417 bytes a frame
        var audio = new List<byte>();
        for (var i = 0; i < 4; i++)
        {
            audio.AddRange([0xFF, 0xFB, 0x90, 0x00]);
            audio.AddRange(new byte[413]);
        }
        return [.. header, .. frames, .. audio];
    }

    /// <summary>A FLAC of its STREAMINFO and a Vorbis comment block (no audio frames).</summary>
    private static byte[] Flac(params (string Key, string Value)[] comments)
    {
        var info = new byte[34];
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(0), 4096);
        BinaryPrimitives.WriteUInt16BigEndian(info.AsSpan(2), 4096);
        // 44100 Hz, 2 channels, 16 bits: 20 bits rate, 3 bits channels - 1, 5 bits bits - 1
        info[10] = 0x0A;
        info[11] = 0xC4;
        info[12] = 0x42;
        info[13] = 0xF0;
        var vendor = "test"u8.ToArray();
        var comment = new List<byte>();
        comment.AddRange(BitConverter.GetBytes(vendor.Length));
        comment.AddRange(vendor);
        comment.AddRange(BitConverter.GetBytes(comments.Length));
        foreach (var (key, value) in comments)
        {
            var text = Encoding.UTF8.GetBytes(key + "=" + value);
            comment.AddRange(BitConverter.GetBytes(text.Length));
            comment.AddRange(text);
        }
        static byte[] Block(int type, bool last, byte[] data) =>
            [(byte)(type | (last ? 0x80 : 0)), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length, .. data];
        return [.. "fLaC"u8.ToArray(), .. Block(0, false, info), .. Block(4, true, [.. comment]), 0xFF, 0xF8, 0, 0];
    }

    private static byte[] Zip(params (string Name, string Text)[] parts)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in parts)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }
        }
        return memory.ToArray();
    }

    private static byte[] Docx(string? title, string body)
    {
        var document = "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
            + $"<w:p><w:r><w:t>{body}</w:t></w:r></w:p><w:p><w:r><w:t>Second</w:t></w:r></w:p></w:body></w:document>";
        var parts = new List<(string, string)> { ("word/document.xml", document) };
        if (title is not null)
        {
            parts.Add(("docProps/core.xml", "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" "
                + $"xmlns:dc=\"http://purl.org/dc/elements/1.1/\"><dc:title>{title}</dc:title></cp:coreProperties>"));
        }
        return Zip([.. parts]);
    }

    private static byte[] Odt(string title) => Zip(
        ("mimetype", "application/vnd.oasis.opendocument.text"),
        ("meta.xml", "<office:document-meta xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:dc=\"http://purl.org/dc/elements/1.1/\">"
            + $"<office:meta><dc:title>{title}</dc:title></office:meta></office:document-meta>"),
        ("content.xml", "<office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
            + "xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\"><office:body><office:text><text:p>Body</text:p></office:text></office:body></office:document-content>"));
}
