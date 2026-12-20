using NextCommander.Core.Vfs;

namespace NextCommander.Columns;

/// <summary>The tags of a song the multi-rename tool's [Artist], [Title], [Album] and [Track] show.</summary>
public sealed record AudioTags(string? Artist, string? Title, string? Album, uint Track);

/// <summary>
/// The tags of songs (ID3v1 / ID3v2, Vorbis comments of FLAC / Ogg / Opus, MP4 atoms, APE, ASF ...) through TagLib#, which
/// the media columns use too; only the tags are read (<see cref="TagLib.ReadStyle.None"/>: no audio frames, no length).
/// For the smart presets of the multi-rename tool (user's request, 20 December 2026).
/// </summary>
public static class MediaTags
{
    /// <summary>The kinds of files tags are looked for in (others are not read).</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "mp3", "flac", "ogg", "oga", "opus", "m4a", "m4b", "aac", "wav", "wma", "aiff", "aif", "ape", "wv", "mp4", "m4v",
    };

    /// <summary>The tags of the song in <paramref name="stream"/> (seekable; <paramref name="name"/> tells its kind); null when it cannot be read.</summary>
    public static AudioTags? Read(Stream stream, string name)
    {
        try
        {
            TagText.Install();
            using var file = TagLib.File.Create(new StreamAbstraction(name, stream), TagLib.ReadStyle.None);
            TagText.Repair(file);
            var tag = file.Tag;
            if (tag is null)
            {
                return null;
            }
            var artist = tag.JoinedPerformers is { Length: > 0 } performers ? performers
                : tag.JoinedAlbumArtists is { Length: > 0 } albumArtists ? albumArtists : null;
            return new AudioTags(Text(artist), Text(tag.Title), Text(tag.Album), tag.Track);
        }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException or IOException or UnauthorizedAccessException
            or NotImplementedException or ArgumentException or IndexOutOfRangeException or OverflowException or NullReferenceException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>A stream TagLib# reads; it stays open (the caller closes it).</summary>
    private sealed class StreamAbstraction(string name, Stream stream) : TagLib.File.IFileAbstraction
    {
        public string Name => name;

        public Stream ReadStream => stream;

        public Stream WriteStream => throw new NotSupportedException();

        public void CloseStream(Stream stream)
        {
            // the caller's stream
        }
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>The tags of an entry through its provider (null: not a song, no tags, or it could not be read).</summary>
    public static async Task<AudioTags?> ReadAsync(VfsEntry entry, ProviderRegistry registry, CancellationToken cancellationToken)
    {
        if (entry.IsDirectory || !Extensions.Contains(entry.Extension))
        {
            return null;
        }
        try
        {
            await using var stream = await registry.Resolve(entry.Path).OpenReadAsync(entry.Path, cancellationToken).ConfigureAwait(false);
            if (stream.CanSeek)
            {
                return await Task.Run(() => Read(stream, entry.Name), cancellationToken).ConfigureAwait(false);
            }
            await using var copy = await Core.Text.SpooledCopy.CopyAsync(stream, cancellationToken).ConfigureAwait(false);
            return await Task.Run(() => Read(copy, entry.Name), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
