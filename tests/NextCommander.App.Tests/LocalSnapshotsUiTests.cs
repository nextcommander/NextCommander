using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using NextCommander.Platform.Versions;

namespace NextCommander.App.Tests;

/// <summary>macOS' local snapshots among the previous versions (user's request, 20 December 2026), with made-up snapshots and root script.</summary>
public sealed class LocalSnapshotsUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MacLocalSnapshots.ListOverride = null;
        PreviousVersions.BackupsOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_copies_out_of_the_snapshots_are_listed_after_asking()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Local snapshots are of macOS; a file on a Windows drive is in none.");
        }
        var (_, vm) = await _fx.OpenAsync();
        PreviousVersions.BackupsOverride = _ => Task.FromResult(new VersionBackups([], "No backup disk."));
        MacLocalSnapshots.ListOverride = _ => Task.FromResult(
            "Snapshots for disk /:\ncom.apple.TimeMachine.2026-12-20-090000.local\ncom.apple.TimeMachine.2026-12-20-100000.local\ncom.apple.TimeMachine.2026-12-20-110000.local\n");
        string? ran = null;
        vm.LocalSnapshotsElevationOverride = script =>
        {
            ran = script;
            var copies = Regex.Matches(script, "/bin/cp -p \"\\$m\"/'[^']*' '([^']*)'").Select(m => m.Groups[1].Value).ToList();
            Assert.Equal(3, copies.Count);
            for (var i = 0; i < copies.Count; i++)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(copies[i])!);
                // the newest holds the file as it is now (left out), the two older ones the same earlier content (one version)
                File.WriteAllText(copies[i], i == 0 ? "A" : "old");
                File.SetLastWriteTimeUtc(copies[i], i == 0 ? File.GetLastWriteTimeUtc(_fx.L("a.txt")) : new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc));
            }
            return Task.FromResult(true);
        };
        await vm.Left.NavigateAsync(Core.Vfs.VfsPath.Local(_fx.L()), "a.txt");

        // refused: nothing run
        _fx.Dialogs.ConfirmAnswer = false;
        await vm.ExecuteAsync("nc_PreviousVersions");
        Assert.Null(ran);
        Assert.Contains(_fx.Dialogs.ConfirmMessages, m => m.Contains("3 local snapshots", StringComparison.Ordinal));

        _fx.Dialogs.ConfirmAnswer = true;
        await vm.ExecuteAsync("nc_PreviousVersions");
        Assert.Contains("mount_apfs -o rdonly,nobrowse -s 'com.apple.TimeMachine.2026-12-20-110000.local'", ran, StringComparison.Ordinal);
        Assert.Contains("/sbin/umount", ran, StringComparison.Ordinal);
        Assert.Equal("Versions: a.txt", vm.Left.VirtualTitle);
        var row = Assert.Single(vm.Left.Items, i => i.Entry is not null);
        Assert.Equal("old", File.ReadAllText(row.Entry!.Path.Path));
        Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(row.Entry.Path.Path)!)!, recursive: true);
    }
}
