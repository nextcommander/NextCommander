using System.Globalization;
using System.Text;
using NextCommander.Core.Text;

namespace NextCommander.Core.Tests;

/// <summary>The F4 editor's line commands and content tools.</summary>
public sealed class LineOperationsTests
{
    [Fact]
    public void Sorting_reads_numbers_like_people_and_unique_keeps_the_first()
    {
        Assert.Equal(["file1", "File2", "file10"], LineOperations.Sort(["file10", "File2", "file1"]));
        Assert.Equal(["file10", "File2", "file1"], LineOperations.Sort(["file1", "file10", "File2"], descending: true));
        Assert.Equal(["b", "a", "c"], LineOperations.Unique(["b", "a", "b", "c", "a"]));
        Assert.Equal(["B", "a"], LineOperations.Unique(["B", "a", "b"], caseSensitive: false));
        Assert.Equal(["3", "2", "1"], LineOperations.Reverse(["1", "2", "3"]));
        Assert.Equal(["a", "\tb", ""], LineOperations.TrimTrailing(["a  ", "\tb\t ", "   "]));
        Assert.Equal("one two three", LineOperations.Join(["  one", "", "two  ", " three"]));
    }

    [Fact]
    public void Letter_case_follows_the_culture()
    {
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        Assert.Equal("İSTANBUL ILIK", LineOperations.ChangeCase("istanbul ılık", TextCase.Upper, tr));
        Assert.Equal("ılık i̇stanbul".Replace("i̇", "i", StringComparison.Ordinal), LineOperations.ChangeCase("ILIK İSTANBUL", TextCase.Lower, tr));
        Assert.Equal("Hello World's End-Game", LineOperations.ChangeCase("hELLO wORLD's end-game", TextCase.Title, CultureInfo.InvariantCulture));
        Assert.Equal("hELLO 1", LineOperations.ChangeCase("Hello 1", TextCase.Invert, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Indentation_and_tabs()
    {
        Assert.Equal(["    a", "", "    b"], LineOperations.Indent(["a", "", "b"], useSpaces: true, tabSize: 4));
        Assert.Equal(["\ta"], LineOperations.Indent(["a"], useSpaces: false, tabSize: 4));
        Assert.Equal(["a", "  b", "c", "x"], LineOperations.Outdent(["\ta", "      b", "  c", "x"], tabSize: 4));
        Assert.Equal("ab  c   d", LineOperations.TabsToSpaces("ab\tc\td", 4));
        Assert.Equal("\t\t  x  y", LineOperations.SpacesToTabs("      \t  x  y", 4));
    }

    [Fact]
    public void Comments_go_in_and_come_out_by_the_language()
    {
        var cs = CommentSyntax.For("cs")!;
        var lines = new[] { "    int a;", "", "        int b;" };
        var commented = LineOperations.ToggleComment(lines, cs);
        Assert.Equal(["    // int a;", "", "    //     int b;"], commented);
        Assert.Equal(lines, LineOperations.ToggleComment(commented, cs));

        Assert.Equal(["# x"], LineOperations.ToggleComment(["x"], CommentSyntax.For(".py")!));
        var xml = CommentSyntax.For("XML")!;
        var wrapped = LineOperations.ToggleComment(["  <a/>"], xml);
        Assert.Equal(["  <!-- <a/> -->"], wrapped);
        Assert.Equal(["  <a/>"], LineOperations.ToggleComment(wrapped, xml));
        Assert.Null(CommentSyntax.For("txt"));
    }

    [Fact]
    public void Json_and_xml_are_formatted_and_bad_text_says_where()
    {
        Assert.Equal("{\n  \"ad\": \"Çağrı\",\n  \"n\": [\n    1,\n    2\n  ]\n}".Replace("\n", Environment.NewLine, StringComparison.Ordinal),
            TextTransforms.FormatJson("{\"ad\":\"Çağrı\",\"n\":[1,2],}"));
        Assert.Equal("{\"a\":1,\"b\":[true,null]}", TextTransforms.MinifyJson("{ \"a\": 1, // note\n \"b\": [ true, null ] }"));
        var error = Assert.Throws<FormatException>(() => TextTransforms.FormatJson("{\n\"a\": }"));
        Assert.Contains("line 2", error.Message, StringComparison.Ordinal);

        Assert.Equal("<a>\n  <b x=\"1\" />\n</a>", TextTransforms.FormatXml("<a><b x='1'/></a>"));
        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<r>", TextTransforms.FormatXml("<?xml version=\"1.0\" encoding=\"utf-8\"?><r><c/></r>"), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => TextTransforms.FormatXml("<a><b></a>"));
    }

    [Fact]
    public void Base64_url_and_counts()
    {
        Assert.Equal("xZ9laXI=", TextTransforms.Base64Encode("şeir", Encoding.UTF8));
        Assert.Equal("şeir", TextTransforms.Base64Decode(" xZ9l\r\naXI= ", Encoding.UTF8));
        Assert.Throws<FormatException>(() => TextTransforms.Base64Decode("not base64!", Encoding.UTF8));
        Assert.Equal("a%20b%26c%3D%C3%A7", TextTransforms.UrlEncode("a b&c=ç"));
        Assert.Equal("a b&c=ç", TextTransforms.UrlDecode("a%20b%26c%3D%C3%A7"));

        var stats = TextTransforms.Stats("İki kelime\r\nüç  satır\nson\n", Encoding.UTF8);
        Assert.Equal(new TextStats(3, 5, 26, 19, 30), stats); // İ, ü, ç, ı are two bytes each in UTF-8
        Assert.Equal(0, TextTransforms.Stats(string.Empty, Encoding.UTF8).Lines);
        Assert.Equal(1, TextTransforms.Stats("x", Encoding.UTF8).Lines);
    }
}
