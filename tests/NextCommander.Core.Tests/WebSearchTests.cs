using NextCommander.Core.Tools;

namespace NextCommander.Core.Tests;

/// <summary>The addresses of the Lister's "Search the web".</summary>
public sealed class WebSearchTests
{
    [Fact]
    public void The_engines_are_Google_Bing_and_Yandex()
    {
        Assert.Equal(["Google", "Bing", "Yandex"], WebSearch.Engines.Select(e => e.Name));
    }

    [Fact]
    public void The_words_are_escaped_into_each_address()
    {
        var text = "  çalışma\r\n  ağacı & C#\t50%  ";
        Assert.Equal("çalışma ağacı & C# 50%", WebSearch.Query(text));
        var urls = WebSearch.Engines.Select(e => WebSearch.UrlFor(e, text)).ToArray();
        const string escaped = "%C3%A7al%C4%B1%C5%9Fma%20a%C4%9Fac%C4%B1%20%26%20C%23%2050%25";
        Assert.Equal("https://www.google.com/search?q=" + escaped, urls[0]);
        Assert.Equal("https://www.bing.com/search?q=" + escaped, urls[1]);
        Assert.Equal("https://yandex.com/search/?text=" + escaped, urls[2]);
    }

    [Fact]
    public void Nothing_to_search_and_long_selections()
    {
        Assert.Null(WebSearch.Query(null));
        Assert.Null(WebSearch.Query(" \r\n\t "));
        Assert.Null(WebSearch.UrlFor(WebSearch.Engines[0], "   "));
        var longText = string.Join(' ', Enumerable.Repeat("word", 100));
        var query = WebSearch.Query(longText)!;
        Assert.True(query.Length <= WebSearch.MaxQueryLength);
        Assert.EndsWith("word", query, StringComparison.Ordinal);
    }
}
