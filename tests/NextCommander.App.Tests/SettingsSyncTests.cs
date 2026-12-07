using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;

namespace NextCommander.App.Tests;

/// <summary>The settings kept in sync between computers through a folder (user's request, 7 December 2026).</summary>
public sealed class SettingsSyncTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private string SyncFolder => Path.Combine(_fx.Root, "cloud", "NextCommander");

    private string SettingsFolder => Path.Combine(_fx.Root, "settings");

    /// <summary>Another computer sends its settings into the folder, as this program does.</summary>
    private void OtherComputerSends(Action<AppSettings> change, string? theme = null)
    {
        var folder = Path.Combine(_fx.Root, "other-settings");
        var store = new SettingsStore(folder);
        var settings = new SettingsStore(SettingsFolder).TryRead() ?? new AppSettings();
        change(settings);
        store.Save(settings);
        if (theme is not null)
        {
            Directory.CreateDirectory(Path.Combine(folder, "themes"));
            File.WriteAllText(Path.Combine(folder, "themes", "mine.json"), theme);
        }
        SettingsTransfer.Export(folder, Path.Combine(SyncFolder, SettingsSync.PackageName), includePasswords: false);
        File.WriteAllText(Path.Combine(SyncFolder, SettingsSync.NoteName),
            SettingsSync.WriteNote(new SettingsSyncNote("OTHER-PC", DateTime.UtcNow, SettingsSync.Hash(settings), "26.12.999")));
    }

    [AvaloniaFact]
    public async Task Settings_are_sent_and_another_computers_are_taken()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SyncMachineName = "THIS-PC";
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = SyncFolder };

        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Send, vm.LastSyncStep); // an empty folder: the first computer
        Assert.True(File.Exists(Path.Combine(SyncFolder, SettingsSync.PackageName)));
        var note = SettingsSync.ReadNote(File.ReadAllText(Path.Combine(SyncFolder, SettingsSync.NoteName)))!;
        Assert.Equal("THIS-PC", note.Machine);
        Assert.Equal(SettingsSync.Hash(vm.Settings), note.Hash);
        Assert.False(SettingsTransfer.Inspect(Path.Combine(SyncFolder, SettingsSync.PackageName)).HasPasswords);

        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Nothing, vm.LastSyncStep);

        var keepWindow = vm.Settings.LeftTabs.Count;
        OtherComputerSends(s =>
        {
            s.ShowHidden = !s.ShowHidden;
            s.LeftTabs = []; // the other computer's tabs never come
        }, theme: "{}");
        var hidden = !vm.Settings.ShowHidden;
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Take, vm.LastSyncStep);
        Assert.Equal("nc_TakeSyncedSettings", vm.Notice?.Command);
        Assert.Contains("OTHER-PC", vm.Notice!.Text, StringComparison.Ordinal);

        var restarted = false;
        vm.Restart = () => restarted = true;
        await vm.RunNoticeAsync();
        Assert.True(restarted);
        var taken = new SettingsStore(SettingsFolder).TryRead()!;
        Assert.Equal(hidden, taken.ShowHidden);
        Assert.Equal(keepWindow, taken.LeftTabs.Count); // this computer's tabs stay
        Assert.Equal(SyncFolder, taken.SettingsSync.Folder);
        Assert.Equal(SettingsSync.Hash(taken), taken.SettingsSync.LastHash); // nothing to send after the restart
        Assert.True(File.Exists(Path.Combine(SettingsFolder, "themes", "mine.json"))); // the own files come too
        Assert.Contains(new SettingsStore(SettingsFolder).BackupList(), b => b.Path.Contains("Sync", StringComparison.OrdinalIgnoreCase) || !b.IsCurrent);
        vm.StopSettingsSync();
    }

    [AvaloniaFact]
    public async Task Changes_on_both_sides_let_the_user_choose()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SyncMachineName = "THIS-PC";
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = SyncFolder };
        await vm.SyncSettingsAsync(interactive: false);

        OtherComputerSends(s => s.ShowHidden = !s.ShowHidden);
        vm.Settings.ShowCommandLine = !vm.Settings.ShowCommandLine; // changed here too
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Conflict, vm.LastSyncStep);
        Assert.Equal("nc_KeepMySettings", vm.Notice?.SecondCommand);

        await vm.RunNoticeAsync(second: true); // Keep mine
        var note = SettingsSync.ReadNote(File.ReadAllText(Path.Combine(SyncFolder, SettingsSync.NoteName)))!;
        Assert.Equal("THIS-PC", note.Machine);
        Assert.Equal(SettingsSync.Hash(vm.Settings), note.Hash);
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Nothing, vm.LastSyncStep);
        vm.StopSettingsSync();
    }

    [AvaloniaFact]
    public async Task The_sync_folder_is_the_active_panels_and_can_be_left()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        await vm.ActivePanel.NavigateToTextAsync(SyncFolder);
        _fx.Dialogs.ConfirmAnswer = true;
        await vm.ExecuteAsync("nc_SyncSettingsHere");
        Assert.Equal(NextCommander.Core.Vfs.VfsPath.Local(SyncFolder).ToString(), vm.Settings.SettingsSync.Folder);
        Assert.True(File.Exists(Path.Combine(SyncFolder, SettingsSync.NoteName)));

        await vm.ExecuteAsync("nc_StopSettingsSync");
        Assert.Null(vm.Settings.SettingsSync.Folder);
        Assert.True(File.Exists(Path.Combine(SyncFolder, SettingsSync.NoteName))); // the files there stay
    }
}
