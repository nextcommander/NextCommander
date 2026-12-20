using System.Text;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Folder notes: README.md / README / readme.txt / notes.md shown under the file list.</summary>
public sealed class FolderNotesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static FilePanelView ViewOf(MainWindow w, PanelViewModel panel) =>
        w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel));

    private async Task<(MainWindow Window, MainWindowViewModel Vm)> OpenWithNotesAsync(params IFileSystemProvider[] providers)
    {
        _fx.Configure = s => s.ShowFolderNotes = true;
        var (w, vm) = await _fx.OpenAsync(providers);
        await vm.Left.FolderNoteTask;
        await SettleAsync();
        return (w, vm);
    }

    [AvaloniaFact]
    public async Task A_folder_with_a_readme_shows_it_and_one_without_shows_nothing()
    {
        File.WriteAllText(_fx.L("README.md"), "# Project notes\n\nSee [the sub folder](sub/).");
        var (w, vm) = await OpenWithNotesAsync();
        var view = ViewOf(w, vm.Left);
        Assert.True(vm.Left.ShowFolderNote);
        Assert.True(view.FolderNoteStrip!.IsVisible);
        Assert.True(view.FolderNoteOpen);
        Assert.Contains("<h1", view.FolderNoteHtml, StringComparison.Ordinal);
        Assert.Contains("Project notes", view.FolderNoteHtml, StringComparison.Ordinal);

        Assert.True(await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub"))));
        await vm.Left.FolderNoteTask;
        await SettleAsync();
        Assert.Null(vm.Left.FolderNote);
        Assert.False(view.FolderNoteStrip.IsVisible);

        // the right folder has none at all: no strip made
        Assert.Null(ViewOf(w, vm.Right).FolderNoteStrip);
    }

    [AvaloniaFact]
    public async Task The_setting_off_reads_nothing_and_the_command_toggles_the_strip()
    {
        File.WriteAllText(_fx.L("notes.md"), "Some *notes*");
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.FolderNoteTask;
        Assert.Null(vm.Left.FolderNote);
        Assert.False(vm.ShowFolderNotes);

        await vm.ExecuteAsync("nc_ToggleFolderNotes");
        await vm.Left.FolderNoteTask;
        await SettleAsync();
        Assert.True(vm.ShowFolderNotes);
        Assert.Equal("notes.md", vm.Left.FolderNote!.Entry.Name);
        var view = ViewOf(w, vm.Left);
        Assert.True(view.FolderNoteStrip!.IsVisible);

        await vm.ExecuteAsync("nc_ToggleFolderNotes");
        await SettleAsync();
        Assert.False(vm.ShowFolderNotes);
        Assert.False(view.FolderNoteStrip.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_text_note_is_shown_as_text_folds_and_follows_a_change()
    {
        File.WriteAllText(_fx.L("readme.txt"), "line one\nline two");
        var (w, vm) = await OpenWithNotesAsync();
        var view = ViewOf(w, vm.Left);
        Assert.Equal("line one\nline two", view.FolderNoteText);
        Assert.Null(view.FolderNoteHtml);

        view.FolderNoteFoldButton!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.True(vm.Settings.FolderNotesFolded);
        Assert.False(view.FolderNoteOpen);
        Assert.True(view.FolderNoteStrip!.IsVisible); // the title line stays
        view.FolderNoteFoldButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
        Assert.True(view.FolderNoteOpen);

        File.WriteAllText(_fx.L("readme.txt"), "changed and longer");
        File.SetLastWriteTime(_fx.L("readme.txt"), DateTime.Now.AddMinutes(1));
        await vm.Left.RefreshAsync();
        await vm.Left.FolderNoteTask;
        await SettleAsync();
        Assert.Equal("changed and longer", view.FolderNoteText);
    }

    [AvaloniaFact]
    public async Task Edit_and_new_note_open_the_editor()
    {
        File.WriteAllText(_fx.L("README"), "plain readme");
        var (_, vm) = await OpenWithNotesAsync();
        await vm.EditFolderNoteAsync(vm.Left);
        Assert.Equal("README", _fx.Dialogs.LastEdited?.Name);

        // a folder without a note: notes.md is made with the folder's name as its title
        Assert.True(await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub"))));
        vm.SetShowFolderNotes(false);
        await vm.ExecuteAsync("nc_NewFolderNote");
        Assert.Equal("# sub\n\n", File.ReadAllText(_fx.L("sub", "notes.md")));
        Assert.Equal("notes.md", _fx.Dialogs.LastEdited?.Name);
        Assert.True(vm.ShowFolderNotes);
        await vm.Left.FolderNoteTask;
        Assert.Equal("notes.md", vm.Left.FolderNote?.Entry.Name);
    }

    [AvaloniaFact]
    public async Task Relative_links_open_folders_in_the_panel_and_files_in_the_lister()
    {
        File.WriteAllText(_fx.L("README.md"), "[sub](sub/) [inner](sub/inner.txt)");
        var (_, vm) = await OpenWithNotesAsync();
        var folder = VfsPath.Local(_fx.L());
        Assert.Equal(VfsPath.Local(_fx.L("sub", "inner.txt")), MainWindowViewModel.ResolveNoteLink(folder, "./sub/inner.txt#top"));
        Assert.Equal(VfsPath.Local(_fx.L("a b.txt")), MainWindowViewModel.ResolveNoteLink(folder, "a%20b.txt"));
        Assert.Equal(VfsPath.Local(_fx.R()), MainWindowViewModel.ResolveNoteLink(folder, "../right"));
        Assert.Null(MainWindowViewModel.ResolveNoteLink(folder, "/etc"));

        Assert.False(await vm.OpenFolderNoteLinkAsync(vm.Left, "#part"));
        Assert.True(await vm.OpenFolderNoteLinkAsync(vm.Left, "sub/inner.txt"));
        Assert.Equal("inner.txt", _fx.Dialogs.LastLister?.Files[0].Name);
        Assert.True(await vm.OpenFolderNoteLinkAsync(vm.Left, "missing.md"));
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("missing.md", StringComparison.Ordinal));
        Assert.True(await vm.OpenFolderNoteLinkAsync(vm.Left, "sub/"));
        Assert.Equal(VfsPath.Local(_fx.L("sub")), vm.Left.CurrentPath);
    }

    [AvaloniaFact]
    public async Task A_remote_folder_note_is_read_through_its_provider()
    {
        var remote = new NoteServer();
        remote.Files["README.md"] = "# Remote **note**";
        var (w, vm) = await OpenWithNotesAsync(remote);
        Assert.True(await vm.Left.NavigateAsync(VfsPath.Create("notes", "host", "/")));
        await vm.Left.FolderNoteTask;
        await SettleAsync();
        Assert.Equal("README.md", vm.Left.FolderNote?.Entry.Name);
        Assert.Contains("Remote", ViewOf(w, vm.Left).FolderNoteHtml, StringComparison.Ordinal);
    }

    /// <summary>A read-only "notes://" place with files in its root.</summary>
    private sealed class NoteServer : IFileSystemProvider
    {
        public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);

        public string Scheme => "notes";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read;

        private VfsEntry EntryOf(string name) => new()
        {
            Name = name, Path = VfsPath.Create("notes", "host", "/" + name), Size = Encoding.UTF8.GetByteCount(Files[name]),
            LastWriteTime = new DateTime(2026, 12, 1),
        };

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<VfsEntry>>([.. Files.Keys.Select(EntryOf)]);

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult(path.Path == "/" ? new VfsEntry { Name = "/", Path = path, IsDirectory = true }
                : Files.ContainsKey(path.Name) ? EntryOf(path.Name) : null);

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(Files[path.Name])));

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
