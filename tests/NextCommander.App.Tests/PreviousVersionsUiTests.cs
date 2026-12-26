using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Platform.Versions;

namespace NextCommander.App.Tests;

/// <summary>nc_PreviousVersions (user's request, 19 December 2026) with a made-up backup.</summary>
public sealed class PreviousVersionsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        PreviousVersions.BackupsOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_versions_of_the_file_under_the_cursor_are_listed_in_the_panel()
    {
        var (_, vm) = await _fx.OpenAsync();
        var file = _fx.L("a.txt");
        var backup = Path.Combine(Path.GetDirectoryName(_fx.L())!, "backup-" + Guid.NewGuid().ToString("N")[..6]);
        var disk = Path.Combine(backup, "Disk");
        var copy = Path.Combine([disk, .. file.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Skip(Path.IsPathRooted(file) && OperatingSystem.IsWindows() ? 1 : 0)]);
        var prefix = OperatingSystem.IsWindows() ? Path.GetPathRoot(file) : null;
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.WriteAllText(copy, "old");
        try
        {
            PreviousVersions.BackupsOverride = _ => Task.FromResult(new VersionBackups(
                [new VersionBackup(prefix is null ? backup : disk, DateTime.Now.AddDays(-1), "Time Machine", prefix)], null));
            await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(_fx.L()), "a.txt");
            Assert.True(MainWindowViewModel.PreviousVersionsAvailable(vm.Left));

            await vm.ExecuteAsync("nc_PreviousVersions");
            Assert.Equal("Versions: a.txt", vm.Left.VirtualTitle);
            var row = Assert.Single(vm.Left.Items, i => i.Entry is not null);
            Assert.Equal(copy, row.Entry!.Path.Path);
            Assert.False(MainWindowViewModel.PreviousVersionsAvailable(vm.Left)); // not the versions of a version

            // none: said, with the reason
            PreviousVersions.BackupsOverride = _ => Task.FromResult(new VersionBackups([], "No backup disk."));
            await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(_fx.L()), "a.txt");
            await vm.ExecuteAsync("nc_PreviousVersions");
            Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("No earlier versions of a.txt", StringComparison.Ordinal) && m.Contains("No backup disk.", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(backup, recursive: true);
        }
    }
}
