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

    private static string OutsideTemp(string name) => OperatingSystem.IsWindows() ? Path.Combine(@"C:\Windows", name) : Path.Combine("/usr", name);

    [AvaloniaFact]
    public void Files_an_archiver_extracted_to_temp_are_taken_over_before_it_deletes_them()
    {
        var extracted = Path.Combine(Path.GetTempPath(), "7zE" + Guid.NewGuid().ToString("N")[..8]);
        var folder = Path.Combine(extracted, "V3Integrator_20261008");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        File.WriteAllText(Path.Combine(folder, "sub", "a.txt"), "hello");
        var single = Path.Combine(extracted, "b.txt");
        File.WriteAllText(single, "world");
        var elsewhere = OutsideTemp("kept.txt");
        List<string> staged;
        try
        {
            staged = FilePanelView.StageTemporarySources([folder, single, elsewhere]);
        }
        finally
        {
            Directory.Delete(extracted, recursive: true);
        }
        try
        {
            Assert.Equal("hello", File.ReadAllText(Path.Combine(staged[0], "sub", "a.txt")));
            Assert.Equal("V3Integrator_20261008", Path.GetFileName(staged[0]));
            Assert.Equal("world", File.ReadAllText(staged[1]));
            Assert.Equal(elsewhere, staged[2]);
            Assert.StartsWith(FilePanelView.VirtualDropFolder, staged[0], StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(staged[0])!, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Files_outside_temp_are_not_copied()
    {
        var path = OutsideTemp("x.txt");
        Assert.Equal([path], FilePanelView.StageTemporarySources([path]));
    }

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
