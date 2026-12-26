using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Search;

/// <summary>A picture of a similar-pictures group with its fingerprint (its size in pixels for choosing the one to keep).</summary>
public sealed record SimilarPicture(VfsEntry Entry, PictureFingerprint Fingerprint);

/// <summary>
/// Groups pictures that look alike but need not be the same bytes (resized, saved again, a burst, small edits):
/// a perceptual hash of each (<see cref="PerceptualHash"/>; the caller decodes), then groups of hashes within the
/// threshold of each other through a <see cref="HashIndex"/>.
/// </summary>
public static class SimilarPictureFinder
{
    /// <summary>Pictures decoded at the same time.</summary>
    private static int Parallelism => Math.Clamp(Environment.ProcessorCount, 2, 6);

    /// <summary>
    /// Groups of two or more similar pictures, each led by its largest picture (pixels, then bytes). Every file goes
    /// through <paramref name="cache"/> (by path, size and time) or <paramref name="read"/> (null or an unreadable
    /// fingerprint: not a picture, left out); <paramref name="progress"/> gets one call per file.
    /// </summary>
    public static async Task<IReadOnlyList<IReadOnlyList<SimilarPicture>>> FindAsync(IEnumerable<VfsEntry> entries,
        Func<VfsEntry, CancellationToken, Task<PictureFingerprint?>> read, PictureHashCache? cache, int threshold,
        CancellationToken cancellationToken, Action? progress = null)
    {
        var files = entries.Where(e => !e.IsDirectory).DistinctBy(e => e.Path).ToList();
        var found = new SimilarPicture?[files.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = cancellationToken }, async (i, token) =>
            {
                var entry = files[i];
                var key = entry.Path.ToString();
                var fingerprint = cache?.Get(key, entry.Size, entry.LastWriteTime);
                if (fingerprint is null)
                {
                    try
                    {
                        fingerprint = await read(entry, token).ConfigureAwait(false) ?? PictureFingerprint.Unreadable;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        fingerprint = null; // not kept: may be readable another time
                    }
                    if (fingerprint is { } made)
                    {
                        cache?.Set(key, entry.Size, entry.LastWriteTime, made);
                    }
                }
                if (fingerprint is { IsReadable: true } readable)
                {
                    found[i] = new SimilarPicture(entry, readable);
                }
                progress?.Invoke();
            }).ConfigureAwait(false);

        var pictures = found.OfType<SimilarPicture>()
            .OrderByDescending(p => p.Fingerprint.Pixels)
            .ThenByDescending(p => p.Entry.Size)
            .ThenBy(p => p.Entry.LastWriteTime)
            .ToList();
        return Group(pictures, p => p.Fingerprint.Hash, threshold);
    }

    /// <summary>
    /// Groups of two or more items whose hashes are within <paramref name="threshold"/> bits of their group's first
    /// item. The items are taken in their order: each one not grouped yet starts a group with every other one not
    /// grouped yet near it, so a group never drifts (A near B near C does not put A and C together when they are far).
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<T>> Group<T>(IReadOnlyList<T> items, Func<T, ulong> hash, int threshold)
    {
        var hashes = new ulong[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            hashes[i] = hash(items[i]);
        }
        var index = new HashIndex(hashes);
        var grouped = new bool[items.Count];
        var groups = new List<IReadOnlyList<T>>();
        for (var i = 0; i < items.Count; i++)
        {
            if (grouped[i])
            {
                continue;
            }
            var near = index.Within(hashes[i], threshold);
            near.RemoveAll(j => grouped[j] || j == i);
            if (near.Count == 0)
            {
                continue;
            }
            near.Sort();
            grouped[i] = true;
            var group = new List<T>(near.Count + 1) { items[i] };
            foreach (var j in near)
            {
                grouped[j] = true;
                group.Add(items[j]);
            }
            groups.Add(group);
        }
        return groups;
    }
}
