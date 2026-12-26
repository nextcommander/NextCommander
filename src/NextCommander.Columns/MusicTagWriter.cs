using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NextCommander.Core.Vfs;

namespace NextCommander.Columns;

/// <summary>A picture kept in a song's tags (the cover ...): its bytes, MIME type, TagLib# picture type and description.</summary>
public sealed record MusicPicture(byte[] Data, string MimeType, int Type, string Description)
{
    /// <summary>TagLib#'s front cover type.</summary>
    public const int FrontCover = (int)TagLib.PictureType.FrontCover;

    /// <summary>A front cover from a picture file's bytes (its type from the name's extension).</summary>
    public static MusicPicture Cover(byte[] data, string fileName) => new(data, MimeOf(fileName), FrontCover, string.Empty);

    /// <summary>The MIME type of a picture by its extension (JPEG when not known).</summary>
    public static string MimeOf(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".bmp" => "image/bmp",
        ".webp" => "image/webp",
        _ => "image/jpeg",
    };

    /// <summary>The extension a picture of this type is saved with ("jpg" ...).</summary>
    public string Extension => MimeType.ToLowerInvariant() switch
    {
        "image/png" => "png",
        "image/gif" => "gif",
        "image/bmp" => "bmp",
        "image/webp" => "webp",
        _ => "jpg",
    };
}

/// <summary>The tags of a song the music tag editor shows and changes (texts empty and numbers 0 when not set).</summary>
public sealed record MusicTagValues
{
    public string Title { get; init; } = string.Empty;

    public string Artist { get; init; } = string.Empty;

    public string Album { get; init; } = string.Empty;

    public string AlbumArtist { get; init; } = string.Empty;

    public uint Year { get; init; }

    public uint Track { get; init; }

    public uint TrackCount { get; init; }

    public uint Disc { get; init; }

    public string Genre { get; init; } = string.Empty;

    public string Comment { get; init; } = string.Empty;

    /// <summary>Every picture of the tags, in their order.</summary>
    public IReadOnlyList<MusicPicture> Pictures { get; init; } = [];

    /// <summary>
    /// The artists, album artists and genres as the tags hold them, one value each (the texts above join them with
    /// "; "), so an undo writes back exactly these, also a value that holds "; " itself.
    /// </summary>
    public IReadOnlyDictionary<MusicTagField, string[]> Lists { get; init; } = new Dictionary<MusicTagField, string[]>();

    /// <summary>The cover: the front cover, else the first picture (null: none).</summary>
    public MusicPicture? Cover => Pictures.FirstOrDefault(p => p.Type == MusicPicture.FrontCover) ?? (Pictures.Count > 0 ? Pictures[0] : null);

    /// <summary>A field's value as text ("" for a number that is not set).</summary>
    public string Text(MusicTagField field) => field switch
    {
        MusicTagField.Title => Title,
        MusicTagField.Artist => Artist,
        MusicTagField.Album => Album,
        MusicTagField.AlbumArtist => AlbumArtist,
        MusicTagField.Year => Number(Year),
        MusicTagField.Track => Number(Track),
        MusicTagField.TrackCount => Number(TrackCount),
        MusicTagField.Disc => Number(Disc),
        MusicTagField.Genre => Genre,
        MusicTagField.Comment => Comment,
        _ => string.Empty,
    };

    private static string Number(uint value) => value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The fields of the music tag editor (the cover is apart: <see cref="MusicTagChange.Pictures"/>).</summary>
public enum MusicTagField
{
    Title,
    Artist,
    Album,
    AlbumArtist,
    Year,
    Track,
    TrackCount,
    Disc,
    Genre,
    Comment,
}

/// <summary>
/// What to change in a song's tags: every field that is not null is written (an empty text or 0 clears it), the others
/// stay as they are; <see cref="Pictures"/> null keeps the pictures, empty removes them.
/// </summary>
public sealed class MusicTagChange
{
    private readonly Dictionary<MusicTagField, string> _fields = [];
    private readonly Dictionary<MusicTagField, string[]> _lists = [];

    /// <summary>The exact values of a list field an undo writes back (null: the field's text split at "; ").</summary>
    public string[]? ListOf(MusicTagField field) => _lists.GetValueOrDefault(field);

    /// <summary>The pictures to write instead of the ones there (null: unchanged; empty: removed).</summary>
    public IReadOnlyList<MusicPicture>? Pictures { get; init; }

    /// <summary>The fields set, with their texts (numbers as digits, "" clears).</summary>
    public IReadOnlyDictionary<MusicTagField, string> Fields => _fields;

    public bool IsEmpty => _fields.Count == 0 && Pictures is null;

    /// <summary>The same change with <paramref name="field"/> set to <paramref name="text"/>.</summary>
    public MusicTagChange With(MusicTagField field, string text)
    {
        var copy = new MusicTagChange(this);
        copy._fields[field] = text.Trim();
        copy._lists.Remove(field);
        return copy;
    }

    /// <summary>
    /// What writes the old values back: the fields and pictures this change wrote, taken from <paramref name="before"/>.
    /// </summary>
    public MusicTagChange Restoring(MusicTagValues before)
    {
        var back = new MusicTagChange { Pictures = Pictures is null ? null : before.Pictures };
        foreach (var field in _fields.Keys)
        {
            back._fields[field] = before.Text(field);
            if (before.Lists.TryGetValue(field, out var list))
            {
                back._lists[field] = list;
            }
        }
        return back;
    }

    /// <summary>The fields that are not numbers or are numbers the field takes (a problem's text, else null).</summary>
    public string? Problem()
    {
        foreach (var (field, text) in _fields)
        {
            if (IsNumber(field) && text.Length > 0 && !uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _))
            {
                return field == MusicTagField.Year ? "The year must be a number." : "Track, track count and disc must be numbers.";
            }
        }
        return null;
    }

    /// <summary>A field holding a number.</summary>
    public static bool IsNumber(MusicTagField field) => field is MusicTagField.Year or MusicTagField.Track or MusicTagField.TrackCount or MusicTagField.Disc;

    private MusicTagChange(MusicTagChange other)
    {
        _fields = new Dictionary<MusicTagField, string>(other._fields);
        _lists = new Dictionary<MusicTagField, string[]>(other._lists);
        Pictures = other.Pictures;
    }

    public MusicTagChange()
    {
    }

    /// <summary>The same change with other pictures (null: unchanged; empty: removed).</summary>
    public MusicTagChange WithPictures(IReadOnlyList<MusicPicture>? pictures) => new(this) { Pictures = pictures };
}

/// <summary>
/// Reads and writes the tags of songs through TagLib# (ID3v2 / ID3v1 of MP3, Vorbis comments of FLAC / Ogg / Opus,
/// MP4 atoms, RIFF INFO / ID3 of WAV, ID3 of AIFF, ASF of WMA, APE ...): the music tag editor (user's request,
/// 20 December 2026). Local files are written in place.
/// </summary>
public static class MusicTagWriter
{
    /// <summary>The kinds of songs whose tags TagLib# writes.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "flac", "ogg", "oga", "opus", "m4a", "m4b", "wav", "wma", "aiff", "aif", "ape", "wv",
    };

    /// <summary>The tags of this kind of file can be written.</summary>
    public static bool CanWrite(string name) => Extensions.Contains(Path.GetExtension(name).TrimStart('.'));

    /// <summary>The genres offered (any other can be typed).</summary>
    public static readonly IReadOnlyList<string> CommonGenres =
    [
        "Alternative", "Ambient", "Blues", "Children's", "Classical", "Country", "Dance", "Disco", "Electronic", "Folk",
        "Funk", "Gospel", "Hip-Hop", "House", "Indie", "Jazz", "Latin", "Metal", "New Age", "Pop", "Punk", "R&B", "Rap",
        "Reggae", "Rock", "Soul", "Soundtrack", "Spoken Word", "Techno", "World",
    ];

    /// <summary>The tags of a local song (an <see cref="IOException"/> when it cannot be read).</summary>
    public static MusicTagValues Read(string path)
    {
        return Guard(() =>
        {
            TagText.Install();
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            TagText.Repair(file);
            return ValuesOf(file.Tag);
        }, path);
    }

    /// <summary>The tags of a song in a seekable stream (<paramref name="name"/> tells its kind).</summary>
    public static MusicTagValues Read(Stream stream, string name)
    {
        return Guard(() =>
        {
            TagText.Install();
            using var file = TagLib.File.Create(new ReadOnlyAbstraction(name, stream), TagLib.ReadStyle.None);
            TagText.Repair(file);
            return ValuesOf(file.Tag);
        }, name);
    }

    /// <summary>Writes <paramref name="change"/> into a local song and returns its tags as they were before.</summary>
    public static MusicTagValues Write(string path, MusicTagChange change)
    {
        if (change.Problem() is { } problem)
        {
            throw new ArgumentException(problem, nameof(change));
        }
        return Guard(() =>
        {
            TagText.Install();
            using var file = TagLib.File.Create(path, TagLib.ReadStyle.None);
            TagText.Repair(file);
            var before = ValuesOf(file.Tag);
            if (change.IsEmpty)
            {
                return before;
            }
            EnsureTag(file);
            Apply(file.Tag, change);
            file.Save();
            return before;
        }, path);
    }

    /// <summary>The tags of an entry through its provider (null: not a song or not readable).</summary>
    public static async Task<MusicTagValues?> ReadAsync(VfsPath path, ProviderRegistry registry, CancellationToken cancellationToken)
    {
        try
        {
            if (path.IsLocal)
            {
                return await Task.Run(() => Read(path.Path), cancellationToken).ConfigureAwait(false);
            }
            await using var stream = await registry.Resolve(path).OpenReadAsync(path, cancellationToken).ConfigureAwait(false);
            if (stream.CanSeek)
            {
                return await Task.Run(() => Read(stream, path.Name), cancellationToken).ConfigureAwait(false);
            }
            await using var copy = await Core.Text.SpooledCopy.CopyAsync(stream, cancellationToken).ConfigureAwait(false);
            return await Task.Run(() => Read(copy, path.Name), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static T Guard<T>(Func<T> action, string name)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or NotImplementedException
            or IndexOutOfRangeException or OverflowException or NullReferenceException or InvalidOperationException)
        {
            throw new IOException($"{Path.GetFileName(name)}: {ex.Message}", ex);
        }
    }

    /// <summary>A file without tags gets the kind its format usually has, so the values have a place to go.</summary>
    private static void EnsureTag(TagLib.File file)
    {
        var kind = file switch
        {
            TagLib.Mpeg.AudioFile => TagLib.TagTypes.Id3v2,
            TagLib.Riff.File => TagLib.TagTypes.Id3v2,
            TagLib.Aiff.File => TagLib.TagTypes.Id3v2,
            TagLib.Flac.File => TagLib.TagTypes.Xiph,
            TagLib.Ogg.File => TagLib.TagTypes.Xiph,
            TagLib.Mpeg4.File => TagLib.TagTypes.Apple,
            TagLib.Asf.File => TagLib.TagTypes.Asf,
            TagLib.Ape.File or TagLib.WavPack.File => TagLib.TagTypes.Ape,
            _ => TagLib.TagTypes.None,
        };
        if (kind != TagLib.TagTypes.None)
        {
            file.GetTag(kind, true);
        }
    }

    private static MusicTagValues ValuesOf(TagLib.Tag tag) => new()
    {
        Title = tag.Title ?? string.Empty,
        Artist = tag.JoinedPerformers ?? string.Empty,
        Album = tag.Album ?? string.Empty,
        AlbumArtist = tag.JoinedAlbumArtists ?? string.Empty,
        Year = tag.Year,
        Track = tag.Track,
        TrackCount = tag.TrackCount,
        Disc = tag.Disc,
        Genre = tag.JoinedGenres ?? string.Empty,
        Comment = tag.Comment ?? string.Empty,
        Pictures = [.. (tag.Pictures ?? []).Where(p => p?.Data is not null).Select(p =>
            new MusicPicture(p.Data.Data, p.MimeType ?? "image/jpeg", (int)p.Type, p.Description ?? string.Empty))],
        Lists = new Dictionary<MusicTagField, string[]>
        {
            [MusicTagField.Artist] = [.. tag.Performers ?? []],
            [MusicTagField.AlbumArtist] = [.. tag.AlbumArtists ?? []],
            [MusicTagField.Genre] = [.. tag.Genres ?? []],
        },
    };

    private static void Apply(TagLib.Tag tag, MusicTagChange change)
    {
        foreach (var (field, text) in change.Fields)
        {
            var number = text.Length == 0 || !MusicTagChange.IsNumber(field) ? 0u : uint.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
            switch (field)
            {
                case MusicTagField.Title:
                    tag.Title = Nullable(text);
                    break;
                case MusicTagField.Artist:
                    tag.Performers = change.ListOf(field) ?? List(text);
                    break;
                case MusicTagField.Album:
                    tag.Album = Nullable(text);
                    break;
                case MusicTagField.AlbumArtist:
                    tag.AlbumArtists = change.ListOf(field) ?? List(text);
                    break;
                case MusicTagField.Year:
                    tag.Year = number;
                    break;
                case MusicTagField.Track:
                    tag.Track = number;
                    break;
                case MusicTagField.TrackCount:
                    tag.TrackCount = number;
                    break;
                case MusicTagField.Disc:
                    tag.Disc = number;
                    break;
                case MusicTagField.Genre:
                    tag.Genres = change.ListOf(field) ?? List(text);
                    break;
                case MusicTagField.Comment:
                    tag.Comment = Nullable(text);
                    break;
            }
        }
        if (change.Pictures is { } pictures)
        {
            tag.Pictures = [.. pictures.Select(p => (TagLib.IPicture)new TagLib.Picture(new TagLib.ByteVector(p.Data))
            {
                MimeType = p.MimeType, Type = (TagLib.PictureType)p.Type, Description = p.Description,
            })];
        }
    }

    private static string? Nullable(string text) => text.Length == 0 ? null : text;

    /// <summary>Several artists or genres are written as TagLib# joins them ("A; B").</summary>
    private static string[] List(string text) =>
        text.Length == 0 ? [] : [.. text.Split("; ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>A stream TagLib# reads (it stays open; the caller closes it).</summary>
    private sealed class ReadOnlyAbstraction(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;

        public Stream ReadStream => stream;

        public Stream WriteStream => throw new NotSupportedException();

        public void CloseStream(Stream stream)
        {
            // the caller's stream
        }
    }
}

/// <summary>The helpers of the music tag editor: fill from the file name, title case.</summary>
public static partial class MusicTagHelpers
{
    /// <summary>The placeholders of a file name pattern and the fields they fill.</summary>
    public static readonly IReadOnlyDictionary<string, MusicTagField> Placeholders = new Dictionary<string, MusicTagField>(StringComparer.OrdinalIgnoreCase)
    {
        ["Track"] = MusicTagField.Track,
        ["Artist"] = MusicTagField.Artist,
        ["Title"] = MusicTagField.Title,
        ["Album"] = MusicTagField.Album,
        ["Year"] = MusicTagField.Year,
        ["Disc"] = MusicTagField.Disc,
    };

    [GeneratedRegex(@"\[(\w+)\]")]
    private static partial Regex PlaceholderRegex();

    /// <summary>
    /// The regular expression of a pattern like "[Track] - [Artist] - [Title]" (null when it names an unknown
    /// placeholder or none at all): numbers for Track / Disc / Year, any text for the others, spaces in the pattern
    /// match any spaces.
    /// </summary>
    public static Regex? PatternRegex(string pattern)
    {
        var text = new StringBuilder("^");
        var at = 0;
        var any = false;
        var used = new HashSet<MusicTagField>();
        foreach (Match match in PlaceholderRegex().Matches(pattern))
        {
            if (!Placeholders.TryGetValue(match.Groups[1].Value, out var field) || !used.Add(field))
            {
                return null;
            }
            text.Append(Literal(pattern[at..match.Index]));
            text.Append("(?<").Append(field).Append('>').Append(field switch
            {
                MusicTagField.Track or MusicTagField.Disc => @"\d+",
                MusicTagField.Year => @"\d{4}",
                _ => ".+?",
            }).Append(')');
            at = match.Index + match.Length;
            any = true;
        }
        if (!any)
        {
            return null;
        }
        text.Append(Literal(pattern[at..])).Append('$');
        return new Regex(text.ToString(), RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture, TimeSpan.FromSeconds(1));
    }

    private static string Literal(string part)
    {
        var text = new StringBuilder();
        foreach (var piece in Regex.Split(part, @"(\s+)"))
        {
            text.Append(piece.Length > 0 && string.IsNullOrWhiteSpace(piece) ? @"\s*" : Regex.Escape(piece));
        }
        return text.ToString();
    }

    /// <summary>
    /// The fields a file name (without its extension) gives through a pattern's expression; null when it does not
    /// match. Numbers lose their leading zeros, texts their underscores.
    /// </summary>
    public static IReadOnlyDictionary<MusicTagField, string>? FromFileName(Regex pattern, string fileName)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        var match = pattern.Match(name);
        if (!match.Success)
        {
            return null;
        }
        var fields = new Dictionary<MusicTagField, string>();
        foreach (var field in Placeholders.Values)
        {
            var group = match.Groups[field.ToString()];
            if (!group.Success)
            {
                continue;
            }
            var value = group.Value.Trim();
            fields[field] = MusicTagChange.IsNumber(field)
                ? uint.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
                : value.Replace('_', ' ').Trim();
        }
        return fields;
    }

    /// <summary>
    /// Every word starting with a capital letter; the rest of a word is made small unless the word is all capitals
    /// (AC/DC, USA) or has a capital inside (McCartney).
    /// </summary>
    public static string TitleCase(string text, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (!text.Any(char.IsLower))
        {
            text = text.ToLower(culture); // all capitals: nothing to keep
        }
        var result = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            if (!char.IsLetterOrDigit(text[i]) && text[i] != '\'')
            {
                result.Append(text[i]);
                i++;
                continue;
            }
            var end = i;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '\''))
            {
                end++;
            }
            var word = text[i..end];
            var keep = word.Length > 1 && (word.All(c => !char.IsLower(c)) || word.Skip(1).Any(char.IsUpper) && word.Any(char.IsLower));
            if (keep)
            {
                result.Append(word);
            }
            else
            {
                result.Append(char.ToUpper(word[0], culture)).Append(word[1..].ToLower(culture));
            }
            i = end;
        }
        return result.ToString();
    }
}
