using System.Globalization;
using NextCommander.Columns;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Tests.Shared;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>The music tag editor's core: writing tags into songs, the job (local, a server, an archive), undo, the helpers.</summary>
public sealed class MusicTagTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly LocalFileSystemProvider _local = new();

    public void Dispose() => _tmp.Dispose();

    private string Song(string name, byte[] data)
    {
        var path = Path.Combine(_tmp.Root, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static MusicTagChange Change(params (MusicTagField Field, string Text)[] fields)
    {
        var change = new MusicTagChange();
        foreach (var (field, text) in fields)
        {
            change = change.With(field, text);
        }
        return change;
    }

    [Theory]
    [InlineData("a.mp3")]
    [InlineData("a.flac")]
    [InlineData("a.wav")]
    [InlineData("a.aiff")]
    [InlineData("a.ogg")]
    [InlineData("a.opus")]
    [InlineData("a.m4a")]
    [InlineData("a.wv")]
    [InlineData("a.ape")]
    [InlineData("a.wma")]
    public void Every_field_and_the_cover_are_written_and_read_back(string name)
    {
        var data = Path.GetExtension(name) switch
        {
            ".mp3" => TestSongs.Mp3(),
            ".flac" => TestSongs.Flac(),
            ".aiff" => TestSongs.Aiff(),
            ".ogg" => TestSongs.OggVorbis(),
            ".opus" => TestSongs.Opus(),
            ".m4a" => TestSongs.M4a(),
            ".wv" => TestSongs.WavPack(),
            ".ape" => TestSongs.MonkeysAudio(),
            ".wma" => TestSongs.Wma(),
            _ => TestSongs.Wav(),
        };
        if (data is null)
        {
            return; // no afconvert here (macOS only)
        }
        var path = Song(name, data);
        var cover = MusicPicture.Cover(TestSongs.Png(), "cover.png");
        var before = MusicTagWriter.Write(path, Change(
            (MusicTagField.Title, "Bohemian Rhapsody"), (MusicTagField.Artist, "Queen"), (MusicTagField.Album, "A Night at the Opera"),
            (MusicTagField.AlbumArtist, "Queen"), (MusicTagField.Year, "1975"), (MusicTagField.Track, "11"), (MusicTagField.TrackCount, "12"),
            (MusicTagField.Disc, "1"), (MusicTagField.Genre, "Rock"), (MusicTagField.Comment, "remastered")).WithPictures([cover]));
        Assert.Equal(string.Empty, before.Title);
        Assert.Empty(before.Pictures);

        var tags = MusicTagWriter.Read(path);
        Assert.Equal("Bohemian Rhapsody", tags.Title);
        Assert.Equal("Queen", tags.Artist);
        Assert.Equal("A Night at the Opera", tags.Album);
        Assert.Equal("Queen", tags.AlbumArtist);
        Assert.Equal(1975u, tags.Year);
        Assert.Equal(11u, tags.Track);
        Assert.Equal(12u, tags.TrackCount);
        Assert.Equal(1u, tags.Disc);
        Assert.Equal("Rock", tags.Genre);
        Assert.Equal("remastered", tags.Comment);
        Assert.NotNull(tags.Cover);
        Assert.Equal(TestSongs.Png(), tags.Cover.Data);
        Assert.Equal("image/png", tags.Cover.MimeType);
    }

    [Fact]
    public void Fields_left_out_stay_and_empty_ones_are_cleared()
    {
        var path = Song("b.mp3", TestSongs.Mp3("Innuendo", "Queen", "Innuendo", "1"));
        MusicTagWriter.Write(path, Change((MusicTagField.Album, string.Empty), (MusicTagField.Year, "1991")));
        var tags = MusicTagWriter.Read(path);
        Assert.Equal("Innuendo", tags.Title);
        Assert.Equal("Queen", tags.Artist);
        Assert.Equal(string.Empty, tags.Album);
        Assert.Equal(1991u, tags.Year);
        Assert.Equal(1u, tags.Track);
    }

    [Fact]
    public void An_undo_writes_back_the_exact_artists_also_one_holding_a_semicolon()
    {
        var path = Song("s.flac", TestSongs.Flac(("TITLE", "Song")));
        using (var file = TagLib.File.Create(path))
        {
            file.Tag.Performers = ["Earth; Wind", "Fire"];
            file.Save();
        }
        var before = MusicTagWriter.Write(path, Change((MusicTagField.Artist, "Someone else")));
        Assert.Equal("Someone else", MusicTagWriter.Read(path).Artist);

        MusicTagWriter.Write(path, Change((MusicTagField.Artist, "x")).Restoring(before));
        using var again = TagLib.File.Create(path);
        Assert.Equal(["Earth; Wind", "Fire"], again.Tag.Performers);
    }

    [Fact]
    public void A_number_field_with_letters_is_refused()
    {
        var change = Change((MusicTagField.Year, "nineteen"));
        Assert.NotNull(change.Problem());
        Assert.Throws<ArgumentException>(() => MusicTagWriter.Write(Song("c.mp3", TestSongs.Mp3()), change));
    }

    [Fact]
    public async Task The_job_writes_local_songs_and_its_undo_puts_the_old_tags_back()
    {
        var path = Song("d.mp3", TestSongs.Mp3("Old title", "Old artist", "Old album", "4"));
        var cover = MusicPicture.Cover(TestSongs.Png(), "front.png");
        MusicTagWriter.Write(path, new MusicTagChange().WithPictures([cover]));
        var registry = new ProviderRegistry([_local]);
        var job = new MusicTagJob(registry, [new MusicTagEdit(VfsPath.Local(path),
            Change((MusicTagField.Title, "New title"), (MusicTagField.Track, "7")).WithPictures([]))]);
        await job.RunAsync();
        Assert.Equal(JobState.Completed, job.State);
        var tags = MusicTagWriter.Read(path);
        Assert.Equal("New title", tags.Title);
        Assert.Equal(7u, tags.Track);
        Assert.Null(tags.Cover);
        Assert.Single(job.Done);

        var undo = new MusicTagJob(registry, job.UndoEdits());
        await undo.RunAsync();
        Assert.Equal(JobState.Completed, undo.State);
        tags = MusicTagWriter.Read(path);
        Assert.Equal("Old title", tags.Title);
        Assert.Equal("Old artist", tags.Artist);
        Assert.Equal(4u, tags.Track);
        Assert.Equal(TestSongs.Png(), tags.Cover?.Data);
    }

    [Fact]
    public async Task A_song_of_a_server_goes_through_a_temp_file_and_back()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_tmp.Root, "server")).FullName;
        File.WriteAllBytes(Path.Combine(folder, "e.flac"), TestSongs.Flac(("TITLE", "Before")));
        var server = new FolderServer(folder);
        var registry = new ProviderRegistry([_local, server]);
        var remote = VfsPath.Create("srv", "host", "/e.flac");
        Assert.Equal("Before", (await MusicTagWriter.ReadAsync(remote, registry, CancellationToken.None))?.Title);

        var job = new MusicTagJob(registry, [new MusicTagEdit(remote, Change((MusicTagField.Title, "After")))]);
        await job.RunAsync();
        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(1, server.Writes);
        Assert.Equal("After", MusicTagWriter.Read(Path.Combine(folder, "e.flac")).Title);
    }

    [Fact]
    public async Task A_song_in_an_archive_is_refused()
    {
        var registry = new ProviderRegistry([_local]);
        var inside = VfsPath.Create(VfsPath.ArchiveScheme, VfsPath.Local(Path.Combine(_tmp.Root, "x.zip")).ToString(), "/a.mp3");
        Assert.NotNull(MusicTagJob.ReasonFor(registry, inside));
        var job = new MusicTagJob(registry, [new MusicTagEdit(inside, Change((MusicTagField.Title, "x")))]);
        await job.RunAsync();
        Assert.Equal(JobState.CompletedWithErrors, job.State);
        Assert.Contains("archive", job.Errors[0].Message, StringComparison.Ordinal);
        Assert.Empty(job.Done);
    }

    [Fact]
    public void A_file_name_fills_the_fields_through_a_pattern()
    {
        var pattern = MusicTagHelpers.PatternRegex("[Track] - [Artist] - [Title]");
        Assert.NotNull(pattern);
        var fields = MusicTagHelpers.FromFileName(pattern, "03 - The_Beatles - Let It Be.mp3");
        Assert.NotNull(fields);
        Assert.Equal("3", fields[MusicTagField.Track]);
        Assert.Equal("The Beatles", fields[MusicTagField.Artist]);
        Assert.Equal("Let It Be", fields[MusicTagField.Title]);
        Assert.Null(MusicTagHelpers.FromFileName(pattern, "no pattern here.mp3"));

        var withYear = MusicTagHelpers.PatternRegex("[Artist] ([Year]) [Title]")!;
        var more = MusicTagHelpers.FromFileName(withYear, "Queen (1975) Love of My Life.flac")!;
        Assert.Equal("1975", more[MusicTagField.Year]);
        Assert.Equal("Love of My Life", more[MusicTagField.Title]);

        Assert.Null(MusicTagHelpers.PatternRegex("[Track] - [Nope]"));
        Assert.Null(MusicTagHelpers.PatternRegex("no placeholders"));
    }

    [Fact]
    public void Title_case_keeps_capitals_inside_words()
    {
        var english = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("Let It Be", MusicTagHelpers.TitleCase("let it be", english));
        Assert.Equal("Highway To Hell By AC/DC", MusicTagHelpers.TitleCase("highway to hell by AC/DC", english));
        Assert.Equal("Paul McCartney", MusicTagHelpers.TitleCase("paul McCartney", english));
        Assert.Equal("Don't Stop Me Now", MusicTagHelpers.TitleCase("DON'T STOP ME NOW", english));
    }

    [Theory]
    [InlineData(1254)]
    [InlineData(65001)]
    public void Turkish_texts_written_in_a_code_page_or_utf8_but_marked_latin1_are_read_right(int codePage)
    {
        // user's report, 20 December 2026: the tags came as "Ýstanbul" / "Ä°stanbul"
        Core.Text.EncodingDetector.EnsureCodePages();
        var encoding = System.Text.Encoding.GetEncoding(codePage);
        var path = Song("a.mp3", TestSongs.Mp3("Şarkı İstanbul'da", "Barış Manço", "Değmesin Yağlı Boya", "3", encoding));
        var tags = MusicTagWriter.Read(path);
        Assert.Equal("Şarkı İstanbul'da", tags.Title);
        Assert.Equal("Barış Manço", tags.Artist);
        Assert.Equal("Değmesin Yağlı Boya", tags.Album);

        // a save writes the repaired frames as Unicode, the changed one too
        MusicTagWriter.Write(path, Change((MusicTagField.Track, "4")));
        var again = MusicTagWriter.Read(path);
        Assert.Equal("Barış Manço", again.Artist);
        Assert.Equal(4u, again.Track);
        Assert.Equal("Barış Manço", MediaTags.Read(new MemoryStream(File.ReadAllBytes(path)), "a.mp3")!.Artist);
    }

    [Fact]
    public void Real_latin1_texts_stay()
    {
        var path = Song("a.mp3", TestSongs.Mp3("Café Société", "Motörhead"));
        var tags = MusicTagWriter.Read(path);
        Assert.Equal("Café Société", tags.Title);
        Assert.Equal("Motörhead", tags.Artist);
    }

    [Fact]
    public void An_id3v1_tag_in_the_turkish_code_page_is_read_right()
    {
        Core.Text.EncodingDetector.EnsureCodePages();
        static byte[] Field(string text, int length)
        {
            var bytes = new byte[length];
            System.Text.Encoding.GetEncoding(1254).GetBytes(text).CopyTo(bytes, 0);
            return bytes;
        }
        byte[] v1 = [.. "TAG"u8.ToArray(), .. Field("Gülpembe", 30), .. Field("Barış Manço", 30), .. Field("Sarı Çizmeli", 30), .. "1985"u8.ToArray(), .. new byte[30], 255];
        var path = Song("b.mp3", [.. TestSongs.Mp3(), .. v1]);
        var tags = MusicTagWriter.Read(path);
        Assert.Equal("Gülpembe", tags.Title);
        Assert.Equal("Barış Manço", tags.Artist);
        Assert.Equal("Sarı Çizmeli", tags.Album);
    }

    [Fact]
    public void Only_the_kinds_tagLib_writes_are_offered()
    {
        Assert.True(MusicTagWriter.CanWrite("x.MP3"));
        Assert.True(MusicTagWriter.CanWrite("x.opus"));
        Assert.False(MusicTagWriter.CanWrite("x.txt"));
        Assert.False(MusicTagWriter.CanWrite("x.mp4"));
    }

    /// <summary>A "server" over a local folder (scheme srv), counting its uploads.</summary>
    private sealed class FolderServer(string folder) : IFileSystemProvider
    {
        public int Writes { get; private set; }

        public string Scheme => "srv";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read | ProviderCapabilities.Write;

        private string Local(VfsPath path) => Path.Combine(folder, path.Path.TrimStart('/'));

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(File.ReadAllBytes(Local(path)), writable: false)); // seekable, like a spooled copy

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken)
        {
            Writes++;
            return Task.FromResult<Stream>(File.Create(Local(path)));
        }

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
