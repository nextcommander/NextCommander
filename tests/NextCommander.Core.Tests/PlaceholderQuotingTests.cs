using NextCommander.Core.Commands;
using NextCommander.Core.Config;

namespace NextCommander.Core.Tests;

/// <summary>Substituted names reach programs, shells and command chains as one argument, whatever characters they hold.</summary>
public sealed class PlaceholderQuotingTests
{
    private static ParameterContext Ctx(string cursor, params string[] selected) => new()
    {
        SourceDirectory = "/src/dir",
        TargetDirectory = "/dst",
        CursorName = cursor,
        Selected = selected,
        ClipboardText = "clip",
        Separator = '/',
    };

    [Theory]
    [InlineData("a\"b.txt", "--file=%N", "--file=a\\\"b.txt")]
    [InlineData("x\" & calc & \"y", "%N", "\"x\\\" & calc & \\\"y\"")] // the quote cannot close the argument
    [InlineData("two  spaces", "%N", "\"two  spaces\"")]
    [InlineData("tab\there", "%N", "\"tab\there\"")]
    [InlineData("plain.txt", "%N", "plain.txt")]
    public void Direct_names_stay_one_argument(string name, string template, string expected) =>
        Assert.Equal(expected, ParameterExpander.Expand(template, Ctx(name)));

    [Fact]
    public void Direct_trailing_backslash_does_not_eat_the_closing_quote()
    {
        var c = Ctx("n") with { SourceDirectory = @"C:\my dir", Separator = '\\' };
        Assert.Equal("\"C:\\my dir\\\\\"", ParameterExpander.Expand("%P", c)); // C:\my dir\\ in quotes = C:\my dir\
        Assert.Equal("\"C:\\my dir\\\\\"", ParameterExpander.Expand("\"%P\"", c));
        Assert.Equal("\"C:\\my dir\\n\"", ParameterExpander.Expand("%P%N", c));
    }

    [Fact]
    public void Direct_selection_names_are_separate_escaped_arguments()
    {
        var c = Ctx("x", "a.txt", "b \"c\".txt", "d\\");
        Assert.Equal("a.txt \"b \\\"c\\\".txt\" d\\", ParameterExpander.Expand("%S", c));
        Assert.Equal("\"b \\\"c\\\".txt\"", ParameterExpander.Expand("%S2", c));
    }

    [Theory]
    [InlineData("$(touch pwned).txt", "'$(touch pwned).txt'")]
    [InlineData("a;rm -rf ~", "'a;rm -rf ~'")]
    [InlineData("`id`", "'`id`'")]
    [InlineData("it's", "'it'\\''s'")]
    [InlineData("-rf", "-rf")]
    [InlineData("~root", "'~root'")]
    [InlineData("a&b|c>d", "'a&b|c>d'")]
    [InlineData("plain-1.txt", "plain-1.txt")]
    [InlineData("new\nline", "'new\nline'")]
    public void Posix_names_are_single_quoted(string name, string expected) =>
        Assert.Equal(expected, ParameterExpander.Expand("%N", Ctx(name), null, ArgumentQuoting.Posix));

    [Fact]
    public void Posix_values_inside_text_and_quotes_and_selections()
    {
        var c = Ctx("a b;c", "x y", "$HOME", "it's");
        Assert.Equal("--f='a b;c'", ParameterExpander.Expand("--f=%N", c, null, ArgumentQuoting.Posix));
        Assert.Equal("'x y' '$HOME' 'it'\\''s'", ParameterExpander.Expand("%S", c, null, ArgumentQuoting.Posix));
        // the user's own quotes around a template word make the whole word literal: 'out: ' next to 'a b;c' is one word
        Assert.Equal("'out: ''a b;c'", ParameterExpander.Expand("\"out: %N\"", c, null, ArgumentQuoting.Posix));
        Assert.Equal("'x y' && echo done", ParameterExpander.Expand("%S1 && echo done", c, null, ArgumentQuoting.Posix));
    }

    [Fact]
    public void Posix_hostile_clipboard_and_variable_values_are_quoted_too()
    {
        var c = Ctx("n") with { ClipboardText = "a; reboot" };
        Assert.Equal("'a; reboot'", ParameterExpander.Expand("%$CLIPBOARD%", c, null, ArgumentQuoting.Posix));
        Environment.SetEnvironmentVariable("NC_QUOTING_TEST", "$(id)");
        try
        {
            Assert.Equal("'$(id)'", ParameterExpander.Expand("%|NC_QUOTING_TEST|", c, null, ArgumentQuoting.Posix));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NC_QUOTING_TEST", null);
        }
    }

    [Fact]
    public void Posix_list_file_path_is_quoted()
    {
        var result = ParameterExpander.Expand("%L", Ctx("n"), (_, _) => "/tmp/it's here.lst", ArgumentQuoting.Posix);
        Assert.Equal("'/tmp/it'\\''s here.lst'", result);
    }

    [Theory]
    [InlineData("a&calc.txt", "\"a&calc.txt\"")]
    [InlineData("a^b.txt", "\"a^b.txt\"")]
    [InlineData("a(1).txt", "\"a(1).txt\"")]
    [InlineData("a b.txt", "\"a b.txt\"")]
    [InlineData("plain.txt", "plain.txt")]
    public void Batch_files_get_metacharacters_quoted(string name, string expected) =>
        Assert.Equal(expected, ParameterExpander.Expand("%N", Ctx(name), null, ArgumentQuoting.CmdBatch));

    [Theory]
    [InlineData("say \"hi\" & calc")]
    [InlineData("%PATH%")]
    [InlineData("line\nbreak")]
    public void Batch_files_refuse_what_cmd_cannot_quote(string name) =>
        Assert.Throws<InvalidOperationException>(() => ParameterExpander.Expand("%N", Ctx(name), null, ArgumentQuoting.CmdBatch));

    [Fact]
    public void Command_chains_refuse_a_comma_in_a_value()
    {
        Assert.Equal("\"my file.txt\"", ParameterExpander.Expand("%N", Ctx("my file.txt"), null, ArgumentQuoting.Command));
        Assert.Throws<InvalidOperationException>(() => ParameterExpander.Expand("%N", Ctx("a,nc_Delete"), null, ArgumentQuoting.Command));
        Assert.Throws<InvalidOperationException>(() => ParameterExpander.Expand("%S", Ctx("x", "ok", "b,c"), null, ArgumentQuoting.Command));
    }

    [Fact]
    public void Plain_mode_keeps_a_working_folder_as_it_is() =>
        Assert.Equal("/src/dir/a b'c", ParameterExpander.Expand("%P%N", Ctx("a b'c"), null, ArgumentQuoting.None));

    [Fact]
    public void Explicit_Q_keeps_the_raw_text() =>
        Assert.Equal("a;b", ParameterExpander.Expand("%Q%N", Ctx("a;b"), null, ArgumentQuoting.Posix));

    [Fact]
    public void Compare_template_fills_each_marker_once_and_escapes_inside_quotes()
    {
        var settings = new CompareSettings { ExternalProgram = "diff", ExternalArguments = "\"%1\" \"%2\"" };
        Assert.Equal("\"a\\\"b\" \"%1\"", settings.ExternalCommand("a\"b", "%1").Arguments); // a value is never searched again
        settings.ExternalArguments = "/e %1 %2";
        Assert.Equal("/e \"a b\" c", settings.ExternalCommand("a b", "c").Arguments);
        settings.ExternalArguments = "\"%1\"";
        Assert.Equal("\"C:\\x y\\\\\"", settings.ExternalCommand(@"C:\x y\", "z").Arguments);
    }

    [Fact]
    public void QuoteArgument_escapes_quotes_and_leaves_plain_names()
    {
        Assert.Equal("plain", ParameterExpander.QuoteArgument("plain"));
        Assert.Equal("\"a b\"", ParameterExpander.QuoteArgument("a b"));
        Assert.Equal("\"a\\\"b\"", ParameterExpander.QuoteArgument("a\"b"));
    }
}
