using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

public sealed class RenameRegexTests
{
    private static VfsEntry E(string name) => new()
    {
        Name = name,
        Path = VfsPath.Create("mem", "", "/x/Music/" + name),
        Size = 10,
        LastWriteTime = new DateTime(2024, 3, 9, 14, 5, 7),
    };

    private static RegexRun R(string text, int group) => new(text, group);

    private static IReadOnlyList<RegexRun> Runs(string pattern, string text, bool firstOnly = false)
    {
        Assert.True(RenameRegex.TryCreate(pattern, false, out var regex, out _));
        return RenameRegex.Runs(regex!, text, firstOnly);
    }

    [Fact]
    public void Matches_and_groups_become_runs()
    {
        Assert.Equal<RegexRun>(
            [R("x ", -1), R("2026", 1), R("-", 0), R("12", 2), R(" y", -1)],
            Runs(@"(\d{4})-(\d{2})", "x 2026-12 y"));
        // every match is marked, or only the first one as the replacement does
        Assert.Equal<RegexRun>([R("a", -1), R("1", 0), R("b", -1), R("2", 0)], Runs(@"\d", "a1b2"));
        Assert.Equal<RegexRun>([R("a", -1), R("1", 0), R("b2", -1)], Runs(@"\d", "a1b2", firstOnly: true));
        // nested groups: the innermost one wins; a named group is numbered after the plain ones
        Assert.Equal<RegexRun>([R("1", 1), R("2", 2)], Runs(@"(?<y>(\d)\d)", "12"));
        Assert.Equal<RegexRun>([R("abc", -1)], Runs(@"\d", "abc"));
        Assert.Empty(Runs(@"\d", string.Empty));
    }

    [Fact]
    public void Groups_are_labelled_as_a_replacement_names_them()
    {
        Assert.True(RenameRegex.TryCreate(@"(?<a>x)|(y)", false, out var regex, out _));
        Assert.Equal(["$1", "${a}"], RenameRegex.Groups(regex!).Select(g => g.Label));
        Assert.Equal([1, 2], RenameRegex.Groups(regex!).Select(g => g.Index));

        var captures = RenameRegex.Captures(regex!, "y");
        Assert.Equal(["y", null], captures.Select(c => c.Value));
        Assert.Empty(RenameRegex.Captures(regex!, "zzz"));
    }

    [Fact]
    public void An_invalid_pattern_gives_the_parsers_message()
    {
        Assert.False(RenameRegex.TryCreate("(ab", false, out var regex, out var error));
        Assert.Null(regex);
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Null(RenameRegex.Create(new MultiRenameOptions { Search = "(ab", SearchIsRegex = false }));
        Assert.Throws<System.Text.RegularExpressions.RegexParseException>(() => RenameRegex.Create(new MultiRenameOptions { Search = "(ab", SearchIsRegex = true }));
    }

    [Fact]
    public void The_searched_part_follows_include_extension()
    {
        Assert.Equal("song", RenameRegex.SearchedText(E("song.mp3"), new MultiRenameOptions()));
        Assert.Equal("song.mp3", RenameRegex.SearchedText(E("song.mp3"), new MultiRenameOptions { SearchIncludesExtension = true }));
        Assert.Equal("README", RenameRegex.SearchedText(E("README"), new MultiRenameOptions()));
    }

    private static readonly (string Id, string[] Names, string[] Expected)[] s_samples =
    [
        ("date", ["Report 2026-12-20.pdf", "notes.txt"], ["Report 20.12.2026.pdf", "notes.txt"]),
        ("photo", ["IMG_1234.JPG", "img-0042.jpg", "PXL_77.jpg", "holiday.jpg"], ["photo 1234.JPG", "photo 0042.jpg", "photo 77.jpg", "holiday.jpg"]),
        ("swap", ["Queen - Bohemian Rhapsody.mp3", "Intro.mp3"], ["Bohemian Rhapsody - Queen.mp3", "Intro.mp3"]),
        ("brackets", ["Song (Live) [2019].mp3", "Plain.mp3"], ["Song.mp3", "Plain.mp3"]),
        ("spaces", ["a  b__c _d.txt"], ["a b c d.txt"]),
        ("number", ["1 intro.mp3", "2-song.mp3", "3_end.mp3"], ["001 intro.mp3", "002 song.mp3", "003 end.mp3"]),
        ("copymark", ["report (2).pdf", "report (draft).pdf"], ["report.pdf", "report (draft).pdf"]),
        ("camel", ["myHolidayPhotos.jpg", "plain.jpg"], ["my Holiday Photos.jpg", "plain.jpg"]),
    ];

    public static TheoryData<string, string[], string[]> Samples()
    {
        var data = new TheoryData<string, string[], string[]>();
        foreach (var (id, names, expected) in s_samples)
        {
            data.Add(id, names, expected);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Every_ready_made_pattern_renames_through_the_engine(string id, string[] names, string[] expected)
    {
        var pattern = RenamePatterns.All.Single(p => p.Id == id);
        var options = pattern.ApplyTo(new MultiRenameOptions { ReplaceFirstOnly = true });
        Assert.True(options.SearchIsRegex);
        Assert.False(options.ReplaceFirstOnly);
        var plan = MultiRename.Plan([.. names.Select(E)], options);
        Assert.Equal(expected, plan.Select(p => p.NewName));
        Assert.All(plan, p => Assert.Equal(RenameIssue.None, p.Issue));
    }

    [Fact]
    public void Every_ready_made_pattern_has_a_sample()
    {
        var ids = s_samples.Select(s => s.Id).ToHashSet();
        Assert.All(RenamePatterns.All, p => Assert.Contains(p.Id, ids));
        Assert.Equal(RenamePatterns.All.Count, RenamePatterns.All.Select(p => p.Id).Distinct().Count());
    }
    [Fact]
    public void Patterns_without_case_work_the_same_under_a_turkish_culture()
    {
        // found on a Turkish Windows (20 December 2026): there the lower case of I is ı, so "img" did not match "IMG"
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            var options = RenamePatterns.All.Single(p => p.Id == "photo").ApplyTo(new MultiRenameOptions());
            Assert.Equal(["photo 0042.jpg", "photo 7.jpg"], MultiRename.Plan([E("img-0042.jpg"), E("pxl_7.jpg")], options).Select(p => p.NewName));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = culture;
        }
    }
    [Fact]
    public void A_group_is_padded_with_zeros_and_keeps_the_files_own_number()
    {
        // 20 December 2026: "Leading number → 001" kept the list's order instead of each file's number
        var options = RenamePatterns.All.Single(p => p.Id == "number").ApplyTo(new MultiRenameOptions());
        Assert.Equal(["007 b.mp3", "010 a.mp3", "1234 c.mp3"], MultiRename.Plan([E("7 b.mp3"), E("10-a.mp3"), E("1234_c.mp3")], options).Select(p => p.NewName));

        var named = new MultiRenameOptions { Search = @"(?<n>\d+)$", Replace = "part ${n:00} \\Udone\\E", SearchIsRegex = true };
        Assert.Equal("page part 05 DONE.txt", MultiRename.Plan([E("page 5.txt")], named).Single().NewName);
    }
}
