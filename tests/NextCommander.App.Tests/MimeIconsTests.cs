using NextCommander.App.Services.Icons;

namespace NextCommander.App.Tests;

/// <summary>Linux: a file's icon names by its type from shared-mime-info's files (user's request, 20 December 2026).</summary>
public sealed class MimeIconsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-mime-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string DataDir(string name, string globs, string icons = "", string generic = "")
    {
        var mime = Directory.CreateDirectory(Path.Combine(_root, name, "mime")).FullName;
        File.WriteAllText(Path.Combine(mime, "globs2"), globs);
        File.WriteAllText(Path.Combine(mime, "icons"), icons);
        File.WriteAllText(Path.Combine(mime, "generic-icons"), generic);
        return Path.Combine(_root, name);
    }

    [Fact]
    public void Names_are_matched_by_weight_length_and_case()
    {
        var system = DataDir("system", """
            # comment
            50:application/pdf:*.pdf
            50:application/gzip:*.gz
            50:application/x-compressed-tar:*.tar.gz
            50:text/x-makefile:Makefile
            50:text/x-c++src:*.C:cs
            50:text/x-csrc:*.c
            80:image/x-weird:*.wrd
            40:text/plain:*.wrd
            50:application/x-skip:*.[ab]
            """, generic: "application/pdf:x-office-document\napplication/x-compressed-tar:package-x-generic\n");
        var user = DataDir("user", "50:application/x-mine:*.mine\n", icons: "application/x-mine:my-own-icon\n");
        var icons = new MimeIcons([user, system]);

        Assert.Equal("application/pdf", icons.TypeOf("Report.PDF")); // case-insensitive
        Assert.Equal("application/x-compressed-tar", icons.TypeOf("backup.tar.gz")); // the longer pattern
        Assert.Equal("application/gzip", icons.TypeOf("log.gz"));
        Assert.Equal("text/x-makefile", icons.TypeOf("Makefile"));
        Assert.Equal("text/x-c++src", icons.TypeOf("main.C")); // case-sensitive pattern
        Assert.Equal("text/x-csrc", icons.TypeOf("main.c"));
        Assert.Equal("image/x-weird", icons.TypeOf("a.wrd")); // the higher weight
        Assert.Null(icons.TypeOf("noextension"));
        Assert.Null(icons.TypeOf("x.a")); // bracket patterns are not read

        Assert.Equal(["application-pdf", "x-office-document", "application-x-generic", "text-x-generic", "unknown"], icons.IconNames("r.pdf", false));
        Assert.Equal("my-own-icon", icons.IconNames("x.mine", false)[0]);
        Assert.Equal(["folder"], icons.IconNames("Photos", true));
        Assert.Equal(["text-x-generic", "application-x-generic", "unknown"], icons.IconNames("noextension", false));
    }
}
