using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

public class FrequentJumpTests
{
    [Fact]
    public void Words_match_in_order_and_the_last_one_in_the_folder_name()
    {
        Assert.True(FrequentDirectories.MatchesWords("/Users/a/Projects/NextCommander", ["proj", "next"]));
        Assert.True(FrequentDirectories.MatchesWords("/Users/a/Projects/NextCommander/", ["NEXT"]));
        Assert.False(FrequentDirectories.MatchesWords("/Users/a/Projects/NextCommander", ["next", "proj"]));
        Assert.False(FrequentDirectories.MatchesWords("/Users/a/Projects/NextCommander/src", ["next"]));
        Assert.True(FrequentDirectories.MatchesWords(@"C:\Work\Docs", ["docs"]));
    }

    [Fact]
    public void The_most_used_match_comes_first()
    {
        var now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Local);
        var store = new FrequentDirectories([]);
        store.Record("/Users/a/Projects/web", now);
        store.Record("/Users/a/Old/web", now);
        store.Record("/Users/a/Old/web", now);
        store.Record("/Users/a/Old/web", now);
        store.Record("/Users/a/Documents", now);

        Assert.Equal(["/Users/a/Old/web", "/Users/a/Projects/web"], store.Matches(["web"], now));
        Assert.Equal(["/Users/a/Projects/web"], store.Matches(["proj", "web"], now));
        Assert.Empty(store.Matches(["nothing"], now));
    }
}
