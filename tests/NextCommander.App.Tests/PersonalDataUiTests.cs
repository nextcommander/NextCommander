using Avalonia.Headless.XUnit;
using NextCommander.App.Services.Pictures;
using NextCommander.Core.Documents;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Files > Remove personal data (user's request, 20 December 2026): photos cleaned, the originals to a test trash, an undo step.</summary>
public sealed class PersonalDataUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A Recycle Bin in a folder of the test, so nothing goes to the user's real one.</summary>
    private sealed class FolderTrash(string folder) : ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(nativePath)));
            Moved.Add(nativePath);
            return Task.CompletedTask;
        }
    }

    private static bool HasLocation(byte[] photo)
    {
        using var stream = new MemoryStream(photo);
        return NextCommander.Columns.PhotoLocations.Read(stream)?.Location is not null;
    }

    [AvaloniaFact]
    public void The_location_goes_and_the_rest_stays_or_everything_goes_but_the_orientation()
    {
        var photo = ViewersPluginTests.PhotoWithExif();
        Assert.True(HasLocation(photo));

        var located = PhotoCleaner.Clean(photo, PersonalDataScope.Location);
        Assert.NotNull(located);
        Assert.False(HasLocation(located));
        Assert.Contains("Canon EOS R5", System.Text.Encoding.Latin1.GetString(located), StringComparison.Ordinal); // the camera stays
        Assert.Null(PhotoCleaner.Clean(located, PersonalDataScope.Location)); // nothing more to take

        var bare = PhotoCleaner.Clean(photo, PersonalDataScope.Everything);
        Assert.NotNull(bare);
        Assert.False(HasLocation(bare));
        var text = System.Text.Encoding.Latin1.GetString(bare);
        Assert.DoesNotContain("Canon", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Galata", text, StringComparison.Ordinal);
        Assert.Null(PhotoCleaner.Clean(bare, PersonalDataScope.Everything));

        // a turned photo keeps its orientation
        var turned = PictureToolTests.Photo(orientation: 6, taken: new DateTime(2024, 5, 6));
        var cleaned = PhotoCleaner.Clean(turned, PersonalDataScope.Everything)!;
        Assert.Equal(6, JpegMetadata.OrientationOf(Assert.Single(JpegMetadata.App1Segments(cleaned))));
        Assert.DoesNotContain("2024:05:06", System.Text.Encoding.Latin1.GetString(cleaned), StringComparison.Ordinal);

        Assert.Null(PhotoCleaner.Clean([1, 2, 3], PersonalDataScope.Everything)); // not a picture
    }

    [AvaloniaFact]
    public async Task The_command_asks_cleans_the_selection_and_leaves_an_undo_step()
    {
        var (_, vm) = await _fx.OpenAsync();
        var trash = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        vm.TrashOverride = trash;
        var photo = ViewersPluginTests.PhotoWithExif();
        File.WriteAllBytes(_fx.L("galata.jpg"), photo);
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "galata.jpg");
        Assert.True(ViewModels.MainWindowViewModel.PersonalDataAvailable(vm.Left));

        _fx.Dialogs.ChooseAnswer = 2; // Cancel
        await vm.ExecuteAsync("nc_RemovePersonalData");
        Assert.Equal(["Only the location", "All personal data", "Cancel"], _fx.Dialogs.Choices[^1]);
        Assert.Equal(photo, File.ReadAllBytes(_fx.L("galata.jpg")));

        _fx.Dialogs.ChooseAnswer = 0; // only the location
        await vm.ExecuteAsync("nc_RemovePersonalData");
        await UiFixture.WaitUntilAsync(() => vm.Undo.Count > 0);
        Assert.False(HasLocation(File.ReadAllBytes(_fx.L("galata.jpg"))));
        Assert.Equal([_fx.L("galata.jpg")], trash.Moved);

        // Ctrl+Z: the test's trash cannot give the original back, but the step is there with the job's name
        Assert.Contains("Remove the location", vm.Undo.Steps[0].Title, StringComparison.Ordinal);

        // a plain text file is nothing the cleaning knows
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        Assert.False(ViewModels.MainWindowViewModel.PersonalDataAvailable(vm.Left));
    }

    [AvaloniaFact]
    public async Task Folders_of_other_places_are_searched_for_files_to_clean()
    {
        var mem = new MemoryProvider();
        var folder = mem.Add("/", "photos", isDirectory: true);
        mem.Add("/photos", "a.jpg");
        mem.Add("/photos", "notes.txt");
        mem.Add("/photos", "trip", isDirectory: true);
        mem.Add("/photos/trip", "b.heic");
        mem.Add("/photos/trip", "plan.docx");
        var single = mem.Add("/", "c.pdf");
        var (_, vm) = await _fx.OpenAsync(mem);
        var entries = new List<VfsEntry> { (await mem.GetEntryAsync(folder, CancellationToken.None))!, (await mem.GetEntryAsync(single, CancellationToken.None))! };

        var found = await vm.RemotePersonalDataFilesAsync(entries, 100);
        Assert.Equal(["/c.pdf", "/photos/a.jpg", "/photos/trip/b.heic", "/photos/trip/plan.docx"], found.Select(p => p.Path).Order(StringComparer.Ordinal));
        Assert.Equal(2, (await vm.RemotePersonalDataFilesAsync(entries, 2)).Count); // the limit holds
    }
}
