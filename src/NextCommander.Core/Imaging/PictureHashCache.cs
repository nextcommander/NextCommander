using System.Text;

namespace NextCommander.Core.Imaging;

/// <summary>
/// What the similar-pictures search keeps of a picture: its perceptual hash and its size in pixels (upright).
/// A width of 0 marks a file that could not be read as a picture (not tried again until it changes).
/// </summary>
public readonly record struct PictureFingerprint(ulong Hash, int Width, int Height)
{
    /// <summary>A file that is not a picture the decoder reads.</summary>
    public static PictureFingerprint Unreadable => new(0, 0, 0);

    public bool IsReadable => Width > 0 && Height > 0;

    public long Pixels => (long)Width * Height;
}

/// <summary>
/// The fingerprints of pictures by path, size and modification time, so a second search reads only new or changed
/// pictures. Kept in <c>picturehashes.bin</c> of the settings folder; at most <see cref="MaxEntries"/>, the least
/// recently used dropped first. Thread-safe.
/// </summary>
public sealed class PictureHashCache
{
    /// <summary>The file name in the settings folder.</summary>
    public const string FileName = "picturehashes.bin";

    private const string Magic = "NCPH1";

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private long _clock;
    private bool _changed;

    /// <summary>The most pictures kept (about 60 bytes each on the disk).</summary>
    public int MaxEntries { get; init; } = 200_000;

    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Whether something was added since the cache was loaded or saved.</summary>
    public bool Changed
    {
        get
        {
            lock (_lock)
            {
                return _changed;
            }
        }
    }

    /// <summary>The fingerprint kept for the file as it is now (same size and time), or null.</summary>
    public PictureFingerprint? Get(string path, long size, DateTime lastWrite)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(path, out var entry) && entry.Size == size && entry.Ticks == lastWrite.ToUniversalTime().Ticks)
            {
                entry.Used = ++_clock;
                return entry.Fingerprint;
            }
            return null;
        }
    }

    /// <summary>Keeps the fingerprint of the file as it is now.</summary>
    public void Set(string path, long size, DateTime lastWrite, PictureFingerprint fingerprint)
    {
        lock (_lock)
        {
            _entries[path] = new Entry(size, lastWrite.ToUniversalTime().Ticks, fingerprint) { Used = ++_clock };
            _changed = true;
            if (_entries.Count > MaxEntries + MaxEntries / 10)
            {
                Trim();
            }
        }
    }

    /// <summary>The cache of a file; an empty one when it is missing or damaged.</summary>
    public static PictureHashCache Load(string path, int maxEntries = 200_000)
    {
        var cache = new PictureHashCache { MaxEntries = maxEntries };
        if (!File.Exists(path))
        {
            return cache;
        }
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path), Encoding.UTF8);
            if (reader.ReadString() != Magic)
            {
                return cache;
            }
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var key = reader.ReadString();
                var size = reader.ReadInt64();
                var ticks = reader.ReadInt64();
                var hash = reader.ReadUInt64();
                var width = reader.ReadInt32();
                var height = reader.ReadInt32();
                // written least recently used first: the order is the use
                cache._entries[key] = new Entry(size, ticks, new PictureFingerprint(hash, width, height)) { Used = ++cache._clock };
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or FormatException or UnauthorizedAccessException or OutOfMemoryException)
        {
            cache._entries.Clear(); // made again as pictures are compared
        }
        return cache;
    }

    /// <summary>Writes the cache (to a temporary file first, then over the old one); the least recently used beyond the limit are left out.</summary>
    public void Save(string path)
    {
        lock (_lock)
        {
            Trim();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            using (var writer = new BinaryWriter(File.Create(temp), Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(_entries.Count);
                foreach (var (key, entry) in _entries.OrderBy(e => e.Value.Used))
                {
                    writer.Write(key);
                    writer.Write(entry.Size);
                    writer.Write(entry.Ticks);
                    writer.Write(entry.Fingerprint.Hash);
                    writer.Write(entry.Fingerprint.Width);
                    writer.Write(entry.Fingerprint.Height);
                }
            }
            File.Move(temp, path, overwrite: true);
            _changed = false;
        }
    }

    private void Trim()
    {
        if (_entries.Count <= MaxEntries)
        {
            return;
        }
        foreach (var key in _entries.OrderBy(e => e.Value.Used).Take(_entries.Count - MaxEntries).Select(e => e.Key).ToList())
        {
            _entries.Remove(key);
        }
    }

    private sealed record Entry(long Size, long Ticks, PictureFingerprint Fingerprint)
    {
        public long Used { get; set; }
    }
}
