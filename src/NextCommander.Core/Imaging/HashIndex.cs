using System.Numerics;

namespace NextCommander.Core.Imaging;

/// <summary>
/// Finds the 64-bit hashes within a Hamming distance of a given one without comparing it with all of them
/// (multi-index hashing): each hash is filed under its four 16-bit parts. Two hashes at most <c>t</c> bits apart
/// differ in at most <c>t / 4</c> bits in one of their parts (the pigeonhole principle), so a search looks only in the
/// buckets of the part values that near, then checks the whole hash.
/// </summary>
/// <remarks>
/// Chosen over a BK-tree, which was tried first: perceptual hashes of unrelated pictures are about 32 bits apart, so at
/// 12 bits a BK-tree cannot leave out branches and compares nearly every pair (50,000 pictures took 46 s; this takes
/// well under a second). The buckets are flat arrays (counts, then items), 4 × 65,536 offsets.
/// </remarks>
public sealed class HashIndex
{
    private const int Parts = 4;
    private const int PartBits = 16;
    private const int Buckets = 1 << PartBits;

    private readonly ulong[] _hashes;
    private readonly int[][] _start = new int[Parts][]; // the first item of each bucket (Buckets + 1 entries)
    private readonly int[][] _items = new int[Parts][];
    private readonly int[] _seen; // the query that last found an item
    private int _query;

    /// <summary>The index of <paramref name="hashes"/>; an item's id is its place in the list.</summary>
    public HashIndex(IReadOnlyList<ulong> hashes)
    {
        _hashes = [.. hashes];
        _seen = new int[_hashes.Length];
        for (var part = 0; part < Parts; part++)
        {
            var start = new int[Buckets + 1];
            foreach (var hash in _hashes)
            {
                start[PartOf(hash, part) + 1]++;
            }
            for (var b = 0; b < Buckets; b++)
            {
                start[b + 1] += start[b];
            }
            var items = new int[_hashes.Length];
            var next = start[..Buckets];
            for (var i = 0; i < _hashes.Length; i++)
            {
                items[next[PartOf(_hashes[i], part)]++] = i;
            }
            _start[part] = start;
            _items[part] = items;
        }
    }

    /// <summary>How many hashes are indexed.</summary>
    public int Count => _hashes.Length;

    /// <summary>
    /// The ids of every hash within <paramref name="maxDistance"/> bits of <paramref name="hash"/>, in no particular
    /// order. Not thread-safe (one search at a time).
    /// </summary>
    public List<int> Within(ulong hash, int maxDistance)
    {
        var found = new List<int>();
        if (++_query == int.MaxValue)
        {
            Array.Clear(_seen);
            _query = 1;
        }
        var flips = Flips(Math.Clamp(maxDistance / Parts, 0, PartBits));
        for (var part = 0; part < Parts; part++)
        {
            var value = PartOf(hash, part);
            var start = _start[part];
            var items = _items[part];
            foreach (var flip in flips)
            {
                var bucket = value ^ flip;
                for (var k = start[bucket]; k < start[bucket + 1]; k++)
                {
                    var id = items[k];
                    if (_seen[id] != _query)
                    {
                        _seen[id] = _query;
                        if (BitOperations.PopCount(hash ^ _hashes[id]) <= maxDistance)
                        {
                            found.Add(id);
                        }
                    }
                }
            }
        }
        return found;
    }

    private static int PartOf(ulong hash, int part) => (int)((hash >> (part * PartBits)) & (Buckets - 1));

    private static readonly int[][] s_flips = new int[PartBits + 1][];

    /// <summary>Every 16-bit mask with at most <paramref name="bits"/> bits set.</summary>
    private static int[] Flips(int bits)
    {
        if (s_flips[bits] is { } known)
        {
            return known;
        }
        var masks = new List<int>();
        for (var mask = 0; mask < Buckets; mask++)
        {
            if (BitOperations.PopCount((uint)mask) <= bits)
            {
                masks.Add(mask);
            }
        }
        return s_flips[bits] = [.. masks];
    }
}
