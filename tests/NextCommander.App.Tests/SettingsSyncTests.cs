using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using NextCommander.Vfs.Remote;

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
            SettingsSync.WriteNote(new SettingsSyncNote("OTHER-PC", DateTime.UtcNow, SettingsSync.Hash(settings), "26.12.999", SettingsSync.PartHashes(settings))));
    }

    private AppSettings SettingsInTheFolder()
    {
        var unpacked = Path.Combine(_fx.Root, "unpacked-" + Guid.NewGuid().ToString("N"));
        SettingsTransfer.Import(Path.Combine(SyncFolder, SettingsSync.PackageName), unpacked);
        return new SettingsStore(unpacked).TryRead()!;
    }

    [AvaloniaFact]
    public async Task A_part_kept_here_is_not_taken_and_does_not_count()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SyncMachineName = "THIS-PC";
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = SyncFolder, KeptHere = [SettingsPart.Hotlist] };
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Send, vm.LastSyncStep);

        vm.Settings.Hotlist.Add(new HotlistEntry { Name = "Here only", Path = "/here" });
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Nothing, vm.LastSyncStep); // a kept part changed: nothing to send

        OtherComputerSends(s =>
        {
            s.ShowHidden = !s.ShowHidden;
            s.Hotlist = [new HotlistEntry { Name = "Work", Path = "/work" }];
        });
        var hidden = !vm.Settings.ShowHidden;
        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Take, vm.LastSyncStep);
        vm.Restart = () => true;
        await vm.RunNoticeAsync();
        var taken = new SettingsStore(SettingsFolder).TryRead()!;
        Assert.Equal(hidden, taken.ShowHidden);
        Assert.Contains(taken.Hotlist, h => h.Name == "Here only"); // this computer's hotlist stays
        Assert.DoesNotContain(taken.Hotlist, h => h.Name == "Work");
        Assert.Equal(SettingsSync.Fingerprint(taken, taken.SettingsSync.KeptHere), taken.SettingsSync.LastHash);
        vm.StopSettingsSync();
    }

    [AvaloniaFact]
    public async Task A_part_kept_here_is_sent_as_the_folder_had_it()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SyncMachineName = "THIS-PC";
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        OtherComputerSends(s => s.Hotlist = [new HotlistEntry { Name = "Work", Path = "/work" }]);
        vm.Settings.Hotlist.Add(new HotlistEntry { Name = "Here only", Path = "/here" });
        vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = SyncFolder, KeptHere = [SettingsPart.Hotlist] };
        vm.Settings.ShowCommandLine = !vm.Settings.ShowCommandLine;

        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Conflict, vm.LastSyncStep); // joining with other settings
        await vm.RunNoticeAsync(second: true); // Keep mine
        var sent = SettingsInTheFolder();
        Assert.Equal(vm.Settings.ShowCommandLine, sent.ShowCommandLine);
        Assert.Contains(sent.Hotlist, h => h.Name == "Work"); // the other computers keep theirs
        Assert.DoesNotContain(sent.Hotlist, h => h.Name == "Here only");
        var note = SettingsSync.ReadNote(File.ReadAllText(Path.Combine(SyncFolder, SettingsSync.NoteName)))!;
        Assert.Equal(SettingsSync.Hash(sent), note.Hash);
        Assert.Equal(SettingsSync.PartHashes(sent), note.Parts);

        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Nothing, vm.LastSyncStep);
        vm.StopSettingsSync();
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

    [AvaloniaFact]
    public async Task A_folder_only_this_computer_sees_is_warned_about()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        Directory.CreateDirectory(SyncFolder);
        await vm.ActivePanel.NavigateToTextAsync(SyncFolder);
        var before = MainWindowViewModel.SyncClientFolders;
        try
        {
            MainWindowViewModel.SyncClientFolders = () => [];
            _fx.Dialogs.ConfirmAnswer = false;
            await vm.ExecuteAsync("nc_SyncSettingsHere");
            Assert.Contains(MainWindowViewModel.OnlyThisComputerSees, _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
            Assert.Null(vm.Settings.SettingsSync.Folder); // not taken

            MainWindowViewModel.SyncClientFolders = () => [Path.Combine(_fx.Root, "cloud")]; // a sync client's folder
            await vm.ExecuteAsync("nc_SyncSettingsHere");
            Assert.DoesNotContain(MainWindowViewModel.OnlyThisComputerSees, _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal);
            Assert.Contains(SyncFolder, _fx.Dialogs.ConfirmMessages[^1], StringComparison.Ordinal); // the full path, as shown
        }
        finally
        {
            MainWindowViewModel.SyncClientFolders = before;
        }
    }

    [AvaloniaFact]
    public async Task The_settings_page_shows_changes_and_stops_the_sync_folder()
    {
        var (w, vm) = await _fx.OpenAsync();
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        var before = MainWindowViewModel.SyncClientFolders;
        var pick = Views.Dialogs.SettingsView.PickSyncFolder;
        var other = Path.Combine(_fx.Root, "cloud", "Other");
        Directory.CreateDirectory(other);
        try
        {
            MainWindowViewModel.SyncClientFolders = () => [];
            Views.Dialogs.SettingsView.PickSyncFolder = (_, _) => Task.FromResult<string?>(VfsPath.Local(other).ToString());
            vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = VfsPath.Local(SyncFolder).ToString(), LastHash = "h" };
            var view = new Views.Dialogs.SettingsView(vm.Settings, () => { }, []);
            var shown = w.ShowSettingsAsync(view);
            view.SelectPage("Operation/Sync settings");
            await UiFixture.SettleAsync(4);
            if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(w)!.SavePng(Path.Combine(dir, "settings-sync.png"));
            }
            TextBlock Text(string text) => view.GetLogicalDescendants().OfType<TextBlock>().Single(t => t.Text == text);
            Assert.True(Text(SyncFolder).IsVisible);
            Assert.True(Text(MainWindowViewModel.OnlyThisComputerSees).IsVisible);

            Click(view, "Change...");
            await UiFixture.SettleAsync();
            Assert.Equal(other, view.GetLogicalDescendants().OfType<TextBlock>().First(t => t.Text == other).Text);
            Click(view, "Stop syncing");
            await UiFixture.SettleAsync();
            Assert.False(Text(MainWindowViewModel.OnlyThisComputerSees).IsVisible);
            Assert.Contains(view.GetLogicalDescendants().OfType<TextBlock>(), t => t.Text == "Not syncing");
            Assert.NotNull(vm.Settings.SettingsSync.Folder); // the working copy until Apply

            Click(view, "Change...");
            await UiFixture.SettleAsync();
            view.Apply();
            Assert.Equal(VfsPath.Local(other).ToString(), vm.Settings.SettingsSync.Folder);
            Assert.Null(vm.Settings.SettingsSync.LastHash); // nothing synced with the new folder yet
            view.Close();
            await shown;
        }
        finally
        {
            MainWindowViewModel.SyncClientFolders = before;
            Views.Dialogs.SettingsView.PickSyncFolder = pick;
            vm.StopSettingsSync();
        }
    }

    private static void Click(Control root, string content) =>
        root.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, content))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    public static TheoryData<string> Servers()
    {
        var data = new TheoryData<string>();
        foreach (var variable in new[] { "FM_TEST_SFTP", "FM_TEST_FTP", "FM_TEST_WEBDAV", "FM_TEST_S3", "FM_TEST_SMB" })
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } url)
            {
                data.Add(url);
            }
        }
        if (data.Count == 0)
        {
            data.Add(string.Empty);
        }
        return data;
    }

    /// <summary>
    /// Against the test servers (tests/servers/run-integration-tests.ps1): this computer sends to a remote folder that
    /// does not exist yet, "another computer" (a second settings folder through the same server) takes them, changes one,
    /// and this one is offered it.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(Servers))]
    public async Task Settings_travel_through_a_remote_folder(string url)
    {
        if (url.Length == 0)
        {
            return; // no test server configured
        }
        var uri = new Uri(url);
        var userInfo = uri.UserInfo.Split(':', 2);
        var hooks = new RemoteHooks
        {
            GetPassword = (_, retry) => Task.FromResult<string?>(retry ? null : Uri.UnescapeDataString(userInfo[1])),
            ConfirmFingerprint = (_, _, _, _) => Task.FromResult(true),
            ResolveConnection = (scheme, authority) =>
            {
                var connection = RemoteConnection.FromAuthority(scheme, authority);
                connection.PlainHttp = connection.Host is "127.0.0.1" or "localhost";
                return connection;
            },
        };
        IFileSystemProvider[] providers =
        [
            new SftpFileSystemProvider(hooks), new FtpFileSystemProvider(hooks), new WebDavFileSystemProvider(hooks),
            new S3FileSystemProvider(hooks), new SmbFileSystemProvider(hooks),
        ];
        var authority = Uri.EscapeDataString(Uri.UnescapeDataString(userInfo[0])) + "@" + uri.Host + (uri.IsDefaultPort ? "" : ":" + uri.Port);
        var folder = VfsPath.Create(uri.Scheme, authority, uri.AbsolutePath.TrimEnd('/') + "/nc-sync-" + Guid.NewGuid().ToString("N")[..6] + "/NextCommander");
        var (_, vm) = await _fx.OpenAsync(providers);
        if (uri.Scheme == "s3")
        {
            var bucket = VfsPath.Create(uri.Scheme, authority, uri.AbsolutePath.TrimEnd('/'));
            await vm.Tools.Registry.Resolve(bucket).CreateDirectoryAsync(bucket, CancellationToken.None);
        }
        vm.SyncMachineName = "THIS-PC";
        vm.SettingsSyncStartDelay = TimeSpan.FromHours(1);
        vm.Settings.SettingsSync = new SettingsSyncOptions { Folder = folder.ToString() };

        await vm.SyncSettingsAsync(interactive: true); // the folder and its parent are made
        Assert.Equal(SettingsSyncStep.Send, vm.LastSyncStep);
        Assert.Equal("The settings were sent to " + folder + ".", vm.Notice?.Text);
        var provider = vm.Tools.Registry.Resolve(folder);
        Assert.NotNull(await provider.GetEntryAsync(folder.Combine(SettingsSync.PackageName), CancellationToken.None));

        // another computer: reads the package the way this program does, changes a setting, sends it back
        var other = Path.Combine(_fx.Root, "other-settings");
        var package = Path.Combine(_fx.Root, "package.zip");
        await using (var source = await provider.OpenReadAsync(folder.Combine(SettingsSync.PackageName), CancellationToken.None))
        await using (var target = File.Create(package))
        {
            await source.CopyToAsync(target);
        }
        SettingsTransfer.Import(package, other);
        var theirs = new SettingsStore(other).TryRead()!;
        Assert.Equal(SettingsSync.Hash(vm.Settings), SettingsSync.Hash(theirs)); // the same settings arrived
        theirs.ShowHidden = !theirs.ShowHidden;
        new SettingsStore(other).Save(theirs);
        SettingsTransfer.Export(other, package, includePasswords: false);
        await using (var source = File.OpenRead(package))
        await using (var target = await provider.OpenWriteAsync(folder.Combine(SettingsSync.PackageName), overwrite: true, CancellationToken.None))
        {
            await source.CopyToAsync(target);
        }
        await using (var target = await provider.OpenWriteAsync(folder.Combine(SettingsSync.NoteName), overwrite: true, CancellationToken.None))
        await using (var writer = new StreamWriter(target))
        {
            await writer.WriteAsync(SettingsSync.WriteNote(new SettingsSyncNote("OTHER-PC", DateTime.UtcNow, SettingsSync.Hash(theirs), null)));
        }

        await vm.SyncSettingsAsync(interactive: false);
        Assert.Equal(SettingsSyncStep.Take, vm.LastSyncStep);
        var restarted = false;
        vm.Restart = () => restarted = true;
        await vm.RunNoticeAsync();
        Assert.True(restarted, _fx.Dialogs.Messages.LastOrDefault());
        Assert.Equal(theirs.ShowHidden, new SettingsStore(Path.Combine(_fx.Root, "settings")).TryRead()!.ShowHidden);
        vm.StopSettingsSync();
    }
}
