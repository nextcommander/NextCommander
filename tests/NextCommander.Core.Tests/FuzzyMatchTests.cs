using NextCommander.Core.Search;

namespace NextCommander.Core.Tests;

public sealed class FuzzyMatchTests
{
    private static int S(string query, string name) => FuzzyMatch.Score(query, name) ?? -1;

    [Fact]
    public void Whole_names_beat_starts_beat_parts_beat_spread_letters()
    {
        Assert.True(S("readme", "readme") > S("readme", "README.md"));
        Assert.True(S("readme", "README.md") > S("readme", "readme-old.txt"));
        Assert.True(S("readme", "readme-old.txt") > S("readme", "old-readme.txt"));
        Assert.True(S("readme", "old-readme.txt") > S("readme", "r-e-a-d-m-e.txt"));
        Assert.True(S("mwvm", "MainWindowViewModel.cs") > 0);
        Assert.True(S("mwvm", "MainWindowViewModel.cs") > S("mwvm", "mawwvvmm.txt")); // word starts count
        Assert.Equal(-1, S("xyz", "MainWindowViewModel.cs"));
        Assert.Equal(-1, S("abc", "ab"));
        Assert.True(S("rapor", "rapor.txt") > S("rapor", "Rapor 2024.TXT")); // shorter first
    }

    [Fact]
    public void Folder_parts_of_the_query_must_be_in_the_path()
    {
        var query = FuzzyMatch.Parse("src/app/ main vm");
        Assert.Equal("mainvm", query.Name);
        Assert.Equal(["src", "app"], query.Folders);
        Assert.NotNull(FuzzyMatch.ScorePath(query, "/x/src/NextCommander.App/MainWindowViewModel.cs"));
        Assert.Null(FuzzyMatch.ScorePath(query, "/x/app/src/MainWindowViewModel.cs")); // the order counts
        Assert.Null(FuzzyMatch.ScorePath(query, "/x/src/MainWindowViewModel.cs"));
        Assert.True(FuzzyMatch.Parse("/").IsEmpty);
    }
}
