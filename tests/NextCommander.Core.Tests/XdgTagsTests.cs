using System.Collections.Concurrent;
using NextCommander.Core.Tags;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Local;

namespace NextCommander.Core.Tests;

/// <summary>The Linux desktop's tags in user.xdg.tags (user's request, 19 December 2026), with made-up attributes.</summary>
public sealed class XdgTagsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nc-xdgtags-" + Guid.NewGuid().ToString("N")[..8]);

    public XdgTagsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void The_attribute_is_the_tags_joined_by_commas()
    {
        Assert.Equal(["Work", "Holiday 2026"], XdgTags.Parse("Work, Holiday 2026,,work"));
        Assert.Empty(XdgTags.Parse(null));
        Assert.Equal("Work,a b", XdgTags.Format(["Work", "a,b", " ", "WORK"]));
    }

    [Fact]
    public void A_files_tags_live_in_its_attribute_unless_its_disk_has_none()
    {
        var attributes = new ConcurrentDictionary<string, string>();
        var usb = Path.Combine(_dir, "usb");
        Directory.CreateDirectory(usb);
        var xdg = new XdgTags { AttributesOverride = attributes, NoAttributesOverride = folder => folder == usb };
        var file = Path.Combine(_dir, "a.txt");
        File.WriteAllText(file, "a");
        var path = VfsPath.Local(file);

        // the store's old tags go into the file
        var json = Path.Combine(_dir, "tags.json");
        File.WriteAllText(json, $$"""{ "{{file.Replace("\\", "\\\\", StringComparison.Ordinal)}}": ["Red", "Work"] }""");
        var store = new TagStore(json) { Source = xdg };
        Assert.Equal(1, store.HandOver());
        Assert.Equal("Red,Work", attributes[file]);

        store.Toggle([path], "Red");
        Assert.Equal("Work", attributes[file]);
        Assert.Equal(["Work"], store.TagsOf(path));

        // a copy by the program carries them
        var copy = Path.Combine(_dir, "b.txt");
        File.Copy(file, copy);
        store.FileCopied(path, VfsPath.Local(copy));
        Assert.Equal(["Work"], store.TagsOf(VfsPath.Local(copy)));

        // a FAT stick: tags.json keeps them
        var onUsb = VfsPath.Local(Path.Combine(usb, "c.txt"));
        File.WriteAllText(onUsb.Path, "c");
        store.Toggle([onUsb], "Work");
        Assert.Equal(["Work"], store.TagsOf(onUsb));
        Assert.False(attributes.ContainsKey(onUsb.Path));

        store.Clear([path]);
        Assert.False(attributes.ContainsKey(file));
    }

    [Fact]
    public void Baloos_answers_are_kept_only_when_the_file_has_the_tag()
    {
        // full paths of the system the test runs on ("/home/alex" becomes "C:\home\alex" on Windows)
        var a = Path.GetFullPath(Path.Combine(_dir, "a.txt"));
        var b = Path.GetFullPath(Path.Combine(_dir, "b.txt"));
        var attributes = new ConcurrentDictionary<string, string> { [a] = "Work", [b] = "Workshop" };
        var xdg = new XdgTags { AttributesOverride = attributes, SearchOverride = _ => [a, b] };
        Assert.Equal([a], xdg.PathsWith("work").Select(p => p.Path));
    }
}
