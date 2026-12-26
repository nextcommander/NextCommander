using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>Items of several folders gathered into one for Windows' share window.</summary>
public sealed class ShareGatheringTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("nc-share-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Make(string relative, string text = "x")
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Only_items_of_several_folders_are_gathered()
    {
        Assert.False(ShareGathering.NeedsGathering([Make("a/x.txt"), Make("a/y.txt")]));
        Assert.True(ShareGathering.NeedsGathering([Make("a/x.txt"), Make("b/y.txt")]));
    }

    [Fact]
    public void Repeated_names_get_a_number_and_files_are_linked_or_copied()
    {
        var one = Make("a/report.pdf", "one");
        var two = Make("b/report.pdf", "two");
        var folder = Path.Combine(_root, "b", "pictures");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "p.jpg"), "p");
        var target = Path.Combine(_root, "gathered");

        var linked = new List<string>();
        var gathered = ShareGathering.Gather([one, two, folder], target, (source, at) =>
        {
            linked.Add(source);
            if (source == two)
            {
                throw new IOException("another disk"); // copied instead
            }
            File.Copy(source, at);
        });
        Assert.Equal([Path.Combine(target, "report.pdf"), Path.Combine(target, "report (2).pdf"), Path.Combine(target, "pictures")], gathered);
        Assert.Equal("two", File.ReadAllText(gathered[1]));
        Assert.Equal("p", File.ReadAllText(Path.Combine(gathered[2], "p.jpg")));
        Assert.Equal([one, two], linked); // folders are copied, not linked
    }

    [Fact]
    public void A_hard_link_is_made_by_default()
    {
        var file = Make("a/x.txt", "same");
        var gathered = ShareGathering.Gather([file, Make("b/y.txt")], Path.Combine(_root, "g"));
        File.AppendAllText(file, "!");
        Assert.Equal("same!", File.ReadAllText(gathered[0])); // the same file under a second name
    }
}
