using System.Collections.Concurrent;
using NextCommander.Core.Collections;
using NextCommander.Core.Localization;

namespace NextCommander.Core.Tests;

/// <summary>Caches emptied at a size instead of growing for the whole session (memory audit, 4 December 2026).</summary>
public sealed class CacheBoundsTests
{
    [Fact]
    public void A_cache_is_emptied_when_it_reaches_its_size()
    {
        var cache = new ConcurrentDictionary<int, int>();
        for (var i = 0; i < 25; i++)
        {
            cache.Bound(10);
            cache[i] = i;
        }
        Assert.InRange(cache.Count, 1, 10);
        Assert.True(cache.ContainsKey(24));

        var plain = new Dictionary<string, int>();
        for (var i = 0; i < 25; i++)
        {
            plain.Bound(10);
            plain[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = i;
        }
        Assert.InRange(plain.Count, 1, 10);
    }

    [Fact]
    public void Translations_of_ever_new_texts_do_not_pile_up()
    {
        var localizer = new Localizer("tr", new Dictionary<string, string> { ["Copy"] = "Kopyala" });
        for (var i = 0; i < 25_000; i++)
        {
            localizer.Translate($"File number {i} was copied");
        }
        Assert.InRange(localizer.CachedCount, 1, 20_000);
        Assert.Equal("Kopyala", localizer.Translate("Copy"));
    }
}
