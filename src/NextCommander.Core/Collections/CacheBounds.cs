using System.Collections.Concurrent;

namespace NextCommander.Core.Collections;

/// <summary>
/// Caches that only help (a miss asks again) are emptied when they reach a size, instead of growing for the whole
/// session (memory audit, 4 December 2026). Emptying is cheaper than tracking use and the entries come back as needed.
/// </summary>
public static class CacheBounds
{
    /// <summary>Empties <paramref name="cache"/> when it holds <paramref name="max"/> entries or more (call before adding).</summary>
    public static void Bound<TKey, TValue>(this ConcurrentDictionary<TKey, TValue> cache, int max)
        where TKey : notnull
    {
        if (cache.Count >= max)
        {
            cache.Clear();
        }
    }

    /// <summary>Empties <paramref name="cache"/> when it holds <paramref name="max"/> entries or more (call before adding, under the cache's lock).</summary>
    public static void Bound<TKey, TValue>(this Dictionary<TKey, TValue> cache, int max)
        where TKey : notnull
    {
        if (cache.Count >= max)
        {
            cache.Clear();
        }
    }
}
