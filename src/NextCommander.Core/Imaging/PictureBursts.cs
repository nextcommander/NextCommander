using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Imaging;

/// <summary>A run of pictures next to each other in a list: the first one's place and how many.</summary>
public readonly record struct PictureRun(int Start, int Count)
{
    /// <summary>The place of the last picture of the run.</summary>
    public int End => Start + Count - 1;

    public bool Contains(int index) => index >= Start && index <= End;
}

/// <summary>What the gallery knows of a picture: its fingerprint and its sharpness.</summary>
public readonly record struct PictureQuality(PictureFingerprint Fingerprint, SharpnessScore Sharpness)
{
    /// <summary>A file that could not be read as a picture.</summary>
    public static PictureQuality Unreadable => new(PictureFingerprint.Unreadable, default);
}

/// <summary>
/// Bursts in the gallery (user's request, 20 December 2026): pictures next to each other that look alike (the shots of
/// a burst, the same scene taken again), found by their perceptual hashes (<see cref="PerceptualHash"/>) within the
/// similar-pictures search's "Similar" distance, and the one of a burst worth keeping.
/// </summary>
public static class PictureBursts
{
    /// <summary>The most bits two hashes of a burst may differ in (the similar-pictures search's "Similar").</summary>
    public const int Threshold = (int)PictureLikeness.Similar;

    /// <summary>A picture with at least this share of the group's most pixels competes on sharpness.</summary>
    public const double FullSizeShare = 0.9;

    /// <summary>
    /// The runs of two or more neighbors whose hashes are within <paramref name="threshold"/> bits of the run's first
    /// one (null: not a picture, unreadable or too flat to compare; it ends a run). A run never drifts: A near B near C
    /// does not put C into A's run when C is far from A.
    /// </summary>
    public static IReadOnlyList<PictureRun> Find(IReadOnlyList<ulong?> hashes, int threshold = Threshold)
    {
        var runs = new List<PictureRun>();
        var i = 0;
        while (i < hashes.Count)
        {
            if (hashes[i] is not { } first)
            {
                i++;
                continue;
            }
            var end = i + 1;
            while (end < hashes.Count && hashes[end] is { } next && PerceptualHash.Distance(first, next) <= threshold)
            {
                end++;
            }
            if (end - i >= 2)
            {
                runs.Add(new PictureRun(i, end - i));
            }
            i = end;
        }
        return runs;
    }

    /// <summary>
    /// An order that puts similar pictures next to each other wherever they are in the list (user's request, 20 December
    /// 2026: <see cref="Find"/> sees neighbors only): each picture not placed yet is followed by every later one within
    /// <paramref name="threshold"/> bits of it, in their own order; the others (null hashes) keep their places relative to
    /// the rest. The result holds the indices of <paramref name="hashes"/>, each once.
    /// </summary>
    public static int[] GatherAlike(IReadOnlyList<ulong?> hashes, int threshold = Threshold)
    {
        var order = new List<int>(hashes.Count);
        var placed = new bool[hashes.Count];
        for (var i = 0; i < hashes.Count; i++)
        {
            if (placed[i])
            {
                continue;
            }
            placed[i] = true;
            order.Add(i);
            if (hashes[i] is not { } anchor)
            {
                continue;
            }
            for (var j = i + 1; j < hashes.Count; j++)
            {
                if (!placed[j] && hashes[j] is { } other && PerceptualHash.Distance(anchor, other) <= threshold)
                {
                    placed[j] = true;
                    order.Add(j);
                }
            }
        }
        return [.. order];
    }

    /// <summary>
    /// The picture of a group to keep: among the ones with nearly the most pixels (<see cref="FullSizeShare"/>), the
    /// sharpest when every one of them was measured; else the similar-pictures search's choice
    /// (<see cref="DuplicateKeep.BestPicture"/>: most pixels, then the largest file, then the oldest).
    /// </summary>
    public static VfsEntry Keep(IReadOnlyList<VfsEntry> group, Func<VfsEntry, long> pixels, Func<VfsEntry, double?> sharpness)
    {
        ArgumentOutOfRangeException.ThrowIfZero(group.Count);
        var most = group.Max(pixels);
        var full = group.Where(e => pixels(e) >= most * FullSizeShare).ToList();
        if (full.Count > 1 && full.All(e => sharpness(e) is not null))
        {
            return full.MaxBy(e => sharpness(e)!.Value)!;
        }
        var others = DuplicateSelection.AllBut([group], DuplicateKeep.BestPicture, pixels: pixels);
        return group.First(e => !others.Contains(e));
    }
}

/// <summary>
/// The <see cref="PictureQuality"/> of pictures by path, size and modification time, so the gallery measures a picture
/// once. Kept in <c>picturequality.bin</c> of the settings folder between runs (user's request, 20 December 2026; before:
/// in memory only); at most <see cref="MaxEntries"/>, the least recently used dropped first. Thread-safe.
/// </summary>
public sealed class PictureQualityCache
{
    /// <summary>The file name in the settings folder.</summary>
    public const string FileName = "picturequality.bin";

    private const string Magic = "NCPQ1";

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private long _clock;
    private bool _changed;

    /// <summary>The most pictures kept (about 80 bytes each on the disk).</summary>
    public int MaxEntries { get; init; } = 50_000;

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

    /// <summary>Whether something was added since the cache was made, loaded or saved.</summary>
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

    /// <summary>The quality kept for the file, when its size and time are still the same.</summary>
    public PictureQuality? Get(string key, long size, DateTime time)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.Size == size && entry.Ticks == time.ToUniversalTime().Ticks)
            {
                entry.Used = ++_clock;
                return entry.Quality;
            }
            return null;
        }
    }

    public void Set(string key, long size, DateTime time, PictureQuality quality)
    {
        lock (_lock)
        {
            _entries[key] = new Entry { Size = size, Ticks = time.ToUniversalTime().Ticks, Quality = quality, Used = ++_clock };
            _changed = true;
            if (_entries.Count > MaxEntries)
            {
                // a tenth out at once, so a full cache does not sort on every new picture
                Trim(MaxEntries - (MaxEntries / 10));
            }
        }
    }

    /// <summary>The cache of a file; an empty one when it is missing or damaged.</summary>
    public static PictureQualityCache Load(string path, int maxEntries = 50_000)
    {
        var cache = new PictureQualityCache { MaxEntries = maxEntries };
        if (!File.Exists(path))
        {
            return cache;
        }
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path), System.Text.Encoding.UTF8);
            if (reader.ReadString() != Magic)
            {
                return cache;
            }
            var count = reader.ReadInt32();
            for (var i = 0; i < count; i++)
            {
                var key = reader.ReadString();
                var entry = new Entry
                {
                    Size = reader.ReadInt64(),
                    Ticks = reader.ReadInt64(),
                    Quality = new PictureQuality(new PictureFingerprint(reader.ReadUInt64(), reader.ReadInt32(), reader.ReadInt32()),
                        new SharpnessScore(reader.ReadDouble(), reader.ReadDouble())),
                    Used = ++cache._clock, // written least recently used first: the order is the use
                };
                cache._entries[key] = entry;
            }
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or FormatException or UnauthorizedAccessException or OutOfMemoryException)
        {
            cache._entries.Clear(); // measured again as pictures are shown
        }
        return cache;
    }

    /// <summary>Writes the cache (to a temporary file first, then over the old one).</summary>
    public void Save(string path)
    {
        lock (_lock)
        {
            Trim(MaxEntries);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            using (var writer = new BinaryWriter(File.Create(temp), System.Text.Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(_entries.Count);
                foreach (var (key, entry) in _entries.OrderBy(e => e.Value.Used))
                {
                    writer.Write(key);
                    writer.Write(entry.Size);
                    writer.Write(entry.Ticks);
                    writer.Write(entry.Quality.Fingerprint.Hash);
                    writer.Write(entry.Quality.Fingerprint.Width);
                    writer.Write(entry.Quality.Fingerprint.Height);
                    writer.Write(entry.Quality.Sharpness.Laplacian);
                    writer.Write(entry.Quality.Sharpness.Contrast);
                }
            }
            File.Move(temp, path, overwrite: true);
            _changed = false;
        }
    }

    private void Trim(int keep)
    {
        if (_entries.Count <= keep)
        {
            return;
        }
        foreach (var old in _entries.OrderBy(e => e.Value.Used).Take(_entries.Count - keep).Select(e => e.Key).ToList())
        {
            _entries.Remove(old);
        }
    }

    private sealed class Entry
    {
        public long Size { get; init; }

        public long Ticks { get; init; }

        public PictureQuality Quality { get; init; }

        public long Used { get; set; }
    }
}
