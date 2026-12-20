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
/// once while the program runs. At most <see cref="MaxEntries"/>, the least recently used dropped first. Thread-safe.
/// </summary>
public sealed class PictureQualityCache
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private long _clock;

    /// <summary>The most pictures kept.</summary>
    public int MaxEntries { get; init; } = 5_000;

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

    /// <summary>The quality kept for the file, when its size and time are still the same.</summary>
    public PictureQuality? Get(string key, long size, DateTime time)
    {
        lock (_lock)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.Size == size && entry.Time == time)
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
            _entries[key] = new Entry { Size = size, Time = time, Quality = quality, Used = ++_clock };
            if (_entries.Count > MaxEntries)
            {
                // a tenth out at once, so a full cache does not sort on every new picture
                var drop = Math.Max(1, _entries.Count - MaxEntries + (MaxEntries / 10));
                foreach (var old in _entries.OrderBy(e => e.Value.Used).Take(drop).Select(e => e.Key).ToList())
                {
                    _entries.Remove(old);
                }
            }
        }
    }

    private sealed class Entry
    {
        public long Size { get; init; }

        public DateTime Time { get; init; }

        public PictureQuality Quality { get; init; }

        public long Used { get; set; }
    }
}
