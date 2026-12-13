using System.Globalization;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The settings kept in sync between computers through a folder of the user's own (user's request, 7 December 2026):
/// a cloud connection's folder or a synced local one, chosen by opening it in the active panel. The settings are sent
/// when they changed here, a strip offers another computer's (taken with a restart, the settings as they were kept
/// as a backup); passwords never travel. <see cref="SettingsSync"/> decides and merges.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private CancellationTokenSource? _syncCts;
    private string? _syncFolder;
    private string? _syncKept;
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    /// <summary>The first look after the start (tests: zero).</summary>
    public TimeSpan SettingsSyncStartDelay { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The pause between two looks.</summary>
    public TimeSpan SettingsSyncInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The computer's name in the note (tests give their own).</summary>
    public string SyncMachineName { get; set; } = Environment.MachineName;

    /// <summary>
    /// The local folders other computers may see: the sync clients' (iCloud Drive, OneDrive, Dropbox ...) and, while
    /// iCloud keeps the desktop and documents, those two (tests give their own).
    /// </summary>
    public static Func<IReadOnlyList<string>> SyncClientFolders { get; set; } = () =>
    {
        var found = NextCommander.Platform.SyncFolders.Find().Select(f => f.Path).ToList();
        if (OperatingSystem.IsMacOS() && found.FirstOrDefault(f => f.EndsWith("com~apple~CloudDocs", StringComparison.Ordinal)) is { } icloud)
        {
            foreach (var name in new[] { "Desktop", "Documents" })
            {
                if (Directory.Exists(Path.Combine(icloud, name)))
                {
                    found.Add(Path.Combine(NextCommander.Platform.KnownFolders.Home, name)); // Desktop & Documents in iCloud
                }
            }
        }
        return found;
    };

    /// <summary>Whether other computers can see the folder (<see cref="SettingsSync.SeenElsewhere"/>).</summary>
    public static bool SyncFolderSeenElsewhere(string folder) =>
        !VfsPath.TryParse(folder, out var path) || path is null || SettingsSync.SeenElsewhere(path, SyncClientFolders());

    /// <summary>The warning of a folder only this computer sees (the confirmation and the settings page).</summary>
    public const string OnlyThisComputerSees =
        "Only this computer sees this folder: no other computer can take the settings from it unless a sync client (iCloud Drive, OneDrive, Dropbox, Google Drive ...) keeps it. Pick a folder of a cloud connection or of a sync client instead.";

    /// <summary>The last look's outcome (tests; the strip says what matters).</summary>
    public SettingsSyncStep? LastSyncStep { get; private set; }

    /// <summary>The other computer's note seen by the last look, offered by the strip.</summary>
    private SettingsSyncNote? _offered;

    private void RegisterSettingsSyncCommands(CommandRegistry c)
    {
        c.Register("nc_SyncSettingsHere", "Keep the settings in sync with other computers through the folder of the active panel", _ => SyncSettingsHereAsync());
        c.Register("nc_SyncSettingsNow", "Sync the settings with the sync folder now", _ => SyncSettingsAsync(interactive: true));
        c.Register("nc_StopSettingsSync", "Stop keeping the settings in sync with other computers", _ => StopSettingsSyncAsync());
        c.Register("nc_TakeSyncedSettings", "Take the settings of another computer from the sync folder (restarts the program)", _ => TakeSyncedSettingsAsync());
        c.Register("nc_KeepMySettings", "Send this computer's settings to the sync folder over another computer's", _ => SyncSettingsAsync(interactive: true, force: true));
    }

    /// <summary>Starts, restarts or stops the looks at the sync folder as the settings say.</summary>
    public void ApplySettingsSync()
    {
        var folder = _settings.SettingsSync.Folder;
        var kept = string.Join(",", _settings.SettingsSync.KeptHere.Distinct().Order());
        if (folder == _syncFolder)
        {
            if (folder is not null && _syncKept is not null && kept != _syncKept)
            {
                // other parts compared from now on: the fingerprint of the last sync no longer says what changed
                // (the same parts on both sides: nothing to do; else the user chooses whose)
                _settings.SettingsSync.LastHash = null;
                SaveSettings();
                SyncSettingsSoon();
            }
            _syncKept = kept;
            return;
        }
        _syncKept = kept;
        _syncFolder = folder;
        _syncCts?.Cancel();
        _syncCts = null;
        if (folder is null)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _syncCts = cts;
        _ = SyncLoopAsync(cts.Token);
    }

    /// <summary>A look a few seconds from now (after the Configuration window), when a sync folder is set.</summary>
    private void SyncSettingsSoon()
    {
        if (_syncCts is not { } cts)
        {
            return;
        }
        _ = LookSoonAsync(cts.Token);

        async Task LookSoonAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
                await SyncSettingsAsync(interactive: false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <summary>Stops the looks (on exit).</summary>
    public void StopSettingsSync()
    {
        _syncCts?.Cancel();
        _syncCts = null;
        _syncFolder = null;
    }

    private async Task SyncLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SettingsSyncStartDelay, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                await SyncSettingsAsync(interactive: false);
                await Task.Delay(SettingsSyncInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Configuration > Sync settings through this folder: the active panel's folder becomes the sync folder.</summary>
    private async Task SyncSettingsHereAsync()
    {
        var panel = ActivePanel;
        if (panel.IsVirtual || panel.CurrentPath is not { } folder)
        {
            await _dialogs.ShowMessageAsync("Sync settings", "Open the folder to keep the settings in (a cloud connection's folder or a synced local one) in the active panel first.");
            return;
        }
        var text = Format("The settings of this computer are kept in sync through {0}: changes are sent there, and the changes of other computers syncing through it are offered here. Passwords are not sent.", folder.ToDisplayString());
        if (!SettingsSync.SeenElsewhere(folder, SyncClientFolders()))
        {
            text += "\n\n" + L.T(OnlyThisComputerSees);
        }
        if (!await _dialogs.ConfirmAsync("Sync settings", text, L.T("Sync through this folder")))
        {
            return;
        }
        _settings.SettingsSync = new SettingsSyncOptions { Folder = folder.ToString() };
        SaveSettings();
        ApplySettingsSync();
        await SyncSettingsAsync(interactive: true);
    }

    /// <summary>The settings page's Change...: the folder tree from the sync folder (else the active panel's).</summary>
    private async Task<string?> PickSyncFolderAsync(Avalonia.Controls.Window owner, string? current)
    {
        var panel = ActivePanel;
        var start = VfsPath.TryParse(current, out var path) && path is not null ? path : panel.CurrentPath;
        if (start is null)
        {
            return null;
        }
        var dialog = new Views.Dialogs.TreeDialog("Folder to keep the settings in sync through") { Commands = TreeCommandAsync, Drives = FixedDriveRoots };
        var shown = dialog.ShowDialog(owner);
        await dialog.InitializeAsync(start, p => panel.ListSubdirectoriesAsync(p, max: 5000));
        await shown;
        return dialog.Result?.ToString();
    }

    private async Task StopSettingsSyncAsync()
    {
        if (_settings.SettingsSync.Folder is not { } folder)
        {
            await _dialogs.ShowMessageAsync("Sync settings", "The settings are not kept in sync.");
            return;
        }
        if (!await _dialogs.ConfirmAsync("Sync settings", Format("Stop keeping the settings in sync through {0}? The files there stay.", folder), L.T("Stop syncing")))
        {
            return;
        }
        _settings.SettingsSync = new SettingsSyncOptions();
        SaveSettings();
        ApplySettingsSync();
        if (Notice?.Command == "nc_TakeSyncedSettings")
        {
            Notice = null;
        }
    }

    /// <summary>
    /// One look at the sync folder: sends the settings when only this computer changed them (or <paramref name="force"/>),
    /// offers another computer's in the strip. <paramref name="interactive"/>: the outcome and errors are told.
    /// </summary>
    internal async Task SyncSettingsAsync(bool interactive, bool force = false)
    {
        if (!VfsPath.TryParse(_settings.SettingsSync.Folder, out var folder) || folder is null)
        {
            if (interactive)
            {
                await _dialogs.ShowMessageAsync("Sync settings", "No sync folder yet: open one in the active panel, then Configuration > Sync settings through this folder.");
            }
            return;
        }
        if (!await _syncGate.WaitAsync(0))
        {
            return; // a look is running
        }
        try
        {
            SaveSettings(complete: true); // the file as the settings are now
            var kept = _settings.SettingsSync.KeptHere;
            var hash = SettingsSync.Fingerprint(_settings, kept);
            var provider = _registry.Resolve(folder);
            var note = await ReadSyncNoteAsync(provider, folder);
            var step = force ? SettingsSyncStep.Send : SettingsSync.Decide(hash, _settings.SettingsSync.LastHash, note, kept);
            LastSyncStep = step;
            switch (step)
            {
                case SettingsSyncStep.Send:
                    await SendSettingsAsync(provider, folder, hash, note);
                    if (Notice?.Command == "nc_TakeSyncedSettings")
                    {
                        Notice = null;
                    }
                    if (interactive)
                    {
                        Notice = new NoticeMessage(Format("The settings were sent to {0}.", folder.ToString()));
                    }
                    break;
                case SettingsSyncStep.Nothing:
                    _settings.SettingsSync.LastHash = hash;
                    _settings.SettingsSync.LastSync = DateTime.Now;
                    SaveSettings();
                    if (interactive)
                    {
                        Notice = new NoticeMessage(L.T("The settings are the same as in the sync folder."));
                    }
                    break;
                default:
                    _offered = note;
                    var when = note!.Time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
                    Notice = step == SettingsSyncStep.Take
                        ? new NoticeMessage(Format("The settings were changed on {0} ({1}).", note.Machine, when), L.T("Use them (restarts)"), "nc_TakeSyncedSettings")
                        : new NoticeMessage(Format("The settings were changed here and on {0} ({1}).", note.Machine, when), L.T("Use theirs (restarts)"), "nc_TakeSyncedSettings")
                        {
                            SecondText = L.T("Keep mine"),
                            SecondCommand = "nc_KeepMySettings",
                        };
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or HttpRequestException)
        {
            Serilog.Log.Warning(ex, "Settings sync");
            if (interactive)
            {
                await _dialogs.ShowMessageAsync("Sync settings", ex.Message);
            }
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private static async Task<SettingsSyncNote?> ReadSyncNoteAsync(IFileSystemProvider provider, VfsPath folder)
    {
        var path = folder.Combine(SettingsSync.NoteName);
        if (await provider.GetEntryAsync(path, CancellationToken.None) is null)
        {
            return null;
        }
        // the stream is closed by await using, not by the reader: a remote stream closed
        // synchronously on the UI thread waits for its server's answer there
        await using var stream = await provider.OpenReadAsync(path, CancellationToken.None);
        using var reader = new StreamReader(stream, leaveOpen: true);
        return SettingsSync.ReadNote(await reader.ReadToEndAsync());
    }

    /// <summary>
    /// The export (no passwords) and its note into the folder; the fingerprint kept as synced. The parts kept on this
    /// computer go with the folder's values (<paramref name="note"/>: there are settings there).
    /// </summary>
    private async Task SendSettingsAsync(IFileSystemProvider provider, VfsPath folder, string hash, SettingsSyncNote? note)
    {
        var temp = NextCommander.Core.Config.PrivateTemp.FilePath("nc-settings-sync", ".zip");
        try
        {
            var kept = _settings.SettingsSync.KeptHere;
            var inFolder = kept.Count > 0 && note is not null ? await ReadFolderSettingsAsync(provider, folder) : null;
            var outgoing = SettingsSync.Outgoing(_settings, inFolder, kept);
            var json = ReferenceEquals(outgoing, _settings) ? null : System.Text.Json.JsonSerializer.Serialize(outgoing, SettingsStore.JsonOptions);
            await Task.Run(() => SettingsTransfer.Export(_store.Directory, temp, includePasswords: false, settingsJson: json));
            if (await provider.GetEntryAsync(folder, CancellationToken.None) is null)
            {
                await provider.CreateDirectoryAsync(folder, CancellationToken.None);
            }
            await using (var source = File.OpenRead(temp))
            await using (var target = await provider.OpenWriteAsync(folder.Combine(SettingsSync.PackageName), overwrite: true, CancellationToken.None))
            {
                await source.CopyToAsync(target);
            }
            // the note last: a computer reading the note finds the package it describes
            var written = new SettingsSyncNote(SyncMachineName, DateTime.UtcNow, SettingsSync.Hash(outgoing),
                NextCommander.Core.Tools.UpdateChecker.DisplayVersion(typeof(MainWindowViewModel).Assembly), SettingsSync.PartHashes(outgoing));
            var bytes = new System.Text.UTF8Encoding(false).GetBytes(SettingsSync.WriteNote(written));
            await using (var target = await provider.OpenWriteAsync(folder.Combine(SettingsSync.NoteName), overwrite: true, CancellationToken.None))
            {
                await target.WriteAsync(bytes);
            }
        }
        finally
        {
            File.Delete(temp);
        }
        _settings.SettingsSync.LastHash = hash;
        _settings.SettingsSync.LastSync = DateTime.Now;
        SaveSettings();
    }

    /// <summary>The settings in the sync folder's package (null when they do not load).</summary>
    private static async Task<AppSettings?> ReadFolderSettingsAsync(IFileSystemProvider provider, VfsPath folder)
    {
        var unpacked = NextCommander.Core.Config.PrivateTemp.FilePath("nc-settings-sync-in");
        try
        {
            await UnpackFolderSettingsAsync(provider, folder, unpacked);
            return new SettingsStore(unpacked).TryRead();
        }
        finally
        {
            if (Directory.Exists(unpacked))
            {
                Directory.Delete(unpacked, recursive: true);
            }
        }
    }

    /// <summary>The sync folder's package unpacked into <paramref name="unpacked"/>.</summary>
    private static async Task UnpackFolderSettingsAsync(IFileSystemProvider provider, VfsPath folder, string unpacked)
    {
        var package = unpacked + ".zip";
        try
        {
            await using (var source = await provider.OpenReadAsync(folder.Combine(SettingsSync.PackageName), CancellationToken.None))
            await using (var target = File.Create(package))
            {
                var buffer = new byte[81920];
                long copied = 0;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    copied += read;
                    if (copied > SettingsTransfer.MaxPackageBytes)
                    {
                        throw new InvalidDataException(L.T("The settings export is too big."));
                    }
                    await target.WriteAsync(buffer.AsMemory(0, read));
                }
            }
            Directory.CreateDirectory(unpacked);
            await Task.Run(() => SettingsTransfer.Import(package, unpacked));
        }
        finally
        {
            File.Delete(package);
        }
    }

    /// <summary>
    /// The strip's Use them: the other computer's settings merged into this one's (the window, the panels and what
    /// belongs to this computer stay; a backup of the settings as they were), its own themes, icon packs and languages
    /// copied, then the program starts again.
    /// </summary>
    private async Task TakeSyncedSettingsAsync()
    {
        if (!VfsPath.TryParse(_settings.SettingsSync.Folder, out var folder) || folder is null)
        {
            return;
        }
        var unpacked = NextCommander.Core.Config.PrivateTemp.FilePath("nc-settings-sync");
        try
        {
            var provider = _registry.Resolve(folder);
            var note = await ReadSyncNoteAsync(provider, folder) ?? _offered;
            await UnpackFolderSettingsAsync(provider, folder, unpacked);
            var incoming = new SettingsStore(unpacked).TryRead() ?? throw new InvalidDataException(L.T("The sync folder's settings do not load."));
            SaveSettings(complete: true);
            _store.BackupBefore("Sync");
            var kept = _settings.SettingsSync.KeptHere;
            var merged = SettingsSync.Merge(_settings, incoming, kept);
            merged.SettingsSync.LastHash = note is not null ? SettingsSync.Fingerprint(note, kept) : SettingsSync.Fingerprint(incoming, kept);
            merged.SettingsSync.LastSync = DateTime.Now;
            foreach (var sub in SettingsTransfer.Folders)
            {
                var from = Path.Combine(unpacked, sub);
                // the own themes go with the color theme, icon packs and languages with the other settings
                var part = sub == "themes" ? SettingsPart.ColorTheme : SettingsPart.Settings;
                if (!Directory.Exists(from) || kept.Contains(part))
                {
                    continue;
                }
                foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    var to = Path.Combine(_store.Directory, sub, Path.GetRelativePath(from, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, overwrite: true);
                }
            }
            _store.Save(merged);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException
            or NotSupportedException or HttpRequestException or System.Text.Json.JsonException)
        {
            await _dialogs.ShowMessageAsync("Sync settings", ex.Message);
            return;
        }
        finally
        {
            if (Directory.Exists(unpacked))
            {
                Directory.Delete(unpacked, recursive: true);
            }
        }
        Notice = null;
        SettingsImported = true; // nothing is saved over the merged file before the restart
        if (!Restart())
        {
            await _dialogs.ShowMessageAsync("Sync settings", "The settings were taken. Start NextCommander again to use them.");
        }
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }
}
