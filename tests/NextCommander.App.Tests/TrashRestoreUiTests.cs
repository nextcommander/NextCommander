using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Trash;

namespace NextCommander.App.Tests;

/// <summary>
/// Ctrl+Z of a delete to the macOS Trash (user's report, 20 December 2026: a file deleted in Downloads did not come
/// back): the place recorded when the item went into the Trash (<see cref="MacTrashOrigins"/>) puts it back.
/// </summary>
public sealed class TrashRestoreUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>A Trash in a folder of the test that works as the macOS one does: moved in by path, the place recorded.</summary>
    private sealed class FolderMacTrash(string folder) : ITrashService, ITrashStore
    {
        private readonly MacTrash _store = new(folder);

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            var target = Path.Combine(folder, Path.GetFileName(nativePath));
            File.Move(nativePath, target);
            MacTrashOrigins.Add(target, nativePath);
            return Task.CompletedTask;
        }

        public string Name => _store.Name;

        public bool CanRestore => _store.CanRestore;

        public IReadOnlyList<TrashItem> List() => _store.List();

        public IReadOnlyList<TrashItem> ListForRestore() => _store.ListForRestore();

        public void Restore(TrashItem item) => _store.Restore(item);

        public void Delete(TrashItem item) => _store.Delete(item);

        public void Empty() => _store.Empty();
    }

    [AvaloniaFact]
    public async Task A_deleted_file_comes_back_with_ctrl_z()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.Equal(Path.Combine(_fx.Root, "settings", "trash-origins.txt"), MacTrashOrigins.FilePath);
        var trash = new FolderMacTrash(Path.Combine(_fx.Root, "trash"));
        vm.TrashOverride = trash;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        var text = File.ReadAllText(_fx.L("a.txt"));
        _fx.Dialogs.ConfirmAnswer = true;

        await vm.ExecuteAsync("nc_Delete");
        await UiFixture.WaitUntilAsync(() => !File.Exists(_fx.L("a.txt")) && vm.Undo.Count > 0);
        Assert.True(File.Exists(Path.Combine(_fx.Root, "trash", "a.txt")));

        await vm.ExecuteAsync("nc_Undo");
        await UiFixture.WaitUntilAsync(() => File.Exists(_fx.L("a.txt")));
        Assert.Equal(text, File.ReadAllText(_fx.L("a.txt")));
        Assert.False(File.Exists(Path.Combine(_fx.Root, "trash", "a.txt")));
        Assert.Empty(MacTrashOrigins.All());
    }
}
