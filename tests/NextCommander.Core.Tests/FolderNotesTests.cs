using System.Text;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Tests;

/// <summary>Folder notes: which file is a folder's note, and how much of it is read.</summary>
public sealed class FolderNotesTests
{
    private static VfsEntry File(string name, bool directory = false) =>
        new() { Name = name, Path = VfsPath.Local(Path.Combine(Path.GetTempPath(), name)), IsDirectory = directory };

    [Fact]
    public void The_first_name_of_the_order_wins_without_case()
    {
        Assert.Equal("readme.MD", FolderNotes.Find([File("notes.md"), File("a.txt"), File("readme.MD"), File("README")])!.Name);
        Assert.Equal("README", FolderNotes.Find([File("Notes.md"), File("README"), File("readme.txt")])!.Name);
        Assert.Equal("NOTES.md", FolderNotes.Find([File("NOTES.md"), File("x.md")])!.Name);
        Assert.Null(FolderNotes.Find([File("a.txt"), File("index.md")]));
        Assert.Null(FolderNotes.Find([File("README.md", directory: true)])); // a folder is no note
    }

    [Fact]
    public void Only_md_notes_are_markdown()
    {
        Assert.True(FolderNotes.IsMarkdown("README.md"));
        Assert.True(FolderNotes.IsMarkdown("notes.MD"));
        Assert.False(FolderNotes.IsMarkdown("README"));
        Assert.False(FolderNotes.IsMarkdown("readme.txt"));
    }

    [Fact]
    public async Task A_long_note_is_cut_and_a_bom_decides_the_encoding()
    {
        var (text, truncated) = await FolderNotes.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(new string('x', 100))), CancellationToken.None, maxBytes: 40);
        Assert.True(truncated);
        Assert.Equal(40, text.Length);

        var unicode = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("Çalışma notları")).ToArray();
        (text, truncated) = await FolderNotes.ReadAsync(new MemoryStream(unicode), CancellationToken.None);
        Assert.False(truncated);
        Assert.Equal("Çalışma notları", text);

        (text, _) = await FolderNotes.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes("# Başlık")), CancellationToken.None);
        Assert.Equal("# Başlık", text);
    }
}
