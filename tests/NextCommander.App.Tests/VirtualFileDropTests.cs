using Avalonia.Headless.XUnit;
using NextCommander.App.Views;

namespace NextCommander.App.Tests;

/// <summary>
/// Files dropped without a path of their own (a mail program's attachments; user's report, 2 December 2026) are written
/// to a temp folder, then copied like files.
/// </summary>
public sealed class VirtualFileDropTests
{
    /// <summary>A file of a drop as a mail program gives it: a name and its contents, no path.</summary>
    private static FilePanelView.DroppedFile VirtualFile(string name, byte[] contents, bool fails = false) =>
        new(name, () => fails ? throw new IOException("gone") : Task.FromResult<Stream>(new MemoryStream(contents)));

    [AvaloniaFact]
    public async Task Attachments_are_written_to_a_temp_folder_with_their_names()
    {
        var saved = await FilePanelView.SaveVirtualFilesAsync(
        [
            VirtualFile("Teklif.pdf", [1, 2, 3]),
            VirtualFile("Teklif.pdf", [4]), // a second attachment of the same name
            VirtualFile("a:b?.txt", [5]), // characters a file name cannot have
            VirtualFile("broken.bin", [], fails: true),
        ]);
        try
        {
            // the characters the system refuses in a name: ':' and '?' on Windows; macOS takes '?'
            Assert.Equal(["Teklif.pdf", "Teklif (2).pdf", OperatingSystem.IsWindows() ? "a_b_.txt" : "a_b?.txt"], saved.Select(Path.GetFileName));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(saved[0]));
            Assert.Equal([4], File.ReadAllBytes(saved[1]));
            Assert.All(saved, p => Assert.StartsWith(FilePanelView.VirtualDropFolder, p, StringComparison.OrdinalIgnoreCase));
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(saved[0])!, "broken.bin")));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(saved[0])!, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Names_are_made_valid_file_names()
    {
        Assert.Equal("report.docx", FilePanelView.SafeFileName("report.docx"));
        Assert.Equal("evil.txt", FilePanelView.SafeFileName("..\\..\\evil.txt"));
        Assert.Equal("attachment", FilePanelView.SafeFileName(" . "));
    }
}
