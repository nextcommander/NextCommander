using System.Diagnostics;
using NextCommander.Core.Tags;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>Finder's tags (user's request, 19 December 2026): the property list and, on macOS, the files' attribute.</summary>
public sealed class FinderTagsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("nc-tags-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_list_is_written_and_read_back()
    {
        FinderTag[] tags = [new("Red", 6), new("Work", 0), new("Ödev çalışması", 4), new(new string('x', 40), 2)];
        var data = FinderTagList.Write(tags);
        Assert.Equal(tags, FinderTagList.Read(data));
        Assert.Empty(FinderTagList.Read("not a plist"u8));
        Assert.Equal(new FinderTag("Green", 2), FinderTagList.Parse("Green\n2"));
        Assert.Equal(new FinderTag("No color", 0), FinderTagList.Parse("No color"));
        Assert.Equal(6, FinderTagList.NearestColor("#E53935"));
        Assert.Equal(7, FinderTagList.NearestColor("#FB8C00"));
        Assert.Equal(1, FinderTagList.NearestColor("#757575"));
        Assert.Equal(0, FinderTagList.NearestColor("red"));
    }

    [Fact]
    public void The_system_reads_the_list_and_the_list_reads_the_systems()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return; // plutil
        }
        var ours = Path.Combine(_dir, "ours.plist");
        File.WriteAllBytes(ours, FinderTagList.Write([new("Red", 6), new("Ödev", 0)]));
        Assert.Equal("[\"Red\\n6\",\"Ödev\\n0\"]", Plutil("-convert", "json", "-o", "-", ours).Trim());

        var theirs = Path.Combine(_dir, "theirs.plist");
        File.WriteAllText(theirs, "[\"Blue\\n4\",\"Çalışma\"]");
        Plutil("-convert", "binary1", theirs);
        Assert.Equal([new FinderTag("Blue", 4), new FinderTag("Çalışma", 0)], FinderTagList.Read(File.ReadAllBytes(theirs)));
    }

    [Fact]
    public void A_files_tags_live_in_the_file_and_the_store_hands_its_own_over()
    {
        if (!FinderTags.Supported)
        {
            return;
        }
        var file = Path.Combine(_dir, "a.txt");
        File.WriteAllText(file, "a");
        var path = VfsPath.Local(file);
        var finder = new FinderTags { ColorOf = name => name == "Red" ? 6 : 0 };

        // the store's old tags of the file go into it
        var json = Path.Combine(_dir, "tags.json");
        File.WriteAllText(json, $$"""{ "{{file.Replace("\\", "\\\\", StringComparison.Ordinal)}}": ["Red", "Work"] }""");
        var store = new TagStore(json) { Source = finder };
        Assert.Equal(1, store.HandOver());
        Assert.Equal([new FinderTag("Red", 6), new FinderTag("Work", 0)], FinderTags.ReadTags(file));
        Assert.DoesNotContain("Red", File.ReadAllText(json), StringComparison.Ordinal);

        // the store reads and writes the file's own
        Assert.Equal(["Red", "Work"], store.TagsOf(path));
        store.Toggle([path], "Red");
        Assert.Equal(["Work"], store.TagsOf(path));
        store.Toggle([path], "Red");
        Assert.Equal([new FinderTag("Work", 0), new FinderTag("Red", 6)], FinderTags.ReadTags(file));

        // a copy by the system carries them (the attribute goes with the file)
        var copy = Path.Combine(_dir, "b.txt");
        File.Copy(file, copy);
        Assert.Equal(["Work", "Red"], store.TagsOf(VfsPath.Local(copy)));

        store.Clear([path]);
        Assert.Empty(store.TagsOf(path));
        Assert.Empty(FinderTags.ReadTags(file));
    }

    private static string Plutil(params string[] arguments)
    {
        var start = new ProcessStartInfo("/usr/bin/plutil") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}
