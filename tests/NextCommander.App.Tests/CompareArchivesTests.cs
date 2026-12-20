using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Compare;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>nc_CompareArchives: two archives (or an archive and a folder) in Synchronize directories, by content.</summary>
public sealed class CompareArchivesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static void MakeZip(string path, DateTime time, params (string Name, string Content)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            entry.LastWriteTime = time;
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(content);
        }
    }

    private static void SetCursor(PanelViewModel panel, string name) =>
        panel.MoveCursorTo(panel.Items.ToList().FindIndex(i => i.FullName == name));

    private async Task<SyncDirsView> OpenAsync(MainWindowViewModel vm, VfsPath left, VfsPath right)
    {
        var view = new SyncDirsView(left, right, vm.Tools);
        view.CompareByContentOnce();
        _fx.Track(new Avalonia.Controls.Window { Content = view, Width = 1180, Height = 780 }).Show();
        await view.CompareAsync();
        return view;
    }

    [AvaloniaFact]
    public async Task Two_zip_files_are_compared_entry_by_entry()
    {
        var (_, vm) = await _fx.OpenAsync();
        MakeZip(_fx.L("old.zip"), new DateTime(2021, 3, 4, 5, 6, 8), ("same.txt", "same"), ("changed.txt", "one"), ("only-old.txt", "o"), ("docs/readme.md", "read me"));
        MakeZip(_fx.L("new.zip"), new DateTime(2025, 3, 4, 5, 6, 8), ("same.txt", "same"), ("changed.txt", "two"), ("only-new.txt", "n"), ("docs/readme.md", "read me"));
        await vm.Left.RefreshAsync();
        foreach (var item in vm.Left.Items.Where(i => i.FullName is "old.zip" or "new.zip"))
        {
            item.IsMarked = true;
        }
        var methodBefore = vm.Tools.Settings.SyncOptions.Method;
        await vm.ExecuteAsync("nc_CompareArchives");
        var (left, right) = _fx.Dialogs.LastSync!.Value;
        Assert.True(_fx.Dialogs.LastSyncByContent);
        Assert.Equal(VfsPath.ArchiveScheme, left.Scheme);
        Assert.Equal(VfsPath.ArchiveScheme, right.Scheme);
        Assert.Equal(new[] { "new.zip", "old.zip" }, new[] { left.Container!.Name, right.Container!.Name }.Order());

        var view = await OpenAsync(vm, left, right);
        var rows = view.AllRows.Where(r => !r.Item.IsDirectory).ToDictionary(r => r.Item.RelativePath);
        Assert.Equal(SyncStatus.Equal, rows["same.txt"].Item.Status); // equal by their CRCs, whatever the dates
        Assert.Equal(SyncStatus.Equal, rows["docs/readme.md"].Item.Status);
        Assert.Contains(rows["changed.txt"].Item.Status, new[] { SyncStatus.LeftNewer, SyncStatus.RightNewer });
        var oldIsLeft = left.Container!.Name == "old.zip";
        Assert.Equal(oldIsLeft ? SyncStatus.LeftOnly : SyncStatus.RightOnly, rows["only-old.txt"].Item.Status);
        Assert.Equal(oldIsLeft ? SyncStatus.RightOnly : SyncStatus.LeftOnly, rows["only-new.txt"].Item.Status);
        // zip can be changed: both ways stay open
        Assert.Null(view.LeftReadOnly);
        Assert.Null(view.RightReadOnly);
        Assert.Contains(SyncAction.CopyToLeft, rows["changed.txt"].Allowed);
        Assert.Contains(SyncAction.CopyToRight, rows["changed.txt"].Allowed);
        // the settings keep their method: only this comparison went by content
        Assert.Equal(methodBefore, vm.Tools.Settings.SyncOptions.Method);

        // a double click on a pair opens the file compare window, as for folders
        var compare = view.CompareRow(rows["changed.txt"]);
        Assert.NotNull(compare);
        compare!.Close();
    }

    [AvaloniaFact]
    public async Task An_archive_against_a_folder_and_a_read_only_side()
    {
        var (_, vm) = await _fx.OpenAsync();
        MakeZip(_fx.L("pack.zip"), new DateTime(2021, 3, 4, 5, 6, 8), ("a.txt", "alpha"), ("b.txt", "beta"));
        File.WriteAllText(_fx.R("a.txt"), "alpha");
        File.WriteAllText(_fx.R("c.txt"), "gamma");
        await vm.Left.RefreshAsync();
        await vm.Right.RefreshAsync();
        SetCursor(vm.Left, "pack.zip");
        Assert.True(vm.CompareArchivesAvailable(vm.Left));
        await vm.ExecuteAsync("nc_CompareArchives");
        var (left, right) = _fx.Dialogs.LastSync!.Value;
        Assert.Equal("pack.zip", left.Container!.Name);
        Assert.Equal(_fx.R(), right.Path);

        var view = await OpenAsync(vm, left, right);
        var rows = view.AllRows.Where(r => !r.Item.IsDirectory).ToDictionary(r => r.Item.RelativePath);
        Assert.Equal(SyncStatus.Equal, rows["a.txt"].Item.Status); // the folder has no CRC: the bytes were read
        Assert.Equal(SyncStatus.LeftOnly, rows["b.txt"].Item.Status);
        Assert.Equal(SyncStatus.RightOnly, rows["c.txt"].Item.Status);

        // a tar cannot be changed: nothing is copied into it nor deleted in it
        var tarFolder = Directory.CreateDirectory(Path.Combine(_fx.L(), "tarred")).FullName;
        File.WriteAllText(Path.Combine(tarFolder, "a.txt"), "alpha");
        File.WriteAllText(Path.Combine(tarFolder, "t.txt"), "tar only");
        await TarFile.CreateFromDirectoryAsync(tarFolder, _fx.L("pack.tar"), includeBaseDirectory: false);
        var tar = vm.Tools.Registry.FindContainerRoot((await vm.Left.GetEntryAsync(VfsPath.Local(_fx.L("pack.tar"))))!)!;
        var readOnly = await OpenAsync(vm, tar, right);
        Assert.NotNull(readOnly.LeftReadOnly);
        Assert.Null(readOnly.RightReadOnly);
        Assert.Contains(readOnly.LeftReadOnly!, readOnly.StatusText, StringComparison.Ordinal);
        var tarRows = readOnly.AllRows.Where(r => !r.Item.IsDirectory).ToDictionary(r => r.Item.RelativePath);
        Assert.Equal(SyncAction.CopyToRight, tarRows["t.txt"].Item.Action);
        Assert.DoesNotContain(SyncAction.DeleteLeft, tarRows["t.txt"].Allowed);
        Assert.Equal(SyncAction.None, tarRows["c.txt"].Item.Action); // would copy into the tar
        Assert.DoesNotContain(SyncAction.CopyToLeft, tarRows["c.txt"].Allowed);
    }

    [AvaloniaFact]
    public async Task Without_archives_it_says_what_to_select()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("plain.txt"), "x");
        await vm.Left.RefreshAsync();
        SetCursor(vm.Left, "plain.txt");
        Assert.False(vm.CompareArchivesAvailable(vm.Left));
        await vm.ExecuteAsync("nc_CompareArchives");
        Assert.Null(_fx.Dialogs.LastSync);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Mark two archives", StringComparison.Ordinal));
    }
}
